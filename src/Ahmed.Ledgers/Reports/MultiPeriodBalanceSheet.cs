using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>The balance sheets of an entity at several end dates, one column for each date, with a label for each date and the keys of the rows.</summary>
public sealed record MultiPeriodBalanceSheetResult(IReadOnlyList<string> Labels, IReadOnlyList<BalanceSheetResult> Columns, IReadOnlyList<string> Keys);

/// <summary>The balance sheet of an entity at each of several end dates, side by side.</summary>
public static class MultiPeriodBalanceSheet
{
    /// <summary>The balance sheet at each end date, in the order given. Labels are the end dates as yyyy-MM-dd.</summary>
    public static async Task<MultiPeriodBalanceSheetResult> GetAsync(LedgerDbContext db, Entity entity, IReadOnlyList<DateTime> endDates,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        ArgumentNullException.ThrowIfNull(endDates);
        if (endDates.Count == 0)
        {
            throw new ArgumentException("At least one end date is needed.", nameof(endDates));
        }

        var labels = new List<string>();
        var columns = new List<BalanceSheetResult>();
        foreach (var endDate in endDates)
        {
            labels.Add(endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            columns.Add(await new BalanceSheet(db, entity, endDate).GetSectionsAsync(ct));
        }

        return new MultiPeriodBalanceSheetResult(labels, columns, StatementKeys.Union(columns.Select(c => (c.Totals, c.Results))));
    }
}
