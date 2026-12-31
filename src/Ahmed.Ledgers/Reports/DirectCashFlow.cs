using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>Cash received from or paid to the counter accounts of one account type, with the type's label.</summary>
public sealed record DirectCashFlowLine(AccountType CounterType, string Label, decimal Amount);

/// <summary>The direct cash flow of a period: receipts and payments by counter account type, the net flow and the cash balances.</summary>
public sealed record DirectCashFlowResult(
    IReadOnlyList<DirectCashFlowLine> Receipts,
    IReadOnlyList<DirectCashFlowLine> Payments,
    decimal Net,
    decimal OpeningCash,
    decimal ClosingCash);

/// <summary>The direct cash flow of an entity over a period, from its bank accounts.</summary>
public static class DirectCashFlow
{
    /// <summary>Receipts and payments on bank accounts by counter account type; transfers between bank accounts are left out.</summary>
    public static async Task<DirectCashFlowResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var postings = await (from p in db.Unscoped<Posting>()
                              join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                              join c in db.Accounts.IgnoreQueryFilters() on p.CounterAccountId equals c.Id
                              where p.EntityId == entity.Id && p.PostingDate >= first && p.PostingDate <= last
                                    && a.AccountType == AccountType.Bank && c.AccountType != AccountType.Bank
                              select new BankPosting(c.AccountType, p.Side, p.Amount))
            .ToListAsync(ct);

        var receipts = Lines(postings.Where(p => p.Side == Side.Debit), db.LedgerOptions);
        var payments = Lines(postings.Where(p => p.Side == Side.Credit), db.LedgerOptions);
        var net = receipts.Sum(l => l.Amount) - payments.Sum(l => l.Amount);

        var bank = await db.SectionBalancesAsync(entity, [AccountType.Bank], first, end, fullBalance: true, ct);

        return new DirectCashFlowResult(receipts, payments, net, bank.SectionOpeningBalance, bank.SectionClosingBalance);
    }

    private static List<DirectCashFlowLine> Lines(IEnumerable<BankPosting> rows, LedgerOptions options) =>
        rows.GroupBy(r => r.CounterType)
            .Select(g => new DirectCashFlowLine(g.Key, Labels.AccountType(options, g.Key), g.Sum(r => r.Amount)))
            .OrderBy(l => l.Label, StringComparer.Ordinal)
            .ToList();

    private sealed record BankPosting(AccountType CounterType, Side Side, decimal Amount);
}
