using Ahmed.Ledgers;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class MultiPeriodIncomeStatementTests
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
    public async Task EachPeriodIsAColumnMatchingItsOwnStatement()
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

        await h.Db.PostAsync(Journal(bank, rent, 30m, new DateTime(Year, 2, 15)));
        await h.Db.PostAsync(Journal(bank, rent, 10m, new DateTime(Year, 3, 12)));

        var periods = new (DateTime Start, DateTime End)[]
        {
            (new DateTime(Year, 1, 1), new DateTime(Year, 1, 31)),
            (new DateTime(Year, 2, 1), new DateTime(Year, 2, 28)),
            (new DateTime(Year, 3, 1), new DateTime(Year, 3, 31)),
        };
        var result = await MultiPeriodIncomeStatement.GetAsync(h.Db, h.Entity, periods);

        Assert.Equal(new[] { $"{Year}-01", $"{Year}-02", $"{Year}-03" }, result.Labels);
        Assert.Equal(new[] { 100m, 20m, -10m }, result.Columns.Select(c => c.Results[Statements.NetProfit]));
        Assert.Equal(new[] { 100m, 50m, 0m }, result.Columns.Select(c => c.Totals[Statements.OperatingRevenues] * -1));
        Assert.Equal(new[]
        {
            Statements.OperatingRevenues,
            Statements.NonOperatingRevenues,
            Statements.OperatingExpenses,
            Statements.NonOperatingExpenses,
            Statements.GrossProfit,
            Statements.TotalRevenue,
            Statements.NetProfit,
        }, result.Keys);

        for (var i = 0; i < periods.Length; i++)
        {
            var alone = await new IncomeStatement(h.Db, h.Entity, periods[i].Start, periods[i].End).GetSectionsAsync();
            Assert.Equal(alone.Results[Statements.NetProfit], result.Columns[i].Results[Statements.NetProfit]);
            Assert.Equal(alone.Results, result.Columns[i].Results);
        }
    }

    [Fact]
    public async Task NoPeriodsIsAnArgumentError()
    {
        await using var h = await Harness.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => MultiPeriodIncomeStatement.GetAsync(h.Db, h.Entity, []));
    }
}
