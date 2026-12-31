using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A cost centre's revenue, expense and result over a period, including all of its descendants.</summary>
public sealed record CostCentreResult(CostCentre CostCentre, int Depth, decimal Revenue, decimal Expense, decimal Result);

/// <summary>Revenue, expense and result of each cost centre of an entity over a period.</summary>
public static class CostCentreReport
{
    internal static readonly AccountType[] RevenueTypes = [AccountType.OperatingRevenue, AccountType.NonOperatingRevenue];

    internal static readonly AccountType[] ExpenseTypes =
        [AccountType.DirectExpense, AccountType.OperatingExpense, AccountType.OverheadExpense, AccountType.OtherExpense];

    /// <summary>The non-deleted cost centres of the entity, parents before children, with their figures rolled up.</summary>
    public static async Task<IReadOnlyList<CostCentreResult>> ResultAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(end);

        var costCentres = await db.Unscoped<CostCentre>()
            .Where(c => c.EntityId == entity.Id)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);

        var rows = await (from p in db.Unscoped<Posting>()
                          join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                          where p.EntityId == entity.Id && p.CostCentreId != null && p.PostingDate >= start && p.PostingDate <= last
                          select new { CostCentreId = p.CostCentreId!.Value, a.AccountType, p.Side, p.Amount })
            .ToListAsync(ct);

        var own = new Dictionary<long, (decimal Revenue, decimal Expense)>();
        foreach (var row in rows)
        {
            var (revenue, expense) = own.GetValueOrDefault(row.CostCentreId);
            if (RevenueTypes.Contains(row.AccountType))
            {
                revenue += row.Side == Side.Credit ? row.Amount : -row.Amount;
            }
            else if (ExpenseTypes.Contains(row.AccountType))
            {
                expense += row.Side == Side.Debit ? row.Amount : -row.Amount;
            }

            own[row.CostCentreId] = (revenue, expense);
        }

        var ids = costCentres.Select(c => c.Id).ToHashSet();
        var children = costCentres
            .Where(c => c.ParentCostCentreId is { } parent && ids.Contains(parent))
            .GroupBy(c => c.ParentCostCentreId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var ordered = new List<(CostCentre CostCentre, int Depth)>();
        var visited = new HashSet<long>();
        void Walk(CostCentre costCentre, int depth)
        {
            if (!visited.Add(costCentre.Id))
            {
                return;
            }

            ordered.Add((costCentre, depth));
            if (children.TryGetValue(costCentre.Id, out var kids))
            {
                foreach (var kid in kids)
                {
                    Walk(kid, depth + 1);
                }
            }
        }

        foreach (var root in costCentres.Where(c => c.ParentCostCentreId is not { } parent || !ids.Contains(parent)))
        {
            Walk(root, 0);
        }

        // Every descendant follows its ancestor in the walk, so visiting the walk backwards adds each subtree into its parent in turn.
        var totals = ordered.ToDictionary(o => o.CostCentre.Id, o => own.GetValueOrDefault(o.CostCentre.Id));
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            var costCentre = ordered[i].CostCentre;
            if (costCentre.ParentCostCentreId is { } parentId && totals.TryGetValue(parentId, out var parent))
            {
                var child = totals[costCentre.Id];
                totals[parentId] = (parent.Revenue + child.Revenue, parent.Expense + child.Expense);
            }
        }

        return ordered
            .Select(o =>
            {
                var (revenue, expense) = totals[o.CostCentre.Id];
                return new CostCentreResult(o.CostCentre, o.Depth, revenue, expense, revenue - expense);
            })
            .ToList();
    }
}
