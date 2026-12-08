using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>Port of upstream tests/Feature/DataIntegrityTest.php.</summary>
public class DataIntegrityTests
{
    /// <summary>A receivable in a foreign currency with a balance of 10 at a rate of 110, as the upstream helper.</summary>
    private static async Task<Balance> ForeignBalanceAsync(Harness h)
    {
        var currency = await h.CurrencyAsync();
        var account = await h.AccountAsync(AccountType.Receivable, currency: currency);
        var rate = await h.ExchangeRateAsync(110m, currency);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = h.Period.Id,
            BalanceType = EntryType.Debit,
            TransactionDate = new DateTime(DateTime.Now.Year, 1, 1),
            BalanceValue = 10m,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    /// <summary>Reloads a balance with its exchange rate, as the upstream <c>fresh()</c>.</summary>
    private static Task<Balance> FreshAsync(AccountingDbContext db, long id) =>
        db.Balances.AsNoTracking().Include(b => b.ExchangeRate).SingleAsync(b => b.Id == id);

    /// <summary>Posts a client invoice and a client receipt for the given amounts, and returns them.</summary>
    private static async Task<(ClientInvoice Invoice, ClientReceipt Receipt)> InvoiceAndReceiptAsync(Harness h, decimal invoiced, decimal received)
    {
        var client = await h.AccountAsync(AccountType.Receivable);

        var invoice = new ClientInvoice
        {
            AccountId = client.Id,
            Narration = "invoice",
            CurrencyId = client.CurrencyId,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), invoiced));
        await h.Db.PostAsync(invoice);

        var receipt = new ClientReceipt
        {
            AccountId = client.Id,
            Narration = "receipt",
            CurrencyId = client.CurrencyId,
        };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank), received));
        await h.Db.PostAsync(receipt);

        return (invoice, receipt);
    }

    /// <summary>Saves a journal entry in a foreign currency, with no line items, as the upstream foreignJournal does.</summary>
    private static async Task<JournalEntry> ForeignJournalAsync(AccountingDbContext db, long entityId, Currency currency, Account account)
    {
        var rate = new ExchangeRate { CurrencyId = currency.Id, ValidFrom = DateTime.Now.AddDays(-1), Rate = 2m, EntityId = entityId };
        db.ExchangeRates.Add(rate);
        var journal = new JournalEntry
        {
            AccountId = account.Id,
            Narration = "journal",
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
            EntityId = entityId,
        };
        db.Transactions.Add(journal);
        await db.SaveChangesAsync();
        return journal;
    }

    [Fact]
    public async Task BalanceIsTranslatedOnce()
    {
        await using var h = await Harness.CreateAsync();
        var balance = await ForeignBalanceAsync(h);

        Assert.Equal(1100m, balance.BalanceValue);

        balance.Reference = "Edited";
        await h.Db.SaveChangesAsync();

        var fresh = await FreshAsync(h.Db, balance.Id);
        Assert.Equal(1100m, fresh.BalanceValue);
        Assert.Equal(10m, fresh.Amount);
    }

    [Fact]
    public async Task RestoredBalanceIsNotTranslated()
    {
        await using var h = await Harness.CreateAsync();
        var balance = await ForeignBalanceAsync(h);

        h.Db.Remove(balance);
        await h.Db.SaveChangesAsync();
        Assert.True(await h.Db.RestoreAsync(balance));

        Assert.Equal(1100m, (await FreshAsync(h.Db, balance.Id)).BalanceValue);
    }

    [Fact]
    public async Task ChangedBalanceIsTranslated()
    {
        await using var h = await Harness.CreateAsync();
        var balance = await ForeignBalanceAsync(h);

        balance.BalanceValue = 20m;
        await h.Db.SaveChangesAsync();

        Assert.Equal(2200m, (await FreshAsync(h.Db, balance.Id)).BalanceValue);
    }

    [Fact]
    public async Task FractionalOverClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (invoice, receipt) = await InvoiceAndReceiptAsync(h, 100m, 200m);

        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
            Amount = 100.9m,
        });

        await Assert.ThrowsAsync<OverClearance>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task FractionalClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (invoice, receipt) = await InvoiceAndReceiptAsync(h, 100.5m, 200m);

        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
            Amount = 100.5m,
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal(100.5m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, invoice.Id));
    }

    [Fact]
    public async Task TransactionCurrenciesOfOtherEntity()
    {
        await using var h = await Harness.CreateAsync();

        // Another entity, with its own reporting currency, period and a foreign currency journal. It is set up with nobody
        // logged in, as the upstream test logs in as the other user.
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var reporting = new Currency { Name = "Other reporting", CurrencyCode = "ORP", EntityId = other.Id };
        anonymous.Currencies.Add(reporting);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = reporting.Id;
        await anonymous.SaveChangesAsync();

        anonymous.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = other.Id });
        await anonymous.SaveChangesAsync();

        var foreign = new Currency { Name = "Other foreign", CurrencyCode = "OFC", EntityId = other.Id };
        anonymous.Currencies.Add(foreign);
        await anonymous.SaveChangesAsync();
        var bank = new Account { Name = "Other bank", AccountType = AccountType.Bank, CurrencyId = foreign.Id, EntityId = other.Id };
        anonymous.Accounts.Add(bank);
        await anonymous.SaveChangesAsync();
        await ForeignJournalAsync(anonymous, other.Id, foreign, bank);

        Assert.Empty(await h.Db.TransactionCurrenciesAsync(h.Period));

        var equity = await h.AccountAsync(AccountType.Equity);
        Assert.Empty(await h.Db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), equity.Id));
    }

    [Fact]
    public async Task TransactionCurrenciesWithDeletedTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync();
        var journal = await ForeignJournalAsync(h.Db, h.Entity.Id, currency, await h.AccountAsync(AccountType.Bank, currency: currency));

        Assert.Single(await h.Db.TransactionCurrenciesAsync(h.Period));

        h.Db.Remove(journal);
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.Db.TransactionCurrenciesAsync(h.Period));
    }
}
