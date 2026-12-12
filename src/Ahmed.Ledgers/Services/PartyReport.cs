using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>One posting of a party statement: its debit and credit and the balance after it.</summary>
public sealed record PartyStatementRow(DateTime PostingDate, string EntryNumber, string AccountName, decimal Debit, decimal Credit,
    decimal RunningBalance);

/// <summary>A party's statement over a period, with its opening and closing balances.</summary>
public sealed record PartyStatement(Party Party, decimal OpeningBalance, decimal ClosingBalance, IReadOnlyList<PartyStatementRow> Rows);

/// <summary>The balance of a party at a date.</summary>
public sealed record PartyBalance(Party Party, decimal Balance);

/// <summary>Statements and balances of parties, from the postings on receivable and payable accounts.</summary>
public static class PartyReport
{
    private static readonly AccountType[] ControlTypes = [AccountType.Receivable, AccountType.Payable];

    /// <summary>The postings of the party in the period, with the balance before the period and at its end. Balance is debits minus credits.</summary>
    public static async Task<PartyStatement> StatementAsync(LedgerDbContext db, Party party, DateTime start, DateTime end, CancellationToken ct)
    {
        var entity = await db.RequireEntityAsync(party.EntityId, ct);
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var postings = (await PartyPostingsAsync(db, party.EntityId, last, ct))
            .Where(p => p.PartyId == party.Id)
            .OrderBy(p => p.PostingDate)
            .ThenBy(p => p.Id)
            .ToList();

        var opening = postings.Where(p => p.PostingDate < first).Sum(Signed);
        var balance = opening;
        var rows = new List<PartyStatementRow>();
        foreach (var posting in postings.Where(p => p.PostingDate >= first))
        {
            balance += Signed(posting);
            rows.Add(new PartyStatementRow(posting.PostingDate, posting.EntryNumber, posting.AccountName,
                posting.Side == Side.Debit ? posting.Amount : 0m,
                posting.Side == Side.Credit ? posting.Amount : 0m,
                balance));
        }

        return new PartyStatement(party, opening, balance, rows);
    }

    /// <summary>Each non-deleted party of the entity whose balance at the end date is not zero, ordered by code.</summary>
    public static async Task<IReadOnlyList<PartyBalance>> BalancesAsync(LedgerDbContext db, Entity entity, DateTime endDate, CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(endDate);

        var parties = await db.Unscoped<Party>()
            .Where(p => p.EntityId == entity.Id)
            .OrderBy(p => p.Code)
            .ToListAsync(ct);
        var postings = await PartyPostingsAsync(db, entity.Id, last, ct);
        var totals = postings
            .Where(p => p.PartyId is not null)
            .GroupBy(p => p.PartyId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(Signed));

        return parties
            .Select(p => new PartyBalance(p, totals.GetValueOrDefault(p.Id)))
            .Where(b => b.Balance != 0m)
            .ToList();
    }

    private static decimal Signed(PartyPosting posting) => posting.Side == Side.Debit ? posting.Amount : -posting.Amount;

    private static async Task<List<PartyPosting>> PartyPostingsAsync(LedgerDbContext db, long entityId, DateTime last, CancellationToken ct)
    {
        var rows = await (from p in db.Unscoped<Posting>()
                          join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                          join e in db.Entries.IgnoreQueryFilters() on p.EntryId equals e.Id
                          where p.EntityId == entityId && p.PartyId != null && p.PostingDate <= last
                          select new PartyPosting(p.Id, p.PartyId, p.PostingDate, e.Number, a.Name, a.AccountType, p.Side, p.Amount))
            .ToListAsync(ct);
        return rows.Where(r => ControlTypes.Contains(r.AccountType)).ToList();
    }

    private sealed record PartyPosting(long Id, long? PartyId, DateTime PostingDate, string EntryNumber, string AccountName,
        AccountType AccountType, Side Side, decimal Amount);
}
