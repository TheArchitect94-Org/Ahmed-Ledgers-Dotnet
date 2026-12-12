using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class CostCentreRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is CostCentre;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessCostCentreAsync(db, (CostCentre)entry.Entity, ct);


    private static async Task ProcessCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(costCentre.Code))
        {
            throw new InvalidCostCentre("code is required");
        }

        if (costCentre.ParentCostCentre is { Id: not 0 } navigatedParent)
        {
            costCentre.ParentCostCentreId = navigatedParent.Id;
        }

        if (costCentre.ParentCostCentre is { Id: 0 } newParent)
        {
            await ValidateParentCostCentreAsync(db, costCentre, newParent, ct);
        }
        else if (costCentre.ParentCostCentreId is { } parentId)
        {
            var parent = await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == parentId && c.DeletedAt == null, ct)
                ?? throw new InvalidParentCostCentre("does not exist");
            await ValidateParentCostCentreAsync(db, costCentre, parent, ct);
        }

        await EnsureUniqueCostCentreCodeAsync(db, costCentre, ct);
    }

    private static async Task ValidateParentCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CostCentre parent, CancellationToken ct)
    {
        if (ReferenceEquals(parent, costCentre) || (costCentre.Id != 0 && parent.Id == costCentre.Id))
        {
            throw new InvalidParentCostCentre("cannot be the Cost Centre itself");
        }

        if (parent.EntityId != costCentre.EntityId)
        {
            throw new InvalidParentCostCentre("must belong to the same Entity");
        }

        var visited = new HashSet<CostCentre>(ReferenceEqualityComparer.Instance) { parent };
        var ancestor = parent;
        while (await ParentOfCostCentreAsync(db, ancestor, ct) is { } up)
        {
            if (ReferenceEquals(up, costCentre) || (costCentre.Id != 0 && up.Id == costCentre.Id))
            {
                throw new CostCentreCycle(Labels.CostCentre(costCentre));
            }

            if (!visited.Add(up))
            {
                break;
            }

            ancestor = up;
        }
    }

    private static async Task<CostCentre?> ParentOfCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        if (costCentre.ParentCostCentre is { } navigated)
        {
            return navigated;
        }

        return costCentre.ParentCostCentreId is { } id
            ? await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct)
            : null;
    }

    private static async Task EnsureUniqueCostCentreCodeAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        var live = db.ChangeTracker.Entries<CostCentre>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            .Select(e => e.Entity)
            .Where(c => !ReferenceEquals(c, costCentre) && c.EntityId == costCentre.EntityId && c.DeletedAt == null)
            .ToList();
        if (live.Any(c => string.Equals(c.Code, costCentre.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateCostCentreCode(costCentre.Code);
        }

        // Stored rows are compared in memory, so that the case rule matches the one used for tracked rows.
        var trackedIds = db.ChangeTracker.Entries<CostCentre>().Select(e => e.Entity.Id).ToHashSet();
        var stored = await db.Unscoped<CostCentre>()
            .Where(c => c.EntityId == costCentre.EntityId && c.Id != costCentre.Id)
            .Select(c => new { c.Id, c.Code })
            .ToListAsync(ct);
        if (stored.Any(c => !trackedIds.Contains(c.Id) && string.Equals(c.Code, costCentre.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateCostCentreCode(costCentre.Code);
        }
    }

    internal static async Task<bool> HasChildCostCentresAsync(AccountingDbContext db, long costCentreId, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<CostCentre>().Where(e => e.State != EntityState.Detached).ToList();
        if (tracked.Any(e => e.Entity.ParentCostCentreId == costCentreId && e.Entity.DeletedAt == null && e.State != EntityState.Deleted))
        {
            return true;
        }

        var trackedIds = tracked.Select(e => e.Entity.Id).ToHashSet();
        return await db.Unscoped<CostCentre>()
            .AnyAsync(c => c.ParentCostCentreId == costCentreId && c.DeletedAt == null && !trackedIds.Contains(c.Id), ct);
    }

    /// <summary>Checks the cost centre of an entry's main account or a line's account. Returns the cost centre in use, if any.</summary>
    internal static async Task<CostCentre?> CheckCostCentreUseAsync(AccountingDbContext db, Account account, long entityId, long? costCentreId,
        CostCentre? navigated, bool checkUse, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var costCentre = navigated is { Id: 0 }
            ? navigated
            : costCentreId is { } id
                ? await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct)
                  ?? throw new InvalidCostCentre("does not exist")
                : null;

        if (costCentre is null)
        {
            if (checkUse && options.CostCentreRequiredFor.Contains(account.AccountType))
            {
                throw new CostCentreRequired(Labels.Account(options, account, true));
            }

            return null;
        }

        // Inactive cost centres stay valid on rows already saved, so only new or re-pointed rows are checked.
        if (checkUse)
        {
            var label = Labels.CostCentre(costCentre);
            if (costCentre.EntityId != entityId)
            {
                throw new InvalidCostCentre(label + " must belong to the same Entity");
            }

            if (costCentre.DeletedAt is not null)
            {
                throw new InvalidCostCentre(label + " is deleted");
            }

            if (!costCentre.IsActive)
            {
                throw new InvalidCostCentre(label + " is inactive");
            }
        }

        return costCentre;
    }
}
