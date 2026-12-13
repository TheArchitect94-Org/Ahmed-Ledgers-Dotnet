using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Reports;

/// <summary>The balance sheets at a current and a prior date, and the change in each total and result, current minus prior.</summary>
public sealed record ComparativeBalanceSheetResult(BalanceSheetResult Current, BalanceSheetResult Prior,
    IReadOnlyDictionary<string, decimal> Change);

/// <summary>The income statements of a current and a prior period, and the change in each total and result, current minus prior.</summary>
public sealed record ComparativeIncomeStatementResult(IncomeStatementResult Current, IncomeStatementResult Prior,
    IReadOnlyDictionary<string, decimal> Change);

/// <summary>The balance sheet and the income statement of an entity for two dates or periods, side by side.</summary>
public static class ComparativeStatements
{
    /// <summary>The balance sheet at each end date, and the change of each total and result between them.</summary>
    public static async Task<ComparativeBalanceSheetResult> BalanceSheetAsync(LedgerDbContext db, Entity entity, DateTime currentEnd,
        DateTime priorEnd, CancellationToken ct = default)
    {
        var current = await new BalanceSheet(db, entity, currentEnd).GetSectionsAsync(ct);
        var prior = await new BalanceSheet(db, entity, priorEnd).GetSectionsAsync(ct);

        return new ComparativeBalanceSheetResult(current, prior,
            Change(Combine(current.Totals, current.Results), Combine(prior.Totals, prior.Results)));
    }

    /// <summary>The income statement of each period, and the change of each total and result between them.</summary>
    public static async Task<ComparativeIncomeStatementResult> IncomeStatementAsync(LedgerDbContext db, Entity entity, DateTime currentStart,
        DateTime currentEnd, DateTime priorStart, DateTime priorEnd, CancellationToken ct = default)
    {
        var current = await new IncomeStatement(db, entity, currentStart, currentEnd).GetSectionsAsync(ct);
        var prior = await new IncomeStatement(db, entity, priorStart, priorEnd).GetSectionsAsync(ct);

        return new ComparativeIncomeStatementResult(current, prior,
            Change(Combine(current.Totals, current.Results), Combine(prior.Totals, prior.Results)));
    }

    private static Dictionary<string, decimal> Combine(IReadOnlyDictionary<string, decimal> totals, IReadOnlyDictionary<string, decimal> results) =>
        totals.Concat(results).ToDictionary(pair => pair.Key, pair => pair.Value);

    private static IReadOnlyDictionary<string, decimal> Change(IReadOnlyDictionary<string, decimal> current,
        IReadOnlyDictionary<string, decimal> prior) =>
        current.Keys.Union(prior.Keys).ToDictionary(key => key, key => current.GetValueOrDefault(key) - prior.GetValueOrDefault(key));
}
