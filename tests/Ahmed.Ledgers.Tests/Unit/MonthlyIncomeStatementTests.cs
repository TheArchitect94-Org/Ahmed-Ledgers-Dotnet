using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class MonthlyIncomeStatementTests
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
    public async Task EachMonthHasItsOwnProfitAndTheMonthsSumToThePeriod()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var rent = await h.AccountAsync(AccountType.OperatingExpense, "Rent");

        var entries = new[]
        {
            Journal(sales, bank, 1000m, new DateTime(Year, 1, 15)),
            Journal(bank, rent, 300m, new DateTime(Year, 1, 20)),
            Journal(sales, bank, 500m, new DateTime(Year, 2, 10)),
            Journal(bank, rent, 200m, new DateTime(Year, 2, 12)),
        };
        foreach (var entry in entries)
        {
            await h.Db.PostAsync(entry);
        }

        var monthly = await MonthlyIncomeStatement.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), 2);
        var period = await new IncomeStatement(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 3, 1).AddDays(-1))
            .GetSectionsAsync();

        Assert.Equal(new[] { "Jan " + Year, "Feb " + Year }, monthly.MonthLabels);
        Assert.Equal(700m, monthly.Columns[0][Statements.NetProfit]);
        Assert.Equal(300m, monthly.Columns[1][Statements.NetProfit]);
        Assert.Equal(1000m, period.Results[Statements.NetProfit]);
        Assert.Equal(period.Results[Statements.NetProfit], monthly.Columns.Sum(c => c[Statements.NetProfit]));
    }
}
