using Accounting;
using Accounting.Exceptions;
using Accounting.Reports;

namespace Accounting.Tests.Feature;

/// <summary>
/// A statement needs the reporting period of its end date. The reference library finds it when the statement is created; here
/// the database is first read when the sections are loaded, so that is where a missing period is reported.
/// </summary>
public class StatementPeriodTests
{
    private static DateTime YearWithoutAPeriod => new(DateTime.Now.Year - 10, 6, 30);

    [Fact]
    public async Task IncomeStatementWithoutAReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new IncomeStatement(h.Db, h.Entity, null, YearWithoutAPeriod);

        var error = await Assert.ThrowsAsync<MissingReportingPeriod>(() => statement.GetSectionsAsync());
        Assert.Equal($"Entity 'Test Entity' has no reporting period defined for the year {YearWithoutAPeriod.Year}", error.Message);
    }

    [Fact]
    public async Task BalanceSheetWithoutAReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new BalanceSheet(h.Db, h.Entity, YearWithoutAPeriod);

        await Assert.ThrowsAsync<MissingReportingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task CashFlowStatementWithoutAReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new CashFlowStatement(h.Db, h.Entity, null, YearWithoutAPeriod);

        await Assert.ThrowsAsync<MissingReportingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task TrialBalanceWithoutAReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new TrialBalance(h.Db, h.Entity, YearWithoutAPeriod.Year);

        await Assert.ThrowsAsync<MissingReportingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task StatementsWithAReportingPeriodKeepIt()
    {
        await using var h = await Harness.CreateAsync();

        var incomeStatement = new IncomeStatement(h.Db, h.Entity);
        await incomeStatement.GetSectionsAsync();
        var cashFlow = new CashFlowStatement(h.Db, h.Entity);
        await cashFlow.GetSectionsAsync();

        Assert.Equal(h.Period.Id, incomeStatement.ReportingPeriod?.Id);
        Assert.Equal(h.Period.Id, cashFlow.ReportingPeriod?.Id);
    }
}
