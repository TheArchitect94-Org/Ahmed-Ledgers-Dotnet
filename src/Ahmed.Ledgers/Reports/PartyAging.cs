using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Reports;

/// <summary>The outstanding amount of one party's open items in each aging bracket, and in total. A row with no party holds the items that have none.</summary>
public sealed record PartyAgingRow(Party? Party, IReadOnlyDictionary<string, decimal> Brackets, decimal Total);

/// <summary>The aging of the open items of a type, by party: one row per party, and the totals of every row in each bracket.</summary>
public sealed record PartyAgingResult(IReadOnlyList<PartyAgingRow> Rows, IReadOnlyDictionary<string, decimal> Brackets, decimal Total);

/// <summary>The outstanding amount of a bracket of an aging.</summary>
public sealed record PartyAgingBucket(string Label, decimal Amount);

/// <summary>Ages the open items of a receivable or payable type by party.</summary>
public static class PartyAging
{
    /// <summary>The aging of the open items at an end date. Parties are ordered by code and the items with no party come last.</summary>
    public static async Task<PartyAgingResult> GetAsync(LedgerDbContext db, Entity entity, DateTime endDate, AccountType type,
        CancellationToken ct = default)
    {
        var items = (await OpenItems.GetAsync(db, entity, endDate, type, ct)).Rows;
        var brackets = db.LedgerOptions.AgingScheduleBrackets;

        var rows = items.GroupBy(r => r.Party?.Id)
            .Select(group =>
            {
                var totals = BracketTotals(group, brackets, endDate);
                return new PartyAgingRow(group.First().Party, totals, totals.Values.Sum());
            })
            .OrderBy(r => r.Party is null)
            .ThenBy(r => r.Party?.Code, StringComparer.Ordinal)
            .ToList();

        var all = BracketTotals(items, brackets, endDate);
        return new PartyAgingResult(rows, all, all.Values.Sum());
    }

    /// <summary>The outstanding amount of the items in each bracket, in the order of the brackets.</summary>
    internal static IReadOnlyList<PartyAgingBucket> Buckets(IEnumerable<OpenItemRow> items, IReadOnlyList<AgingBracket> brackets,
        DateTime endDate)
    {
        var totals = BracketTotals(items, brackets, endDate);
        return brackets.Select(b => new PartyAgingBucket(b.Label, totals[b.Label])).ToList();
    }

    private static Dictionary<string, decimal> BracketTotals(IEnumerable<OpenItemRow> items, IReadOnlyList<AgingBracket> brackets,
        DateTime endDate)
    {
        var totals = new Dictionary<string, decimal>();
        foreach (var bracket in brackets)
        {
            totals[bracket.Label] = 0m;
        }

        foreach (var item in items)
        {
            var age = (int)Math.Abs((endDate - item.Entry.EntryDate).TotalDays);
            totals[AgingSchedule.BracketFor(brackets, age).Label] += item.Outstanding;
        }

        return totals;
    }
}
