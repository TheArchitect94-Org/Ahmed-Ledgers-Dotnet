using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A party's revenue, expense and result over a period; the no-party row has a null party and no rank.</summary>
public sealed record PartyProfitAndLossRow(Party? Party, decimal Revenue, decimal Expense, decimal Result, int? Rank);

/// <summary>The profit and loss of each party over a period, with the totals of all rows.</summary>
public sealed record PartyProfitAndLossResult(
    IReadOnlyList<PartyProfitAndLossRow> Rows,
    decimal TotalRevenue,
    decimal TotalExpense,
    decimal TotalResult);

/// <summary>Revenue and expense of each party of an entity over a period.</summary>
public static class PartyProfitAndLoss
{
    /// <summary>The revenue, expense and result of each party with postings on revenue or expense accounts, ranked by revenue.</summary>
    public static async Task<PartyProfitAndLossResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(end);

        var postings = await (from p in db.Unscoped<Posting>()
                              join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                              where p.EntityId == entity.Id && p.PostingDate >= start && p.PostingDate <= last
                              select new { a.AccountType, p.PartyId, p.Side, p.Amount })
            .ToListAsync(ct);

        var parties = await db.Unscoped<Party>()
            .Where(p => p.EntityId == entity.Id)
            .ToDictionaryAsync(p => p.Id, ct);

        var totals = postings
            .Where(p => CostCentreReport.RevenueTypes.Contains(p.AccountType) || CostCentreReport.ExpenseTypes.Contains(p.AccountType))
            .GroupBy(p => p.PartyId)
            .Select(g => new
            {
                PartyId = g.Key,
                Revenue = g.Where(p => CostCentreReport.RevenueTypes.Contains(p.AccountType))
                    .Sum(p => p.Side == Side.Credit ? p.Amount : -p.Amount),
                Expense = g.Where(p => CostCentreReport.ExpenseTypes.Contains(p.AccountType))
                    .Sum(p => p.Side == Side.Debit ? p.Amount : -p.Amount),
            })
            .ToList();

        var ordered = totals
            .OrderByDescending(t => t.Revenue)
            .ThenBy(t => t.PartyId is { } id ? parties[id].Code : null, StringComparer.Ordinal)
            .ToList();

        var rows = new List<PartyProfitAndLossRow>(ordered.Count);
        var rank = 0;
        foreach (var total in ordered)
        {
            var party = total.PartyId is { } id ? parties[id] : null;
            var ranked = total.PartyId is not null && total.Revenue > 0m;
            rows.Add(new PartyProfitAndLossRow(party, total.Revenue, total.Expense, total.Revenue - total.Expense,
                ranked ? ++rank : null));
        }

        var noParty = rows.Where(r => r.Party is null).ToList();
        rows = rows.Where(r => r.Party is not null).Concat(noParty).ToList();

        return new PartyProfitAndLossResult(
            rows,
            rows.Sum(r => r.Revenue),
            rows.Sum(r => r.Expense),
            rows.Sum(r => r.Result));
    }
}
