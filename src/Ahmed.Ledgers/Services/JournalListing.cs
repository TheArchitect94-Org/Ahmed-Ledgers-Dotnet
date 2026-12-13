using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>One posting of an entry: the account it hits, its side and amount in the reporting currency, and its cost centre code.</summary>
public sealed record JournalLineRow(string AccountName, int AccountCode, Side Side, decimal Amount, string? CostCentreCode);

/// <summary>An entry of a journal listing, with its postings and their debit and credit totals.</summary>
public sealed record JournalEntryRow(long Id, string Number, DateTime EntryDate, EntryKind EntryKind, string? Reference, string Narration,
    long? PartyId, string? PartyCode, IReadOnlyList<JournalLineRow> Lines, decimal Debit, decimal Credit);

/// <summary>The total debits and credits of a journal listing.</summary>
public sealed record JournalTotals(decimal Debit, decimal Credit);

/// <summary>The entries of an entity over a period with their postings, as a journal or, filtered by kind, as a day book.</summary>
public static class JournalListing
{
    /// <summary>The non-deleted entries dated in the period, in number order, with their postings. A kind limits the list to that kind.</summary>
    public static async Task<IReadOnlyList<JournalEntryRow>> GetEntriesAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        EntryKind? kind = null, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var entries = (await db.Unscoped<Entry>()
                .Where(e => e.EntityId == entity.Id && e.EntryDate >= first && e.EntryDate <= last && (kind == null || e.EntryKind == kind))
                .ToListAsync(ct))
            .OrderBy(e => e.Number, StringComparer.Ordinal)
            .ThenBy(e => e.Id)
            .ToList();

        var postings = await (from p in db.Unscoped<Posting>()
                              join e in db.Unscoped<Entry>() on p.EntryId equals e.Id
                              where e.EntityId == entity.Id && e.EntryDate >= first && e.EntryDate <= last && (kind == null || e.EntryKind == kind)
                              select new { p.Id, p.EntryId, p.PostAccountId, p.Side, p.Amount, p.CostCentreId })
            .ToListAsync(ct);

        var accounts = await db.Accounts.IgnoreQueryFilters()
            .Where(a => a.EntityId == entity.Id)
            .ToDictionaryAsync(a => a.Id, a => (a.Name, a.Code), ct);
        var costCentres = await db.CostCentres.IgnoreQueryFilters()
            .Where(c => c.EntityId == entity.Id)
            .ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var parties = await db.Parties.IgnoreQueryFilters()
            .Where(p => p.EntityId == entity.Id)
            .ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var linesByEntry = postings
            .OrderBy(p => p.Id)
            .GroupBy(p => p.EntryId)
            .ToDictionary(g => g.Key, g => g.Select(p =>
            {
                var (name, code) = accounts[p.PostAccountId];
                return new JournalLineRow(name, code, p.Side, p.Amount,
                    p.CostCentreId is { } costCentreId ? costCentres[costCentreId] : null);
            }).ToList());

        return entries.Select(e =>
        {
            var lines = linesByEntry.GetValueOrDefault(e.Id) ?? [];
            return new JournalEntryRow(e.Id, e.Number, e.EntryDate, e.EntryKind, e.Reference, e.Narration, e.PartyId,
                e.PartyId is { } partyId ? parties[partyId] : null, lines,
                lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount),
                lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount));
        }).ToList();
    }

    /// <summary>The entries of one kind dated in the period, in number order, with their postings.</summary>
    public static Task<IReadOnlyList<JournalEntryRow>> DayBookAsync(LedgerDbContext db, Entity entity, EntryKind kind, DateTime start,
        DateTime end, CancellationToken ct = default) =>
        GetEntriesAsync(db, entity, start, end, kind, ct);

    /// <summary>The total debits and total credits of the rows. They are equal when every entry balances.</summary>
    public static JournalTotals TotalsOf(IEnumerable<JournalEntryRow> rows)
    {
        var list = rows.ToList();
        return new JournalTotals(list.Sum(r => r.Debit), list.Sum(r => r.Credit));
    }
}
