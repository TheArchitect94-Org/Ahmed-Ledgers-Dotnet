using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class MultiPeriodBalanceSheetTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static Entry Journal(Account main, Account other, decimal amount, DateTime date)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = main.Id;
        journal.EntryDate = date;
        journal.Narration = "Journal";
        journal.AddLine(Harness.Line(other, amount));
        return journal;
    }

    [Fact]
    public async Task EachDateIsAColumnInOrderWithItsOwnTotals()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var rent = await h.AccountAsync(AccountType.OperatingExpense, "Rent");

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

        await h.Db.PostAsync(Journal(bank, rent, 30m, new DateTime(Year, 3, 10)));

        var dates = new[] { new DateTime(Year, 1, 31), new DateTime(Year, 3, 1).AddDays(-1), new DateTime(Year, 3, 31) };
        var result = await MultiPeriodBalanceSheet.GetAsync(h.Db, h.Entity, dates);

        Assert.Equal(new[] { $"{Year}-01-31", $"{Year}-02-28", $"{Year}-03-31" }, result.Labels);
        Assert.Equal(3, result.Columns.Count);
        Assert.Equal(new[] { 100m, 150m, 120m }, result.Columns.Select(c => c.Totals[Statements.Assets]));
        Assert.Equal(new[] { 100m, 150m, 120m }, result.Columns.Select(c => c.Results[Statements.NetAssets]));
        Assert.Equal(new[] { 100m, 150m, 120m }, result.Columns.Select(c => c.Results[Statements.TotalEquity]));
        Assert.Equal(new[]
        {
            Statements.Assets,
            Statements.Liabilities,
            Statements.Equity,
            Statements.Reconciliation,
            Statements.NetAssets,
            Statements.TotalEquity,
        }, result.Keys);
    }

    [Fact]
    public async Task EachColumnMatchesTheBalanceSheetOnItsOwn()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = new DateTime(Year, 1, 10);
        sale.Narration = "Cash sales";
        sale.AddLine(Harness.Line(sales, 100m));
        await h.Db.PostAsync(sale);

        var endDate = new DateTime(Year, 1, 31);
        var single = await new BalanceSheet(h.Db, h.Entity, endDate).GetSectionsAsync();
        var result = await MultiPeriodBalanceSheet.GetAsync(h.Db, h.Entity, [endDate]);

        Assert.Equal(single.Totals, result.Columns[0].Totals);
        Assert.Equal(single.Results, result.Columns[0].Results);
    }

    [Fact]
    public async Task NoEndDatesIsAnArgumentError()
    {
        await using var h = await Harness.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => MultiPeriodBalanceSheet.GetAsync(h.Db, h.Entity, []));
    }
}
