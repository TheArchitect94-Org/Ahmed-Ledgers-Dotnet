using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Reports;

/// <summary>The income statement results of consecutive calendar months, with a label for each month and one column of results per month.</summary>
public sealed record MonthlyIncomeStatementResult(IReadOnlyList<string> MonthLabels, IReadOnlyList<IReadOnlyDictionary<string, decimal>> Columns);

/// <summary>The income statement of an entity for each calendar month of a year.</summary>
public static class MonthlyIncomeStatement
{
    /// <summary>The income statement results of each month, starting with the month of the start date. Labels are the month and year, such as Jan 2026.</summary>
    public static async Task<MonthlyIncomeStatementResult> GetAsync(LedgerDbContext db, Entity entity, DateTime yearStart, int months,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        ArgumentOutOfRangeException.ThrowIfLessThan(months, 1);
        var first = new DateTime(yearStart.Year, yearStart.Month, 1);

        var labels = new List<string>();
        var columns = new List<IReadOnlyDictionary<string, decimal>>();
        for (var i = 0; i < months; i++)
        {
            var start = first.AddMonths(i);
            var end = start.AddMonths(1).AddDays(-1);
            var statement = await new IncomeStatement(db, entity, start, end).GetSectionsAsync(ct);
            labels.Add(start.ToString("MMM yyyy", CultureInfo.InvariantCulture));
            columns.Add(statement.Results);
        }

        return new MonthlyIncomeStatementResult(labels, columns);
    }
}
