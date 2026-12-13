using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>The postings of one party, or of no party, on the receivable or payable accounts over a period, with their totals.</summary>
public sealed record SubLedgerGroup(Party? Party, decimal OpeningBalance, decimal DebitTotal, decimal CreditTotal, decimal ClosingBalance,
    IReadOnlyList<PartyStatementRow> Rows);

/// <summary>The party groups of a receivable or payable sub-ledger, and the sum of their closing balances.</summary>
public sealed record SubLedgerResult(AccountType Type, IReadOnlyList<SubLedgerGroup> Groups, decimal ControlTotal);

/// <summary>The receivable or payable postings of an entity over a period, grouped by party.</summary>
public static class SubLedger
{
    /// <summary>The groups of the postings on accounts of the type, by party code with the party-less group last. Balances are debit positive.</summary>
    public static async Task<SubLedgerResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end, AccountType type,
        CancellationToken ct = default)
    {
        if (type is not (AccountType.Receivable or AccountType.Payable))
        {
            throw new ArgumentException("A sub-ledger is listed for receivable or payable accounts only.", nameof(type));
        }

        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var postings = (await PartyReport.PartyPostingsAsync(db, entity.Id, last, ct))
            .Where(p => p.Account.AccountType == type)
            .ToList();
        var parties = await db.Unscoped<Party>()
            .Where(p => p.EntityId == entity.Id)
            .ToDictionaryAsync(p => p.Id, ct);

        var groups = postings
            .GroupBy(p => p.PartyId)
            .Select(g => (Party: g.Key is { } partyId ? parties[partyId] : null, Postings: g.ToList()))
            .OrderBy(g => g.Party is null ? 1 : 0)
            .ThenBy(g => g.Party?.Code, StringComparer.Ordinal)
            .Select(g =>
            {
                var (opening, closing, rows) = PartyReport.StatementOf(g.Postings, first);
                return new SubLedgerGroup(g.Party, opening, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit), closing, rows);
            })
            .ToList();

        return new SubLedgerResult(type, groups, groups.Sum(g => g.ClosingBalance));
    }
}
