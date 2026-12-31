using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class PeriodTests
{
    private static async Task PeriodRateAsync(Harness h, LedgerDbContext db, Period period, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        db.PeriodRates.Add(new PeriodRate { PeriodId = period.Id, ExchangeRateId = exchangeRate.Id });
        await db.SaveChangesAsync();
    }

    private static async Task<Entry> ReceiptAsync(Harness h, LedgerDbContext db, Account receivable, Currency currency, decimal rate, decimal amount)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id;
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank " + Guid.NewGuid().ToString("N")[..6], currency, db), amount));
        await db.PostAsync(receipt);
        return receipt;
    }

    private static async Task<Entry> InvoiceAsync(Harness h, LedgerDbContext db, Account receivable, Currency currency, decimal rate, decimal amount)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id;
        invoice.CurrencyId = currency.Id;
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), amount));
        await db.PostAsync(invoice);
        return invoice;
    }

    private static async Task PaymentAsync(Harness h, LedgerDbContext db, Account payable, Currency currency, decimal rate, decimal amount)
    {
        var payment = Harness.NewEntry(EntryKind.Payment);
        payment.AccountId = payable.Id;
        payment.EntryDate = DateTime.Now;
        payment.Narration = "payment";
        payment.ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id;
        payment.CurrencyId = currency.Id;
        payment.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank " + Guid.NewGuid().ToString("N")[..6], currency, db), amount));
        await db.PostAsync(payment);
    }

    private static async Task BillAsync(Harness h, LedgerDbContext db, Account payable, Currency currency, decimal rate, decimal amount,
        Currency? lineCurrency = null)
    {
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = payable.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id;
        bill.CurrencyId = currency.Id;
        bill.AddLine(Harness.Line(await h.AccountAsync(AccountType.NonCurrentAsset, currency: lineCurrency, context: db), amount));
        await db.PostAsync(bill);
    }

    [Fact]
    public async Task PeriodRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var period = new Period { PeriodCount = 1, CalendarYear = DateTime.Now.Year, EntityId = h.Entity.Id };
        db.Periods.Add(period);
        await db.SaveChangesAsync();

        var last = await db.Periods.OrderBy(p => p.Id).LastAsync();
        Assert.Equal(period.CalendarYear, last.CalendarYear);
    }

    [Fact]
    public async Task PeriodEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = new Entity { Name = "Other entity" };
        h.Db.Entities.Add(other);
        await h.Db.SaveChangesAsync();

        await using var otherDb = h.ContextFor(other.Id);

        Assert.Equal(0, await otherDb.Periods.CountAsync());
        Assert.Equal(1, await h.Db.Periods.CountAsync());
    }

    [Fact]
    public async Task PeriodRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var period = new Period { PeriodCount = 1, CalendarYear = DateTime.Now.Year };

        Assert.Equal(Microsoft.EntityFrameworkCore.EntityState.Detached, db.Entry(period).State);
        Assert.Empty(await db.Tombstones.ToListAsync());
    }

    [Fact]
    public async Task PeriodDates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await db.RequireEntityAsync(h.Entity.Id);

        Assert.Equal(DateTime.Now.Year, PeriodMath.Year(DateTime.Now, entity.YearStart));
        Assert.Equal(2025, PeriodMath.Year(new DateTime(2025, 6, 25), entity.YearStart));
        Assert.Equal(new DateTime(2025, 1, 1), PeriodMath.PeriodStart(new DateTime(2025, 6, 25), entity.YearStart));

        entity.YearStart = 4;
        await db.SaveChangesAsync();

        Assert.Equal(2024, PeriodMath.Year(new DateTime(2025, 3, 25), entity.YearStart));
        Assert.Equal(new DateTime(2024, 4, 1), PeriodMath.PeriodStart(new DateTime(2025, 3, 25), entity.YearStart));
        Assert.Equal(new DateTime(2025, 3, 31), PeriodMath.PeriodEnd(new DateTime(2025, 3, 25), entity.YearStart));
    }

    [Fact]
    public async Task MissingReportPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await db.RequireEntityAsync(h.Entity.Id);

        var ex = await Assert.ThrowsAsync<MissingPeriod>(() => db.GetPeriodAsync(new DateTime(1970, 1, 1), entity));
        Assert.Contains("has no period defined for the year", ex.Message);
    }

    [Fact]
    public async Task EntryCurrencies()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = h.Period;

        var currency1 = await h.CurrencyAsync(context: db);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        var receipt = await ReceiptAsync(h, db, receivable, currency1, 110m, 100m);
        var invoice = await InvoiceAsync(h, db, receivable, currency1, 100m, 100m);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex", context: db);
        db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 100m,
            ForexAccountId = forex.Id,
        });
        await db.SaveChangesAsync();

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -1000m },
            await db.ClosingBalanceAsync(forex));

        var currency2 = await h.CurrencyAsync(context: db);
        var payable = await h.AccountAsync(AccountType.Payable, "Payable 2", currency2, db);
        await PaymentAsync(h, db, payable, currency2, 100m, 50m);
        await BillAsync(h, db, payable, currency2, 110m, 100m);

        var currencies = await db.EntryCurrenciesAsync(period);
        Assert.Equal(2, currencies.Count);
        Assert.Equal(currency1.Id, currencies[0].CurrencyId);
        Assert.Equal(currency2.Id, currencies[1].CurrencyId);

        var receivableCurrencies = await db.EntryCurrenciesAsync(period, receivable.Id);
        Assert.Single(receivableCurrencies);
        Assert.Equal(currency1.Id, receivableCurrencies[0].CurrencyId);

        var payableCurrencies = await db.EntryCurrenciesAsync(period, payable.Id);
        Assert.Single(payableCurrencies);
        Assert.Equal(currency2.Id, payableCurrencies[0].CurrencyId);
    }

    [Fact]
    public async Task InvalidAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Receivable, context: db);

        var ex = await Assert.ThrowsAsync<Ahmed.Ledgers.Exceptions.InvalidAccountType>(() =>
            db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id));

        Assert.Contains("Transaltion Forex Account must be of Type Equity", ex.Message);
    }

    [Fact]
    public async Task PeriodStatus()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);

        var ex = await Assert.ThrowsAsync<InvalidPeriodStatus>(() => db.PrepareBalancesTranslationAsync(h.Period, forex.Id));
        Assert.Contains("Period must have Adjusting status to translate foreign balances", ex.Message);
    }

    [Fact]
    public async Task PeriodStatusUsesTheConfiguredLabel()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        db.LedgerOptions.PeriodStatusNames[Ahmed.Ledgers.PeriodStatus.Adjusting] = "Translating";

        var ex = await Assert.ThrowsAsync<InvalidPeriodStatus>(() => db.PrepareBalancesTranslationAsync(h.Period, forex.Id));
        Assert.Equal("Period must have Translating status to translate foreign balances", ex.Message);
    }

    [Fact]
    public async Task MissingPeriodRate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        var adjusting = Harness.AdjustingCopy(h.Period);

        Assert.Empty(await db.PrepareBalancesTranslationAsync(adjusting, forex.Id));

        var currency1 = await h.CurrencyAsync(context: db);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        await ReceiptAsync(h, db, receivable, currency1, 110m, 100m);

        var ex = await Assert.ThrowsAsync<MissingPeriodRate>(() => db.PrepareBalancesTranslationAsync(adjusting, forex.Id));
        Assert.Contains($"Period Rate for {currency1.CurrencyCode} is missing", ex.Message);
    }

    [Fact]
    public async Task BalancesTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        var adjusting = Harness.AdjustingCopy(h.Period);

        var currency1 = await h.CurrencyAsync(context: db);
        await PeriodRateAsync(h, db, h.Period, currency1, 100m);

        // Receivables
        var account1 = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        var account2 = await h.AccountAsync(AccountType.Receivable, "Receivable 2", currency1, db);
        await ReceiptAsync(h, db, account1, currency1, 110m, 100m);
        await ReceiptAsync(h, db, account2, currency1, 90m, 100m);

        var entries = await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        await AssertTranslationAsync(db, entries[0], account1.Id, credited: true, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
        await AssertTranslationAsync(db, entries[1], account2.Id, credited: false, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);

        // Payables
        var account3 = await h.AccountAsync(AccountType.Payable, "Payable 3", currency1, db);
        var account4 = await h.AccountAsync(AccountType.Payable, "Payable 4", currency1, db);
        await BillAsync(h, db, account3, currency1, 110m, 100m, currency1);
        await BillAsync(h, db, account4, currency1, 90m, 100m, currency1);

        entries = await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        await AssertTranslationAsync(db, entries[0], account3.Id, credited: false, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
        await AssertTranslationAsync(db, entries[1], account4.Id, credited: true, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
    }

    private static async Task AssertTranslationAsync(LedgerDbContext db, Entry translation, long accountId, bool credited, decimal amount,
        string currencyCode, int calendarYear)
    {
        Assert.Equal(accountId, translation.AccountId);
        Assert.Equal(credited, translation.Credited);
        Assert.Equal($"{currencyCode} {calendarYear} Forex Balance Translation", translation.Narration);
        Assert.Equal(amount, await db.GetAmountAsync(translation));
        Assert.False(await db.IsPostedAsync(translation.Id));
    }

    [Fact]
    public async Task Translations()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = h.Period;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);

        var currency1 = await h.CurrencyAsync(context: db);
        await PeriodRateAsync(h, db, period, currency1, 100m);

        // Receivables
        var account1 = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        var account2 = await h.AccountAsync(AccountType.Receivable, "Receivable 2", currency1, db);
        await ReceiptAsync(h, db, account1, currency1, 110m, 100m);
        await ReceiptAsync(h, db, account2, currency1, 90m, 100m);

        // Payables
        var account3 = await h.AccountAsync(AccountType.Payable, "Payable 3", currency1, db);
        var account4 = await h.AccountAsync(AccountType.Payable, "Payable 4", currency1, db);
        await BillAsync(h, db, account3, currency1, 110m, 100m, currency1);
        await BillAsync(h, db, account4, currency1, 90m, 100m, currency1);

        var currency2 = await h.CurrencyAsync(context: db);
        var periodRate2 = await h.ExchangeRateAsync(100m, currency2, context: db);
        db.PeriodRates.Add(new PeriodRate { PeriodId = period.Id, ExchangeRateId = periodRate2.Id });
        await db.SaveChangesAsync();

        await ReceiptAsync(h, db, account1, currency2, 90m, 100m);

        var adjusting = Harness.AdjustingCopy(period);
        await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        var entries = await db.GetTranslationsAsync(adjusting);

        Assert.Equal(
            [
                new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, -1000m, false),
                new TranslationLine(currency2.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, false),
            ],
            entries[account1.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, false)],
            entries[account2.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, 1000m, false)],
            entries[account3.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, -1000m, false)],
            entries[account4.Name]);

        await db.PostTranslationsAsync(adjusting);

        entries = await db.GetTranslationsAsync(adjusting);

        Assert.Equal(
            [
                new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, -1000m, true),
                new TranslationLine(currency2.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, true),
            ],
            entries[account1.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, true)],
            entries[account2.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, 1000m, true)],
            entries[account3.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, -1000m, true)],
            entries[account4.Name]);
    }
}
