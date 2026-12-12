using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class RemainingFixesTests
{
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

    private static async Task<Period> PeriodAsync(Harness h, int year, int periodCount)
    {
        var period = new Period { CalendarYear = year, PeriodCount = periodCount, EntityId = h.Entity.Id };
        h.Db.Periods.Add(period);
        await h.Db.SaveChangesAsync();
        return period;
    }

    private static async Task<Balance> BalanceAsync(Harness h, Account account, Period period, DateTime date)
    {
        var balance = new Balance
        {
            AccountId = account.Id,
            BalanceType = Side.Debit,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            PeriodId = period.Id,
            CurrencyId = account.CurrencyId,
            EntryDate = date,
            BalanceValue = 100m,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    private static async Task<Entry> InvoiceAsync(Harness h, Account client, DateTime date, decimal amount)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = date;
        invoice.Narration = "invoice";
        invoice.CurrencyId = client.CurrencyId;
        invoice.AddLine(Harness.Line(await AccountAsync(h, AccountType.OperatingRevenue), amount));
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    private static async Task<Entry> ReceiptAsync(Harness h, Account client, DateTime date, decimal amount)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = client.Id;
        receipt.EntryDate = date;
        receipt.Narration = "receipt";
        receipt.CurrencyId = client.CurrencyId;
        receipt.AddLine(Harness.Line(await AccountAsync(h, AccountType.Bank), amount));
        await h.Db.PostAsync(receipt);
        return receipt;
    }

    private static async Task ClearAsync(Harness h, Entry receipt, long targetId, string clearedType, decimal amount)
    {
        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = targetId,
            TargetType = clearedType,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ClearancesOfAnInvoiceLoadedByItsKind()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);
        var invoice = await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);
        await ClearAsync(h, receipt, invoice.Id, SettlementTarget.Entry, 40m);

        // The loaded entry reports the same clearances as the saved one
        var loaded = await h.Db.Entries.SingleAsync(t => t.Id == invoice.Id);
        Assert.Equal(EntryKind.Invoice, loaded.EntryKind);
        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, loaded.Id));
        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, invoice.Id));
    }

    [Fact]
    public async Task ClearancesAreKeptApartByType()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);
        var invoice = await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);
        var balance = await BalanceAsync(h, client, h.Period, new DateTime(DateTime.Now.Year, 1, 1));

        await ClearAsync(h, receipt, balance.Id, SettlementTarget.Balance, 40m);

        Assert.Equal(40m, await h.Db.GetClearedAmountAsync(SettlementTarget.Balance, balance.Id));
        Assert.Equal(0m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, invoice.Id));
    }

    [Fact]
    public async Task ReportsDeclareTheirProperties()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);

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

        Assert.Equal(2, await h.Db.Balances.CountAsync(b => b.PeriodId == period.Id));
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
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.EntryDate, new DateTime(2024, 9, 1)));
        await h.Db.Entry(balance).ReloadAsync();

        balance.Reference = "Edited";
        await h.Db.SaveChangesAsync();

        h.Db.Remove(balance);
        await h.Db.SaveChangesAsync();
        Assert.True(await h.Db.RestoreAsync(balance));

        var fresh = await h.Db.Balances.AsNoTracking().SingleAsync(b => b.Id == balance.Id);
        Assert.Equal("Edited", fresh.Reference);

        // Moving the date again is checked
        balance.EntryDate = new DateTime(2024, 10, 1);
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

        await Assert.ThrowsAsync<ClosedPeriod>(() => BalanceAsync(h, client, period, new DateTime(2024, 1, 1)));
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
        await Assert.ThrowsAsync<ClosedPeriod>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task BulkSettleStopsWhenExhausted()
    {
        await using var h = await Harness.CreateAsync();
        var client = await AccountAsync(h, AccountType.Receivable);

        await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-5), 100m);
        await InvoiceAsync(h, client, DateTime.Now.AddMinutes(-4), 50m);

        var receipt = await ReceiptAsync(h, client, DateTime.Now, 100m);

        await h.Db.BulkSettleAsync(receipt);

        Assert.Equal(new[] { 100m }, await h.Db.Settlements.Where(a => a.EntryId == receipt.Id).Select(a => a.Amount).ToListAsync());
    }

    [Fact]
    public async Task EntryNumberIgnoresLaterPeriods()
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
        Assert.EndsWith("/0001", invoice.Number);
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
