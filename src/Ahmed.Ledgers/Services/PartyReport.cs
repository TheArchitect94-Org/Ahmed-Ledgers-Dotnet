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

/// <summary>The net balance of a party on one account: debits minus credits.</summary>
public sealed record PartyAccountBalance(Party Party, Account Account, decimal Balance);

/// <summary>Statements and balances of parties, from the postings that are tagged with a party.</summary>
public static class PartyReport
{
    /// <summary>The postings of the party, or of one of its accounts, in the period, with the balance before the period and at its end.</summary>
    public static async Task<PartyStatement> StatementAsync(LedgerDbContext db, Party party, DateTime start, DateTime end, CancellationToken ct,
        Account? account = null)
    {
        var entity = await db.RequireEntityAsync(party.EntityId, ct);
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(end);

        var postings = (await PartyPostingsAsync(db, party.EntityId, last, ct))
            .Where(p => p.PartyId == party.Id && (account is null || p.Account.Id == account.Id));
        var (opening, closing, rows) = StatementOf(postings, start.Date);

        return new PartyStatement(party, opening, closing, rows);
    }

    internal static (decimal Opening, decimal Closing, List<PartyStatementRow> Rows) StatementOf(IEnumerable<PartyPosting> postings, DateTime first)
    {
        var ordered = postings
            .OrderBy(p => p.PostingDate)
            .ThenBy(p => p.Id)
            .ToList();

        var opening = ordered.Where(p => p.PostingDate < first).Sum(Signed);
        var balance = opening;
        var rows = new List<PartyStatementRow>();
        foreach (var posting in ordered.Where(p => p.PostingDate >= first))
        {
            balance += Signed(posting);
            rows.Add(new PartyStatementRow(posting.PostingDate, posting.EntryNumber, posting.Account.Name,
                posting.Side == Side.Debit ? posting.Amount : 0m,
                posting.Side == Side.Credit ? posting.Amount : 0m,
                balance));
        }

        return (opening, balance, rows);
    }

    /// <summary>The non-zero balance of each non-deleted party of the entity on each account it touches, at the end date, ordered by party code and account name.</summary>
    public static async Task<IReadOnlyList<PartyAccountBalance>> BalancesAsync(LedgerDbContext db, Entity entity, DateTime endDate, CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(endDate);

        var parties = await db.Unscoped<Party>()
            .Where(p => p.EntityId == entity.Id && p.DeletedAt == null)
            .ToDictionaryAsync(p => p.Id, ct);
        var postings = await PartyPostingsAsync(db, entity.Id, last, ct);

        var balances = new List<PartyAccountBalance>();
        foreach (var group in postings.Where(p => p.PartyId is not null).GroupBy(p => (PartyId: p.PartyId!.Value, AccountId: p.Account.Id)))
        {
            if (!parties.TryGetValue(group.Key.PartyId, out var party))
            {
                continue;
            }

            var balance = group.Sum(Signed);
            if (balance != 0m)
            {
                balances.Add(new PartyAccountBalance(party, group.First().Account, balance));
            }
        }

        return balances
            .OrderBy(b => b.Party.Code, StringComparer.Ordinal)
            .ThenBy(b => b.Account.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static decimal Signed(PartyPosting posting) => posting.Side == Side.Debit ? posting.Amount : -posting.Amount;

    internal static async Task<List<PartyPosting>> PartyPostingsAsync(LedgerDbContext db, long entityId, DateTime last, CancellationToken ct)
    {
        var rows = await (from p in db.Unscoped<Posting>()
                          join a in db.Accounts.IgnoreQueryFilters() on p.PostAccountId equals a.Id
                          join e in db.Entries.IgnoreQueryFilters() on p.EntryId equals e.Id
                          where p.EntityId == entityId && p.PostingDate <= last
                          select new PartyPosting(p.Id, p.PartyId, a, p.PostingDate, e.Number, p.Side, p.Amount))
            .ToListAsync(ct);
        return rows;
    }

    internal sealed record PartyPosting(long Id, long? PartyId, Account Account, DateTime PostingDate, string EntryNumber, Side Side,
        decimal Amount);
}
