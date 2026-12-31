using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class SoftDeleteRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State == EntityState.Deleted && entry.Entity is SoftDeletableModel;

    public async Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        await HandleDeleteAsync(db, entry, now, ct);
    }

    private static async Task HandleDeleteAsync(LedgerDbContext db, EntityEntry tracked, DateTime now, CancellationToken ct)
    {
        if (tracked.Entity is not SoftDeletableModel softDeletable)
        {
            return;
        }

        switch (tracked.Entity)
        {
            case Entry entry:
                await CheckEntryDeleteAsync(db, entry, now, ct);
                break;
            case CostCentre costCentre:
                if (await CostCentreRule.HasChildCostCentresAsync(db, costCentre.Id, ct))
                {
                    throw new HangingChildCostCentres();
                }

                if (await db.Unscoped<Posting>().IgnoreQueryFilters().AnyAsync(p => p.CostCentreId == costCentre.Id, ct))
                {
                    throw new CostCentreInUse(Labels.CostCentre(costCentre));
                }

                break;
            case Party party:
                if (await db.Unscoped<Posting>().IgnoreQueryFilters().AnyAsync(p => p.PartyId == party.Id, ct))
                {
                    throw new PartyInUse(Labels.Party(party));
                }

                break;
            case EntryDocument link:
                if (await db.IsPostedAsync(link.EntryId, ct))
                {
                    throw new PostedEntry("remove documents from");
                }

                break;
            case SourceDocument document:
                if (await DocumentRule.IsLinkedAsync(db, document, ct))
                {
                    throw new DocumentInUse(Labels.SourceDocument(document));
                }

                break;
            case Account account:
                if (await AccountRule.HasChildrenAsync(db, account.Id, ct))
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
    }

    private static async Task CheckEntryDeleteAsync(LedgerDbContext db, Entry entry, DateTime now, CancellationToken ct)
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
}
