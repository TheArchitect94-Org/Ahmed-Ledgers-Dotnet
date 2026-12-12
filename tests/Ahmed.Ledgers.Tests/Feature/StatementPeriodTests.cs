using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Reports;

namespace Ahmed.Ledgers.Tests.Feature;

public class StatementPeriodTests
{
    private static DateTime YearWithoutAPeriod => new(DateTime.Now.Year - 10, 6, 30);

    [Fact]
    public async Task IncomeStatementWithoutAPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new IncomeStatement(h.Db, h.Entity, null, YearWithoutAPeriod);

        var error = await Assert.ThrowsAsync<MissingPeriod>(() => statement.GetSectionsAsync());
        Assert.Equal($"Entity 'Test Entity' has no period defined for the year {YearWithoutAPeriod.Year}", error.Message);
    }

    [Fact]
    public async Task BalanceSheetWithoutAPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new BalanceSheet(h.Db, h.Entity, YearWithoutAPeriod);

        await Assert.ThrowsAsync<MissingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task CashFlowStatementWithoutAPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new CashFlowStatement(h.Db, h.Entity, null, YearWithoutAPeriod);

        await Assert.ThrowsAsync<MissingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task TrialBalanceWithoutAPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var statement = new TrialBalance(h.Db, h.Entity, YearWithoutAPeriod.Year);

        await Assert.ThrowsAsync<MissingPeriod>(() => statement.GetSectionsAsync());
    }

    [Fact]
    public async Task StatementsWithAPeriodKeepIt()
    {
        await using var h = await Harness.CreateAsync();

        var incomeStatement = new IncomeStatement(h.Db, h.Entity);
        await incomeStatement.GetSectionsAsync();
        var cashFlow = new CashFlowStatement(h.Db, h.Entity);
        await cashFlow.GetSectionsAsync();

        Assert.Equal(h.Period.Id, incomeStatement.Period?.Id);
        Assert.Equal(h.Period.Id, cashFlow.Period?.Id);
    }
}
