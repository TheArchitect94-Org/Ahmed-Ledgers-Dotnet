using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A missing run or a repeated number in an entry number sequence. A duplicate has From equal to To and Duplicate set.</summary>
public sealed record NumberGap(EntryKind Kind, string Prefix, int From, int To, bool Duplicate);

/// <summary>The postings whose hash fails, the number gaps and duplicates, and the entries without documents of a period.</summary>
public sealed record IntegrityReportResult(IReadOnlyList<long> HashFailures, IReadOnlyList<NumberGap> NumberGaps,
    IReadOnlyList<Entry> EntriesWithoutDocuments);

/// <summary>Checks a period for altered postings, gaps and duplicates in entry numbers, and entries without source documents.</summary>
public static class IntegrityReport
{
    /// <summary>The integrity of the postings and entries dated from the start to the end of the period, both days included.</summary>
    public static async Task<IntegrityReportResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var postings = await db.Unscoped<Posting>().AsNoTracking()
            .Where(p => p.EntityId == entity.Id && p.PostingDate >= first && p.PostingDate <= last && p.DeletedAt == null)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        var hashFailures = new List<long>();
        foreach (var row in postings)
        {
            if (!await Poster.RowVerifiesAsync(db, row, ct))
            {
                hashFailures.Add(row.Id);
            }
        }

        var numbers = await db.Unscoped<Entry>().AsNoTracking()
            .Where(e => e.EntityId == entity.Id && e.EntryDate >= first && e.EntryDate <= last && e.DeletedAt == null)
            .Select(e => new { e.EntryKind, e.Number })
            .ToListAsync(ct);

        var sequences = new Dictionary<(EntryKind Kind, string Prefix), List<int>>();
        foreach (var number in numbers)
        {
            if (TryParse(number.Number, out var prefix, out var sequence))
            {
                var key = (number.EntryKind, prefix);
                if (!sequences.TryGetValue(key, out var list))
                {
                    list = [];
                    sequences[key] = list;
                }

                list.Add(sequence);
            }
        }

        var gaps = new List<NumberGap>();
        foreach (var ((kind, prefix), list) in sequences.OrderBy(s => s.Key.Kind).ThenBy(s => s.Key.Prefix, StringComparer.Ordinal))
        {
            var counts = list.GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
            var used = counts.Keys.Order().ToList();
            var found = new List<NumberGap>();
            for (var i = 1; i < used.Count; i++)
            {
                if (used[i] > used[i - 1] + 1)
                {
                    found.Add(new NumberGap(kind, prefix, used[i - 1] + 1, used[i] - 1, false));
                }
            }

            found.AddRange(used.Where(s => counts[s] > 1).Select(s => new NumberGap(kind, prefix, s, s, true)));
            gaps.AddRange(found.OrderBy(g => g.From));
        }

        var withoutDocuments = await EntryDocuments.EntriesWithoutDocumentsAsync(db, entity, first, end, ct);

        return new IntegrityReportResult(hashFailures, gaps, withoutDocuments);
    }

    private static bool TryParse(string number, out string prefix, out int sequence)
    {
        var slash = number.IndexOf('/');
        prefix = slash < 0 ? "" : number[..(slash + 1)];
        sequence = 0;
        return slash >= 0 && int.TryParse(number.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out sequence);
    }
}
