using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class ReportAccuracyTests
{
    private static async Task<Harness> CreateAsync()
    {
        var h = await Harness.CreateAsync();
        h.Db.Periods.Add(new Period { CalendarYear = 2024, PeriodCount = 1, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();
        return h;
    }

    private static async Task<Account> AccountOfAsync(Harness h, AccountType type, long? categoryId = null)
    {
        var account = new Account
        {
            Name = $"{type} account",
            AccountType = type,
            CategoryId = categoryId,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        h.Db.Accounts.Add(account);
        await h.Db.SaveChangesAsync();
        return account;
    }

    private static async Task PostJournalAsync(Harness h, Account account, DateTime date, decimal amount, AccountType lineType, bool credited = false)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = date;
        journal.Narration = "journal";
        journal.Credited = credited;
        journal.AddLine(Harness.Line(await AccountOfAsync(h, lineType), amount));
        await h.Db.PostAsync(journal);
    }

    private static async Task<Entry> PostInvoiceAsync(Harness h, Account client)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = new DateTime(2024, 3, 10);
        invoice.Narration = "invoice";
        invoice.AddLine(Harness.Line(await AccountOfAsync(h, AccountType.OperatingRevenue), 100m));
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    private static async Task ClearInvoiceAsync(Harness h, Account client, Entry invoice)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = client.Id;
        receipt.EntryDate = new DateTime(2024, 8, 1);
        receipt.Narration = "receipt";
        receipt.AddLine(Harness.Line(await AccountOfAsync(h, AccountType.Bank), 100m));
        await h.Db.PostAsync(receipt);

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = new DateTime(2024, 8, 1),
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 100m,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task PostLossAsync(Harness h)
    {
        var bank = await AccountOfAsync(h, AccountType.Bank);
        await PostJournalAsync(h, bank, new DateTime(2024, 3, 5), 100m, AccountType.OperatingRevenue);
        await PostJournalAsync(h, bank, new DateTime(2024, 3, 6), 20m, AccountType.NonOperatingRevenue);
        await PostJournalAsync(h, bank, new DateTime(2024, 3, 7), 300m, AccountType.OperatingExpense, credited: true);
    }

    [Fact]
    public async Task EndDateWithoutStartDate()
    {
        await using var h = await CreateAsync();
        var client = await AccountOfAsync(h, AccountType.Receivable);
        await PostInvoiceAsync(h, client);

        var schedule = new AccountSchedule(h.Db, client, null, new DateTime(2024, 10, 31));
        await schedule.GetEntriesAsync();

        var statement = new AccountStatement(h.Db, client, null, null, new DateTime(2024, 10, 31));
        await statement.GetEntriesAsync();

        var incomeStatement = new IncomeStatement(h.Db, h.Entity, endDate: new DateTime(2024, 12, 31));
        await incomeStatement.GetSectionsAsync();

        var aging = new AgingSchedule(h.Db, h.Entity, AccountType.Receivable, new DateTime(2024, 10, 31));
        await aging.GetSectionsAsync();

        Assert.Single(schedule.Entries);
        Assert.Single(statement.Entries);
        Assert.Equal(100m, incomeStatement.Results[Statements.NetProfit]);
        Assert.Equal(100m, aging.Balances.Values.Sum());
    }

    [Fact]
    public async Task SchedulesAsAtEndDate()
    {
        await using var h = await CreateAsync();
        var client = await AccountOfAsync(h, AccountType.Receivable);
        var invoice = await PostInvoiceAsync(h, client);
        await ClearInvoiceAsync(h, client, invoice);

        var before = new AccountSchedule(h.Db, client, null, new DateTime(2024, 7, 31));
        await before.GetEntriesAsync();
        Assert.Equal(100m, before.UnclearedAmount);
        Assert.Equal(0m, before.AmountCleared);

        var onTheDay = new AccountSchedule(h.Db, client, null, new DateTime(2024, 8, 1));
        await onTheDay.GetEntriesAsync();
        Assert.Equal(0m, onTheDay.UnclearedAmount);

        var aging = new AgingSchedule(h.Db, h.Entity, AccountType.Receivable, new DateTime(2024, 7, 31));
        await aging.GetSectionsAsync();
        Assert.Equal(100m, aging.Balances.Values.Sum());
    }

    [Fact]
    public async Task MonthlyResultsOfLoss()
    {
        await using var h = await CreateAsync();
        await PostLossAsync(h);

        var results = await IncomeStatement.GetResultsAsync(h.Db, h.Entity, 3, 2024);

        Assert.Equal(100m, results[Statements.OperatingRevenues]);
        Assert.Equal(20m, results[Statements.NonOperatingRevenues]);
        Assert.Equal(300m, results[Statements.OperatingExpenses]);
        Assert.Equal(-200m, results[Statements.GrossProfit]);
        Assert.Equal(-180m, results[Statements.NetProfit]);
    }

    [Fact]
    public async Task MonthlyResultsAgreeWithIncomeStatement()
    {
        await using var h = await CreateAsync();
        await PostLossAsync(h);

        var results = await IncomeStatement.GetResultsAsync(h.Db, h.Entity, 3, 2024);
        var incomeStatement = new IncomeStatement(h.Db, h.Entity, new DateTime(2024, 3, 1), new DateTime(2024, 3, 31));
        await incomeStatement.GetSectionsAsync();

        Assert.Equal(results[Statements.GrossProfit], incomeStatement.Results[Statements.GrossProfit]);
        Assert.Equal(results[Statements.NetProfit], incomeStatement.Results[Statements.NetProfit]);
    }

    [Fact]
    public async Task NegativeEquity()
    {
        await using var h = await CreateAsync();
        await PostJournalAsync(h, await AccountOfAsync(h, AccountType.Equity), new DateTime(2024, 2, 1), 100m, AccountType.Bank, credited: true);
        await PostJournalAsync(h, await AccountOfAsync(h, AccountType.Bank), new DateTime(2024, 3, 7), 500m, AccountType.OperatingExpense, credited: true);

        var balanceSheet = new BalanceSheet(h.Db, h.Entity, new DateTime(2024, 12, 31));
        await balanceSheet.GetSectionsAsync();

        Assert.Equal(-400m, balanceSheet.Results[Statements.TotalEquity]);
    }

    [Fact]
    public async Task PositiveEquity()
    {
        await using var h = await CreateAsync();
        await PostJournalAsync(h, await AccountOfAsync(h, AccountType.Equity), new DateTime(2024, 2, 1), 900m, AccountType.Bank, credited: true);
        await PostJournalAsync(h, await AccountOfAsync(h, AccountType.Bank), new DateTime(2024, 3, 7), 500m, AccountType.OperatingExpense, credited: true);

        var balanceSheet = new BalanceSheet(h.Db, h.Entity, new DateTime(2024, 12, 31));
        await balanceSheet.GetSectionsAsync();

        Assert.Equal(400m, balanceSheet.Results[Statements.TotalEquity]);
    }

    [Fact]
    public async Task CategoryOpeningBalances()
    {
        await using var h = await CreateAsync();
        var category = new Category { Name = "Trade receivables", CategoryType = AccountType.Receivable, EntityId = h.Entity.Id };
        h.Db.Categories.Add(category);
        await h.Db.SaveChangesAsync();

        var account = await AccountOfAsync(h, AccountType.Receivable, category.Id);
        var rate = await h.ExchangeRateAsync(1m, h.Currency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = Side.Debit,
            BalanceValue = 500m,
        });
        await h.Db.SaveChangesAsync();

        var balances = await h.Db.CategoryBalancesAsync(category);

        Assert.Equal(500m, balances.Total);
    }
}
