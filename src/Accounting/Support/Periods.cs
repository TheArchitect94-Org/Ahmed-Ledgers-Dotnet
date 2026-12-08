namespace Accounting.Support;

/// <summary>
/// Reporting period arithmetic. A period is labelled by the calendar year it starts in: with a year start of July, the
/// period labelled 2025 runs from 1 July 2025 to 30 June 2026. This is ReportingPeriod's static helpers of the Laravel package.
/// </summary>
public static class Periods
{
    /// <summary>The label (calendar year) of the reporting period that contains <paramref name="date"/>.</summary>
    public static int Year(DateTime date, int yearStart) => date.Month < yearStart ? date.Year - 1 : date.Year;

    /// <summary>The first day of the reporting period labelled <paramref name="year"/>.</summary>
    public static DateTime YearStart(int year, int yearStart) => new(year, yearStart, 1, 0, 0, 0);

    /// <summary>The first day of the reporting period that contains <paramref name="date"/>.</summary>
    public static DateTime PeriodStart(DateTime date, int yearStart) => YearStart(Year(date, yearStart), yearStart);

    /// <summary>The last day of the reporting period that contains <paramref name="date"/>, at midnight.</summary>
    public static DateTime PeriodEnd(DateTime date, int yearStart) => PeriodStart(date, yearStart).AddYears(1).AddDays(-1);

    /// <summary>The last instant of the day of <paramref name="date"/>, for inclusive date range queries.</summary>
    public static DateTime EndOfDay(DateTime date) => date.Date.AddDays(1).AddTicks(-1);

    /// <summary>Truncates a timestamp to whole seconds, the precision the ledger hash uses.</summary>
    public static DateTime ToSecond(DateTime value) => new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Kind);
}
