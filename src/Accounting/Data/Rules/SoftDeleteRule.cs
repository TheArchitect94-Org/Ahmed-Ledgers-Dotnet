using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class SoftDeleteRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State == EntityState.Deleted && entry.Entity is SoftDeletableModel;

    public async Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        await HandleDeleteAsync(db, entry, now, ct);
    }


    private static async Task<bool> HandleDeleteAsync(AccountingDbContext db, EntityEntry tracked, DateTime now, CancellationToken ct)
    {
        if (tracked.Entity is not SoftDeletableModel softDeletable)
        {
            return false;
        }

        switch (tracked.Entity)
        {
            case Entry entry:
                await CheckEntryDeleteAsync(db, entry, now, ct);
                break;
            case CostCentre costCentre:
                if (await AccountingPipeline.HasChildCostCentresAsync(db, costCentre.Id, ct))
                {
                    throw new HangingChildCostCentres();
                }

                if (await db.Unscoped<Posting>().IgnoreQueryFilters().AnyAsync(p => p.CostCentreId == costCentre.Id, ct))
                {
                    throw new CostCentreInUse(Labels.CostCentre(costCentre));
                }

                break;
            case EntryDocument link:
                if (await db.IsPostedAsync(link.EntryId, ct))
                {
                    throw new PostedEntry("remove documents from");
                }

                break;
            case SourceDocument document:
                if (await AccountingPipeline.IsLinkedAsync(db, document, ct))
                {
                    throw new DocumentInUse(Labels.SourceDocument(document));
                }

                break;
            case Account account:
                if (await AccountingPipeline.HasChildrenAsync(db, account.Id, ct))
                {
                    throw new HangingChildAccounts();
                }

                var closing = await AccountBalances.ClosingBalanceAsync(db, account, null, null, ct);
                var entityCurrency = (await db.RequireEntityAsync(account.EntityId, ct)).CurrencyId ?? 0;
                if (closing.GetValueOrDefault(entityCurrency) != 0)
                {
                    throw new HangingEntries();
                }

                break;
        }

        softDeletable.DeletedAt = now;
        softDeletable.UpdatedAt = now;
        tracked.State = EntityState.Modified;

        // An entity has no entity of its own, so its recycle record is kept by the entity of the user who deleted it
        var recycledBy = tracked.Entity switch
        {
            Entity self => db.CurrentEntityId ?? self.Id,
            SegregatedModel segregated => segregated.EntityId,
            _ => (long?)null,
        };
        // Recycling only functions when a user is signed in
        if (softDeletable.DestroyedAt is null && db.CurrentUserId is not null && recycledBy is { } recyclerEntityId && IsRecyclable(tracked.Entity))
        {
            db.Tombstones.Add(new Tombstone
            {
                EntityId = recyclerEntityId,
                UserId = db.CurrentUserId,
                SubjectId = softDeletable.Id,
                SubjectType = tracked.Entity.GetType().FullName ?? tracked.Entity.GetType().Name,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        return true;
    }

    private static async Task CheckEntryDeleteAsync(AccountingDbContext db, Entry entry, DateTime now, CancellationToken ct)
    {
        if (await db.Settlements.AnyAsync(a => a.EntryId == entry.Id, ct))
        {
            throw new HangingClearances();
        }

        if (await db.IsPostedAsync(entry.Id, ct))
        {
            throw new PostedEntry("delete");
        }

        await db.Unscoped<Settlement>()
            .Where(a => a.TargetId == entry.Id && a.TargetType == SettlementTarget.Entry && a.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletedAt, now), ct);
    }

    private static bool IsRecyclable(object entity) => entity is not (Posting or Settlement or AppliedTax or Tombstone);
}
