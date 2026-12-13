using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>An account's opening balance, debit and credit movements and closing balance over a period, in the reporting currency.</summary>
public sealed record ExtendedTrialBalanceRow(Account Account, decimal OpeningBalance, decimal DebitMovement, decimal CreditMovement,
    decimal ClosingBalance);

/// <summary>The debit and credit totals of the opening, movement and closing columns of an extended trial balance.</summary>
public sealed record ExtendedTrialBalanceTotals(DebitCredit Opening, DebitCredit Movement, DebitCredit Closing);

/// <summary>The rows of an extended trial balance and the totals of its columns.</summary>
public sealed record ExtendedTrialBalanceResult(IReadOnlyList<ExtendedTrialBalanceRow> Rows, ExtendedTrialBalanceTotals Totals);

/// <summary>Opening, movement and closing balances of the accounts of an entity over a period.</summary>
public static class ExtendedTrialBalance
{
    /// <summary>The non-deleted accounts with a non-zero opening, movement or closing balance, in account order. Balances are debit positive.</summary>
    public static async Task<ExtendedTrialBalanceResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var lines = await ClosingLinesAsync(db, entity, start, end, ct);
        var sides = await SideMovementsAsync(db, entity, start, end, ct);

        var rows = new List<ExtendedTrialBalanceRow>();
        foreach (var account in await AccountsAsync(db, entity, ct))
        {
            var (opening, closing) = lines.TryGetValue(account.Id, out var line) ? (line.OpeningBalance, line.ClosingBalance) : (0m, 0m);
            var (debit, credit) = sides.GetValueOrDefault(account.Id);
            if (opening == 0 && closing == 0 && debit == 0 && credit == 0)
            {
                continue;
            }

            rows.Add(new ExtendedTrialBalanceRow(account, opening, debit, credit, closing));
        }

        var totals = new ExtendedTrialBalanceTotals(
            SplitBySign(rows.Select(r => r.OpeningBalance)),
            new DebitCredit(rows.Sum(r => r.DebitMovement), rows.Sum(r => r.CreditMovement)),
            SplitBySign(rows.Select(r => r.ClosingBalance)));

        return new ExtendedTrialBalanceResult(rows, totals);
    }

    /// <summary>The non-deleted accounts of the entity, in account order.</summary>
    internal static async Task<List<Account>> AccountsAsync(LedgerDbContext db, Entity entity, CancellationToken ct) =>
        await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    /// <summary>The opening and closing balance of every account with a non-zero balance or movement, from the section balance machinery.</summary>
    internal static async Task<Dictionary<long, AccountLine>> ClosingLinesAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        var sections = await db.SectionBalancesAsync(entity, Enum.GetValues<AccountType>(), start, end, fullBalance: true, ct);
        return sections.Categories.SelectMany(c => c.Accounts).ToDictionary(line => line.Account.Id);
    }

    /// <summary>The debit and credit amounts posted to each account from start to the end of end, in the reporting currency.</summary>
    internal static async Task<Dictionary<long, (decimal Debit, decimal Credit)>> SideMovementsAsync(LedgerDbContext db, Entity entity,
        DateTime start, DateTime end, CancellationToken ct)
    {
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var totals = await db.Unscoped<Posting>()
            .Where(p => p.EntityId == entity.Id && p.PostingDate >= first && p.PostingDate <= last)
            .GroupBy(p => new { p.PostAccountId, p.Side })
            .Select(g => new { g.Key.PostAccountId, g.Key.Side, Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        return totals
            .GroupBy(t => t.PostAccountId)
            .ToDictionary(g => g.Key, g => (
                Debit: g.Where(t => t.Side == Side.Debit).Sum(t => t.Amount),
                Credit: g.Where(t => t.Side == Side.Credit).Sum(t => t.Amount)));
    }

    /// <summary>The positive balances summed as debits and the negative balances as credits, shown as positive amounts.</summary>
    internal static DebitCredit SplitBySign(IEnumerable<decimal> balances)
    {
        var list = balances.ToList();
        return new DebitCredit(list.Where(b => b > 0).Sum(), list.Where(b => b < 0).Sum(b => -b));
    }
}
