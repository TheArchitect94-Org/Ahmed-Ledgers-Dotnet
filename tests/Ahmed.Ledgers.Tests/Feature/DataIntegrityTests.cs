using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class DataIntegrityTests
{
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
            PeriodId = h.Period.Id,
            BalanceType = Side.Debit,
            EntryDate = new DateTime(DateTime.Now.Year, 1, 1),
            BalanceValue = 10m,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    private static Task<Balance> FreshAsync(LedgerDbContext db, long id) =>
        db.Balances.AsNoTracking().Include(b => b.ExchangeRate).SingleAsync(b => b.Id == id);

    private static async Task<(Entry Invoice, Entry Receipt)> InvoiceAndReceiptAsync(Harness h, decimal invoiced, decimal received)
    {
        var client = await h.AccountAsync(AccountType.Receivable);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.Narration = "invoice";
        invoice.CurrencyId = client.CurrencyId;
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), invoiced));
        await h.Db.PostAsync(invoice);

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = client.Id;
        receipt.Narration = "receipt";
        receipt.CurrencyId = client.CurrencyId;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank), received));
        await h.Db.PostAsync(receipt);

        return (invoice, receipt);
    }

    private static async Task<Entry> ForeignJournalAsync(LedgerDbContext db, long entityId, Currency currency, Account account)
    {
        var rate = new ExchangeRate { CurrencyId = currency.Id, ValidFrom = DateTime.Now.AddDays(-1), Rate = 2m, EntityId = entityId };
        db.ExchangeRates.Add(rate);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.Narration = "journal";
        journal.CurrencyId = currency.Id;
        journal.ExchangeRateId = rate.Id;
        journal.EntityId = entityId;
        db.Entries.Add(journal);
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

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 100.9m,
        });

        await Assert.ThrowsAsync<OverClearance>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task FractionalClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (invoice, receipt) = await InvoiceAndReceiptAsync(h, 100.5m, 200m);

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 100.5m,
        });
        await h.Db.SaveChangesAsync();

        Assert.Equal(100.5m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, invoice.Id));
    }

    [Fact]
    public async Task EntryCurrenciesOfOtherEntity()
    {
        await using var h = await Harness.CreateAsync();

        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var reporting = new Currency { Name = "Other reporting", CurrencyCode = "ORP", EntityId = other.Id };
        anonymous.Currencies.Add(reporting);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = reporting.Id;
        await anonymous.SaveChangesAsync();

        anonymous.Periods.Add(new Period { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = other.Id });
        await anonymous.SaveChangesAsync();

        var foreign = new Currency { Name = "Other foreign", CurrencyCode = "OFC", EntityId = other.Id };
        anonymous.Currencies.Add(foreign);
        await anonymous.SaveChangesAsync();
        var bank = new Account { Name = "Other bank", AccountType = AccountType.Bank, CurrencyId = foreign.Id, EntityId = other.Id };
        anonymous.Accounts.Add(bank);
        await anonymous.SaveChangesAsync();
        await ForeignJournalAsync(anonymous, other.Id, foreign, bank);

        Assert.Empty(await h.Db.EntryCurrenciesAsync(h.Period));

        var equity = await h.AccountAsync(AccountType.Equity);
        Assert.Empty(await h.Db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), equity.Id));
    }

    [Fact]
    public async Task EntryCurrenciesWithDeletedEntry()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync();
        var journal = await ForeignJournalAsync(h.Db, h.Entity.Id, currency, await h.AccountAsync(AccountType.Bank, currency: currency));

        Assert.Single(await h.Db.EntryCurrenciesAsync(h.Period));

        h.Db.Remove(journal);
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.Db.EntryCurrenciesAsync(h.Period));
    }
}
