using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A control account's closing balance, the total of its party balances, its opening balance and its party-less postings. Balances are debit positive.</summary>
public sealed record ControlReconciliationRow(Account Account, decimal ControlBalance, decimal PartyTotal, decimal OpeningBalance,
    decimal PartylessPostings, decimal Difference);

/// <summary>Compares the receivable and payable control accounts with the balances of their parties.</summary>
public static class ControlReconciliation
{
    /// <summary>One row per receivable and payable account with a balance or party-tagged postings, ordered by account code. The difference is the control balance minus the party total.</summary>
    public static async Task<IReadOnlyList<ControlReconciliationRow>> GetAsync(LedgerDbContext db, Entity entity, DateTime endDate,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var reportingCurrency = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        var last = PeriodMath.EndOfDay(endDate);
        var year = PeriodMath.Year(endDate, entity.YearStart);

        var accounts = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id && a.DeletedAt == null
                        && (a.AccountType == AccountType.Receivable || a.AccountType == AccountType.Payable))
            .OrderBy(a => a.Code)
            .ThenBy(a => a.Id)
            .ToListAsync(ct);
        var ids = accounts.Select(a => a.Id).ToList();

        var postings = await db.Unscoped<Posting>()
            .Where(p => p.EntityId == entity.Id && p.PostingDate <= last && ids.Contains(p.PostAccountId))
            .GroupBy(p => new { p.PostAccountId, Partyless = p.PartyId == null, p.Side })
            .Select(g => new { g.Key.PostAccountId, g.Key.Partyless, g.Key.Side, Amount = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        var partyBalances = await PartyReport.BalancesAsync(db, entity, endDate, ct);

        var rows = new List<ControlReconciliationRow>();
        foreach (var account in accounts)
        {
            var mine = postings.Where(p => p.PostAccountId == account.Id).ToList();
            var hasPartyPostings = mine.Any(p => !p.Partyless);
            var controlBalance = (await db.ClosingBalanceAsync(account, endDate, null, ct))[reportingCurrency];
            var partyTotal = partyBalances.Where(b => b.Account.Id == account.Id).Sum(b => b.Balance);
            if (controlBalance == 0m && partyTotal == 0m && !hasPartyPostings)
            {
                continue;
            }

            var opening = (await db.OpeningBalanceAsync(account, year, null, ct))[reportingCurrency];
            var partyless = mine.Where(p => p.Partyless).Sum(p => p.Side == Side.Debit ? p.Amount : -p.Amount);
            rows.Add(new ControlReconciliationRow(account, controlBalance, partyTotal, opening, partyless, controlBalance - partyTotal));
        }

        return rows;
    }
}
