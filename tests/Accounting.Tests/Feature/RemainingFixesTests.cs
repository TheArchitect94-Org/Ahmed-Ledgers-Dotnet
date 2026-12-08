using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>Port of upstream tests/Feature/RemainingFixesTest.php.</summary>
public class RemainingFixesTests
{
    /// <summary>An account in the reporting currency of the harness entity, in an optional category.</summary>
    private static async Task<Account> AccountAsync(Harness h, AccountType type, long? categoryId = null)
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

    /// <summary>A reporting period of the harness entity for a year.</summary>
    private static async Task<ReportingPeriod> PeriodAsync(Harness h, int year, int periodCount)
    {
        var period = new ReportingPeriod { CalendarYear = year, PeriodCount = periodCount, EntityId = h.Entity.Id };
        h.Db.ReportingPeriods.Add(period);
        await h.Db.SaveChangesAsync();
        return period;
    }

    /// <summary>A debit opening balance of 100 at a rate of 1, dated as given.</summary>
    private static async Task<Balance> BalanceAsync(Harness h, Account account, ReportingPeriod period, DateTime date)
    {
        var balance = new Balance
        {
            AccountId = account.Id,
            BalanceType = EntryType.Debit,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            ReportingPeriodId = period.Id,
            CurrencyId = account.CurrencyId,
            TransactionDate = date,
            BalanceValue = 100m,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    /// <summary>Posts a client invoice of the amount, dated as given.</summary>
    private static async Task<ClientInvoice> InvoiceAsync(Harness h, Account client, DateTime date, decimal amount)
    {
        var invoice = new ClientInvoice
        {
            AccountId = client.Id,
            TransactionDate = date,
            Narration = "invoice",
            CurrencyId = client.CurrencyId,
        };
        invoice.AddLineItem(Harness.LineItem(await AccountAsync(h, AccountType.OperatingRevenue), amount));
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    /// <summary>Posts a client receipt of the amount, dated as given.</summary>
    private static async Task<ClientReceipt> ReceiptAsync(Harness h, Account client, DateTime date, decimal amount)
    {
        var receipt = new ClientReceipt
        {
            AccountId = client.Id,
            TransactionDate = date,
            Narration = "receipt",
            CurrencyId = client.CurrencyId,
        };
        receipt.AddLineItem(Harness.LineItem(await AccountAsync(h, AccountType.Bank), amount));
        await h.Db.PostAsync(receipt);
        return receipt;
    }

    /// <summary>Clears an amount of a transaction or balance with a receipt.</summary>
    private static async Task ClearAsync(Harness h, ClientReceipt receipt, long clearedId, string clearedType, decimal amount)
    {
        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = clearedId,
            ClearedType = clearedType,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ClearancesOfSubclass()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);
        var invoice = await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);
        await ClearAsync(h, receipt, invoice.Id, ClearableType.Transaction, 40m);

        // The subclass and the base type see the same clearances
        var loaded = await h.Db.Transactions.OfType<ClientInvoice>().SingleAsync(t => t.Id == invoice.Id);
        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, loaded.Id));
        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, invoice.Id));
    }

    [Fact]
    public async Task ClearancesAreKeptApartByType()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);
        var invoice = await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);
        var balance = await BalanceAsync(h, client, h.Period, new DateTime(DateTime.Now.Year, 1, 1));

        await ClearAsync(h, receipt, balance.Id, ClearableType.Balance, 40m);

        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(ClearableType.Balance, balance.Id));
        Assert.Equal(0m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, invoice.Id));
    }

    [Fact]
    public async Task ReportsDeclareTheirProperties()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);

        // Each report constructs on its own. The PHP deprecation notices of the upstream test have no C# form: the
        // constructors set every property they use, so the check is that each one constructs without throwing.
        _ = new AccountStatement(h.Db, client);
        _ = new AccountSchedule(h.Db, client);
        _ = new AgingSchedule(h.Db, h.Entity);
        _ = new BalanceSheet(h.Db, h.Entity);
        _ = new IncomeStatement(h.Db, h.Entity);
        _ = new TrialBalance(h.Db, h.Entity);
        _ = new CashFlowStatement(h.Db, h.Entity);
    }

    [Fact]
    public async Task BalanceDateAgainstItsOwnPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var period = await PeriodAsync(h, 2024, 2);
        var client = await AccountAsync(h, AccountType.Receivable);

        await Assert.ThrowsAsync<InvalidBalanceDate>(() => BalanceAsync(h, client, period, new DateTime(2024, 9, 1)));
    }

    [Fact]
    public async Task ValidBalanceDates()
    {
        await using var h = await Harness.CreateAsync();
        var period = await PeriodAsync(h, 2024, 2);

        await BalanceAsync(h, await AccountAsync(h, AccountType.Receivable), period, new DateTime(2024, 1, 1));

        var entity = await h.Db.Entities.SingleAsync(e => e.Id == h.Entity.Id);
        entity.MidYearBalances = true;
        await h.Db.SaveChangesAsync();

        await BalanceAsync(h, await AccountAsync(h, AccountType.Receivable), period, new DateTime(2024, 9, 1));

        Assert.Equal(2, await h.Db.Balances.CountAsync(b => b.ReportingPeriodId == period.Id));
    }

    [Fact]
    public async Task ExistingBalanceDateIsNotRechecked()
    {
        await using var h = await Harness.CreateAsync();
        var period = await PeriodAsync(h, 2024, 2);
        var balance = await BalanceAsync(h, await AccountAsync(h, AccountType.Receivable), period, new DateTime(2024, 1, 1));

        // The stored date is moved past the start of the period without the model being told
        await h.Db.Balances.IgnoreQueryFilters()
            .Where(b => b.Id == balance.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TransactionDate, new DateTime(2024, 9, 1)));
        await h.Db.Entry(balance).ReloadAsync();

        balance.Reference = "Edited";
        await h.Db.SaveChangesAsync();

        h.Db.Remove(balance);
        await h.Db.SaveChangesAsync();
        Assert.True(await h.Db.RestoreAsync(balance));

        var fresh = await h.Db.Balances.AsNoTracking().SingleAsync(b => b.Id == balance.Id);
        Assert.Equal("Edited", fresh.Reference);

        // Moving the date again is checked
        balance.TransactionDate = new DateTime(2024, 10, 1);
        await Assert.ThrowsAsync<InvalidBalanceDate>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task BalanceInClosedPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var period = await PeriodAsync(h, 2024, 2);
        period.Status = PeriodStatus.Closed;
        await h.Db.SaveChangesAsync();
        var client = await AccountAsync(h, AccountType.Receivable);

        await Assert.ThrowsAsync<ClosedReportingPeriod>(() => BalanceAsync(h, client, period, new DateTime(2024, 1, 1)));
    }

    [Fact]
    public async Task BalanceAlreadyInClosedPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var period = await PeriodAsync(h, 2024, 2);
        var balance = await BalanceAsync(h, await AccountAsync(h, AccountType.Receivable), period, new DateTime(2024, 1, 1));

        period.Status = PeriodStatus.Closed;
        await h.Db.SaveChangesAsync();

        // The reference of a balance in a closed period can still be edited, but not its amount
        balance.Reference = "Edited";
        await h.Db.SaveChangesAsync();
        Assert.Equal("Edited", (await h.Db.Balances.AsNoTracking().SingleAsync(b => b.Id == balance.Id)).Reference);

        balance.BalanceValue = 200m;
        await Assert.ThrowsAsync<ClosedReportingPeriod>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task BulkAssignStopsWhenExhausted()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);

        await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-4), 50m);

        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);

        await h.Db.BulkAssignAsync(receipt);

        Assert.Equal(new[] { 100m }, await h.Db.Assignments.Where(a => a.TransactionId == receipt.Id).Select(a => a.Amount).ToListAsync());
    }

    [Fact]
    public async Task TransactionNumberIgnoresLaterPeriods()
    {
        await using var h = await Harness.CreateAsync();
        await PeriodAsync(h, 2024, 2);
        await PeriodAsync(h, 2025, 3);

        var client = await AccountAsync(h, AccountType.Receivable);
        foreach (var date in new[] { new DateTime(2025, 2, 1), new DateTime(2025, 3, 1), new DateTime(2025, 4, 1) })
        {
            await InvoiceAsync(h, client, date, 10m);
        }

        var invoice = await InvoiceAsync(h, client, new DateTime(2024, 5, 1), 10m);
        Assert.EndsWith("/0001", invoice.TransactionNo);
    }

    [Fact]
    public async Task CategoriesWithTheSameName()
    {
        await using var h = await Harness.CreateAsync();
        var period = h.Period;
        var categories = new List<Category>();
        var accounts = new List<Account>();

        for (var i = 0; i < 2; i++)
        {
            var category = new Category { Name = "Clients", CategoryType = AccountType.Receivable, EntityId = h.Entity.Id };
            h.Db.Categories.Add(category);
            await h.Db.SaveChangesAsync();
            categories.Add(category);

            var account = await AccountAsync(h, AccountType.Receivable, category.Id);
            accounts.Add(account);
            await BalanceAsync(h, account, period, new DateTime(DateTime.Now.Year, 1, 1));
        }

        await BalanceAsync(h, await AccountAsync(h, AccountType.Receivable, categories[1].Id), period, new DateTime(DateTime.Now.Year, 1, 1));

        var sections = await h.Db.SectionBalancesAsync(h.Entity, [AccountType.Receivable]);

        Assert.Equal(2, sections.Categories.Count);
        Assert.Equal(100m, sections.Categories.Single(c => c.Id == categories[0].Id).Total);
        Assert.Equal(200m, sections.Categories.Single(c => c.Id == categories[1].Id).Total);
        Assert.Contains($"Clients ({categories[1].Id})", sections.Categories.Select(c => c.Name));
    }
}
