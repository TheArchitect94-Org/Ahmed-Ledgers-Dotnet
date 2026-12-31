using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>The income statements of an entity for several periods, one column for each period, with a label for each period and the keys of the rows.</summary>
public sealed record MultiPeriodIncomeStatementResult(IReadOnlyList<string> Labels, IReadOnlyList<IncomeStatementResult> Columns, IReadOnlyList<string> Keys);

/// <summary>The income statement of an entity for each of several periods, side by side.</summary>
public static class MultiPeriodIncomeStatement
{
    /// <summary>The income statement of each period, in the order given. Labels are the period starts as yyyy-MM, and Keys are the totals and results of all the columns.</summary>
    public static async Task<MultiPeriodIncomeStatementResult> GetAsync(LedgerDbContext db, Entity entity,
        IReadOnlyList<(DateTime Start, DateTime End)> periods, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        ArgumentNullException.ThrowIfNull(periods);
        if (periods.Count == 0)
        {
            throw new ArgumentException("At least one period is needed.", nameof(periods));
        }

        var labels = new List<string>();
        var columns = new List<IncomeStatementResult>();
        foreach (var (start, end) in periods)
        {
            labels.Add(start.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            columns.Add(await new IncomeStatement(db, entity, start, end).GetSectionsAsync(ct));
        }

        return new MultiPeriodIncomeStatementResult(labels, columns, StatementKeys.Union(columns.Select(c => (c.Totals, c.Results))));
    }
}
