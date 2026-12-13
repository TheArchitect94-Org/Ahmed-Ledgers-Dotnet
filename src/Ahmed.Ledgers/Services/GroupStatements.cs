using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;

namespace Ahmed.Ledgers.Services;

/// <summary>One entity of a group, with its figure for the statement: total assets for a balance sheet, net profit for an income statement.</summary>
public sealed record GroupMember(Entity Entity, decimal Amount);

/// <summary>The balance sheet of a group: the sum of each statement key over the root and its descendants.</summary>
public sealed record GroupBalanceSheetResult(IReadOnlyDictionary<string, decimal> Totals, IReadOnlyList<GroupMember> Members);

/// <summary>The income statement of a group: the sum of each statement key over the root and its descendants.</summary>
public sealed record GroupIncomeStatementResult(IReadOnlyDictionary<string, decimal> Totals, IReadOnlyList<GroupMember> Members);

/// <summary>Rolls the statements of an entity and its descendants up into one group figure.</summary>
public static class GroupStatements
{
    /// <summary>The balance sheet at the end date, summed over the group. Intercompany balances are not eliminated.</summary>
    public static async Task<GroupBalanceSheetResult> BalanceSheetAsync(LedgerDbContext db, Entity root, DateTime endDate, CancellationToken ct = default)
    {
        var rows = await MembersAsync(db, root, ct);
        var totals = new Dictionary<string, decimal>();
        var members = new List<GroupMember>();
        foreach (var row in rows)
        {
            var sheet = await new BalanceSheet(db, row.Entity, endDate).GetSectionsAsync(ct);
            Add(totals, sheet.Totals);
            Add(totals, sheet.Results);
            members.Add(new GroupMember(row.Entity, sheet.Totals[Statements.Assets]));
        }

        return new GroupBalanceSheetResult(totals, members);
    }

    /// <summary>The income statement from the start date to the end date, summed over the group. Intercompany balances are not eliminated.</summary>
    public static async Task<GroupIncomeStatementResult> IncomeStatementAsync(LedgerDbContext db, Entity root, DateTime start, DateTime end,
        CancellationToken ct = default)
    {
        var rows = await MembersAsync(db, root, ct);
        var totals = new Dictionary<string, decimal>();
        var members = new List<GroupMember>();
        foreach (var row in rows)
        {
            var statement = await new IncomeStatement(db, row.Entity, start, end).GetSectionsAsync(ct);
            Add(totals, statement.Totals);
            Add(totals, statement.Results);
            members.Add(new GroupMember(row.Entity, statement.Results[Statements.NetProfit]));
        }

        return new GroupIncomeStatementResult(totals, members);
    }

    private static async Task<IReadOnlyList<EntityHierarchyRow>> MembersAsync(LedgerDbContext db, Entity root, CancellationToken ct)
    {
        var rows = await EntityHierarchy.GetAsync(db, root, ct);
        foreach (var row in rows)
        {
            if (row.CurrencyCode is null)
            {
                throw new MissingReportingCurrency(row.Entity.Name);
            }
        }

        if (rows.Select(r => r.CurrencyCode).Distinct().Count() > 1)
        {
            throw new MixedGroupCurrencies(string.Join(", ", rows.Select(r => $"{r.Entity.Name} ({r.CurrencyCode})")));
        }

        return rows;
    }

    private static void Add(Dictionary<string, decimal> totals, IReadOnlyDictionary<string, decimal> values)
    {
        foreach (var (key, value) in values)
        {
            totals[key] = totals.GetValueOrDefault(key) + value;
        }
    }
}
