using Ahmed.Ledgers;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class ComparativeStatementsTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<(Account Bank, Account Sales)> SetUpAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var january = Harness.NewEntry(EntryKind.CashSale);
        january.AccountId = bank.Id;
        january.EntryDate = new DateTime(Year, 1, 10);
        january.Narration = "January cash sales";
        january.AddLine(Harness.Line(sales, 100m));
        await h.Db.PostAsync(january);

        var february = Harness.NewEntry(EntryKind.CashSale);
        february.AccountId = bank.Id;
        february.EntryDate = new DateTime(Year, 2, 10);
        february.Narration = "February cash sales";
        february.AddLine(Harness.Line(sales, 50m));
        await h.Db.PostAsync(february);

        return (bank, sales);
    }

    [Fact]
    public async Task BalanceSheetChangeIsCurrentMinusPrior()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);

        var result = await ComparativeStatements.BalanceSheetAsync(h.Db, h.Entity, new DateTime(Year, 2, 28), new DateTime(Year, 1, 31));

        Assert.Equal((150m, 100m), (result.Current.Totals[Statements.Assets], result.Prior.Totals[Statements.Assets]));
        Assert.Equal((150m, 100m), (result.Current.Results[Statements.NetAssets], result.Prior.Results[Statements.NetAssets]));
        Assert.Equal((50m, 50m, 50m), (result.Change[Statements.Assets], result.Change[Statements.NetAssets], result.Change[Statements.TotalEquity]));
        Assert.Equal(0m, result.Change[Statements.Equity]);
    }

    [Fact]
    public async Task IncomeStatementChangeIsCurrentMinusPrior()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);

        var result = await ComparativeStatements.IncomeStatementAsync(h.Db, h.Entity, new DateTime(Year, 2, 1), new DateTime(Year, 2, 28),
            new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal((50m, 100m), (result.Current.Results[Statements.NetProfit], result.Prior.Results[Statements.NetProfit]));
        Assert.Equal((-50m, -50m, -50m), (result.Change[Statements.NetProfit], result.Change[Statements.GrossProfit],
            result.Change[Statements.TotalRevenue]));
        Assert.Equal(50m, result.Change[Statements.OperatingRevenues]);
    }
}
