using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/ReportAccuracyTest.php. The upstream setUp adds a 2024 reporting period, which each test
/// here adds through <see cref="CreateAsync"/>. The dates are the upstream dates.
/// </summary>
public class ReportAccuracyTests
{
    /// <summary>A harness with the 2024 reporting period the upstream setUp adds.</summary>
    private static async Task<Harness> CreateAsync()
    {
        var h = await Harness.CreateAsync();
        h.Db.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = 2024, PeriodCount = 1, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();
        return h;
    }

    /// <summary>A new account of the type, in the reporting currency, optionally in a category.</summary>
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

    /// <summary>A journal on the account of the given date and amount, with the other side on a new account of the line type.</summary>
    private static async Task PostJournalAsync(Harness h, Account account, DateTime date, decimal amount, AccountType lineType, bool credited = false)
    {
        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = date,
            Narration = "journal",
            Credited = credited,
        };
        journal.AddLineItem(Harness.LineItem(await AccountOfAsync(h, lineType), amount));
        await h.Db.PostAsync(journal);
    }

    /// <summary>An invoice of 100 to the client, dated 10 March 2024, with its revenue on a new account.</summary>
    private static async Task<ClientInvoice> PostInvoiceAsync(Harness h, Account client)
    {
        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = new DateTime(2024, 3, 10), Narration = "invoice" };
        invoice.AddLineItem(Harness.LineItem(await AccountOfAsync(h, AccountType.OperatingRevenue), 100m));
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    /// <summary>Clears the invoice in full by a receipt of 100 dated 1 August 2024.</summary>
    private static async Task ClearInvoiceAsync(Harness h, Account client, ClientInvoice invoice)
    {
        var receipt = new ClientReceipt { AccountId = client.Id, TransactionDate = new DateTime(2024, 8, 1), Narration = "receipt" };
        receipt.AddLineItem(Harness.LineItem(await AccountOfAsync(h, AccountType.Bank), 100m));
        await h.Db.PostAsync(receipt);

        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = new DateTime(2024, 8, 1),
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
            Amount = 100m,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A loss in March 2024: revenue of 100 and 20, and an expense of 300 credited to the bank.</summary>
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
        await schedule.GetTransactionsAsync();

        var statement = new AccountStatement(h.Db, client, null, null, new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();

        var incomeStatement = new IncomeStatement(h.Db, h.Entity, endDate: new DateTime(2024, 12, 31));
        await incomeStatement.GetSectionsAsync();

        var aging = new AgingSchedule(h.Db, h.Entity, AccountType.Receivable, new DateTime(2024, 10, 31));
        await aging.GetSectionsAsync();

        Assert.Single(schedule.Transactions);
        Assert.Single(statement.Transactions);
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
        await before.GetTransactionsAsync();
        Assert.Equal(100m, before.UnclearedAmount);
        Assert.Equal(0m, before.AmountCleared);

        var onTheDay = new AccountSchedule(h.Db, client, null, new DateTime(2024, 8, 1));
        await onTheDay.GetTransactionsAsync();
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
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = EntryType.Debit,
            BalanceValue = 500m,
        });
        await h.Db.SaveChangesAsync();

        var balances = await h.Db.CategoryBalancesAsync(category);

        Assert.Equal(500m, balances.Total);
    }
}
