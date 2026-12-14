using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Reports;

/// <summary>The trial balances of an entity at several end dates, one column for each date, with a label for each date.</summary>
public sealed record MultiPeriodTrialBalanceResult(IReadOnlyList<string> Labels, IReadOnlyList<TrialBalanceResult> Columns);

/// <summary>The trial balance of an entity at each of several end dates, side by side.</summary>
public static class MultiPeriodTrialBalance
{
    /// <summary>The trial balance at each end date, in the order given. Labels are the end dates as yyyy-MM-dd.</summary>
    public static async Task<MultiPeriodTrialBalanceResult> GetAsync(LedgerDbContext db, Entity entity, IReadOnlyList<DateTime> endDates,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        ArgumentNullException.ThrowIfNull(endDates);
        if (endDates.Count == 0)
        {
            throw new ArgumentException("At least one end date is needed.", nameof(endDates));
        }

        var labels = new List<string>();
        var columns = new List<TrialBalanceResult>();
        foreach (var endDate in endDates)
        {
            labels.Add(endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            columns.Add(await new TrialBalance(db, entity, endDate).GetSectionsAsync(ct));
        }

        return new MultiPeriodTrialBalanceResult(labels, columns);
    }
}
