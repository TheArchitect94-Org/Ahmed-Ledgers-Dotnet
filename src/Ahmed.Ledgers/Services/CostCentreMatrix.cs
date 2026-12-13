using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A column of the cost centre matrix: a cost centre, or the column of postings without one (code empty, cost centre null).</summary>
public sealed record CostCentreColumn(string Code, string Name, CostCentre? CostCentre);

/// <summary>An account of the cost centre matrix: its cells keyed by column code, and its total over all postings of the account.</summary>
public sealed record CostCentreMatrixRow(Account Account, IReadOnlyDictionary<string, decimal> Cells, decimal Total);

/// <summary>The cost centre matrix of a period: the columns, the account rows, the result of each column and the grand total.</summary>
public sealed record CostCentreMatrixResult(
    IReadOnlyList<CostCentreColumn> Columns,
    IReadOnlyList<CostCentreMatrixRow> Rows,
    IReadOnlyDictionary<string, decimal> ColumnTotals,
    decimal GrandTotal);

/// <summary>Revenue and expense accounts by cost centre over a period.</summary>
public static class CostCentreMatrix
{
    /// <summary>The revenue and expense accounts by cost centre over a period, with each cost centre rolled up over its descendants.</summary>
    public static async Task<CostCentreMatrixResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(end);

        var costCentres = await db.Unscoped<CostCentre>()
            .Where(c => c.EntityId == entity.Id && c.DeletedAt == null)
            .OrderBy(c => c.Code)
            .ToListAsync(ct);
        var byId = costCentres.ToDictionary(c => c.Id);

        var postings = await (from p in db.Unscoped<Posting>()
                              join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                              where p.EntityId == entity.Id && p.PostingDate >= start && p.PostingDate <= last
                              select new { Account = a, p.CostCentreId, p.Side, p.Amount })
            .ToListAsync(ct);

        var accounts = new Dictionary<long, Account>();
        var own = new Dictionary<(long AccountId, long CostCentreId), decimal>();
        foreach (var posting in postings)
        {
            var type = posting.Account.AccountType;
            var isRevenue = CostCentreReport.RevenueTypes.Contains(type);
            if (!isRevenue && !CostCentreReport.ExpenseTypes.Contains(type)
                || posting.CostCentreId is { } unknown && !byId.ContainsKey(unknown))
            {
                continue;
            }

            var cell = isRevenue
                ? (posting.Side == Side.Credit ? posting.Amount : -posting.Amount)
                : (posting.Side == Side.Debit ? posting.Amount : -posting.Amount);
            var key = (posting.Account.Id, posting.CostCentreId ?? 0);
            own[key] = own.GetValueOrDefault(key) + cell;
            accounts[posting.Account.Id] = posting.Account;
        }

        var rolled = new Dictionary<(long AccountId, long CostCentreId), decimal>();
        var active = new HashSet<long>();
        foreach (var ((accountId, costCentreId), value) in own)
        {
            if (costCentreId == 0)
            {
                rolled[(accountId, 0)] = rolled.GetValueOrDefault((accountId, 0)) + value;
                continue;
            }

            foreach (var id in Chain(costCentreId, byId))
            {
                active.Add(id);
                rolled[(accountId, id)] = rolled.GetValueOrDefault((accountId, id)) + value;
            }
        }

        var columns = costCentres
            .Where(c => active.Contains(c.Id))
            .Select(c => new CostCentreColumn(c.Code, c.Name, c))
            .ToList();
        if (own.Keys.Any(k => k.CostCentreId == 0))
        {
            columns.Add(new CostCentreColumn("", "No cost centre", null));
        }

        var keys = columns.Select(c => (c.Code, Id: c.CostCentre?.Id ?? 0)).ToList();
        var ordered = accounts.Values
            .OrderBy(a => a.AccountType)
            .ThenBy(a => a.Code)
            .ThenBy(a => a.Id)
            .ToList();

        var rows = ordered
            .Select(account =>
            {
                var cells = keys.ToDictionary(k => k.Code, k => rolled.GetValueOrDefault((account.Id, k.Id)), StringComparer.Ordinal);
                var total = own.Where(o => o.Key.AccountId == account.Id).Sum(o => o.Value);
                return new CostCentreMatrixRow(account, cells, total);
            })
            .ToList();

        var columnTotals = keys.ToDictionary(k => k.Code,
            k => ordered.Sum(a => Sign(a) * rolled.GetValueOrDefault((a.Id, k.Id))), StringComparer.Ordinal);
        var grandTotal = own.Sum(o => Sign(accounts[o.Key.AccountId]) * o.Value);

        return new CostCentreMatrixResult(columns, rows, columnTotals, grandTotal);
    }

    private static decimal Sign(Account account) => CostCentreReport.RevenueTypes.Contains(account.AccountType) ? 1m : -1m;

    private static IEnumerable<long> Chain(long id, IReadOnlyDictionary<long, CostCentre> byId)
    {
        var seen = new HashSet<long>();
        var current = id;
        while (byId.TryGetValue(current, out var costCentre) && seen.Add(current))
        {
            yield return current;
            if (costCentre.ParentCostCentreId is not { } parent)
            {
                yield break;
            }

            current = parent;
        }
    }
}
