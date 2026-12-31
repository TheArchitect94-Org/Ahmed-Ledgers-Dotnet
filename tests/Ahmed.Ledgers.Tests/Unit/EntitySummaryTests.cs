using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntitySummaryTests
{
    private static async Task JournalAsync(Harness h, Account main, Account line, decimal amount, DateTime date)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = main.Id;
        journal.EntryDate = date;
        journal.Narration = "Journal";
        journal.Credited = false;
        journal.AddLine(Harness.Line(line, amount));
        await h.Db.PostAsync(journal);
    }

    [Fact]
    public async Task SummarisesTheCashReceivablesPayablesAndResultsOfThePeriod()
    {
        await using var h = await Harness.CreateAsync();
        var year = h.Period.CalendarYear;

        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable");
        var payable = await h.AccountAsync(AccountType.Payable, "Payable");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expense = await h.AccountAsync(AccountType.OperatingExpense, "Purchases");
        var capital = await h.AccountAsync(AccountType.Equity, "Capital");

        await JournalAsync(h, bank, capital, 1000m, new DateTime(year, 1, 2));
        await JournalAsync(h, receivable, revenue, 500m, new DateTime(year, 1, 10));
        await JournalAsync(h, expense, payable, 200m, new DateTime(year, 2, 5));
        await JournalAsync(h, expense, bank, 50m, new DateTime(year, 2, 20));
        await JournalAsync(h, bank, revenue, 300m, new DateTime(year, 3, 3));

        var summary = await EntitySummary.GetAsync(h.Db, h.Entity, new DateTime(year, 2, 1), new DateTime(year, 12, 31));

        Assert.Same(h.Entity, summary.Entity);
        Assert.Equal("GBP", summary.CurrencyCode);
        Assert.Equal(1250m, summary.Cash);
        Assert.Equal(500m, summary.Receivables);
        Assert.Equal(-200m, summary.Payables);
        Assert.Equal(300m, summary.Revenue);
        Assert.Equal(250m, summary.Expense);
        Assert.Equal(50m, summary.NetProfit);
        Assert.Equal(summary.Revenue - summary.Expense, summary.NetProfit);
        Assert.Equal(1550m, summary.Equity);
        Assert.Equal(500m, summary.OpenItemsOutstanding);
    }
}
