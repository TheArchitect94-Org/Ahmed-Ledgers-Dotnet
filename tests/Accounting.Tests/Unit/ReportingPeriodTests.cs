using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/ReportingPeriodTest.php: reporting period dates, the currencies of its transactions, and the
/// forex translation of its foreign balances. The upstream toString and attributes() assertions are not ported, as the C#
/// models have no such members. The upstream in-memory ADJUSTING status is <see cref="Harness.AdjustingCopy"/>.
/// </summary>
public class ReportingPeriodTests
{
    /// <summary>A closing rate of a currency in a period.</summary>
    private static async Task ClosingRateAsync(Harness h, AccountingDbContext db, ReportingPeriod period, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        db.ClosingRates.Add(new ClosingRate { ReportingPeriodId = period.Id, ExchangeRateId = exchangeRate.Id });
        await db.SaveChangesAsync();
    }

    /// <summary>A receipt of a currency at a rate, from a receivable, with its bank line in the same currency.</summary>
    private static async Task<ClientReceipt> ReceiptAsync(Harness h, AccountingDbContext db, Account receivable, Currency currency, decimal rate, decimal amount)
    {
        var receipt = new ClientReceipt
        {
            AccountId = receivable.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank " + Guid.NewGuid().ToString("N")[..6], currency, db), amount));
        await db.PostAsync(receipt);
        return receipt;
    }

    /// <summary>An invoice of a currency at a rate, to a receivable, with its revenue line in the reporting currency.</summary>
    private static async Task<ClientInvoice> InvoiceAsync(Harness h, AccountingDbContext db, Account receivable, Currency currency, decimal rate, decimal amount)
    {
        var invoice = new ClientInvoice
        {
            AccountId = receivable.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue, context: db), amount));
        await db.PostAsync(invoice);
        return invoice;
    }

    /// <summary>A payment of a currency at a rate, from a payable, with its bank line in the same currency.</summary>
    private static async Task PaymentAsync(Harness h, AccountingDbContext db, Account payable, Currency currency, decimal rate, decimal amount)
    {
        var payment = new SupplierPayment
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "payment",
            ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        payment.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank " + Guid.NewGuid().ToString("N")[..6], currency, db), amount));
        await db.PostAsync(payment);
    }

    /// <summary>A bill of a currency at a rate, to a payable, with its non current asset line in the given currency.</summary>
    private static async Task BillAsync(Harness h, AccountingDbContext db, Account payable, Currency currency, decimal rate, decimal amount,
        Currency? lineCurrency = null)
    {
        var bill = new SupplierBill
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "bill",
            ExchangeRateId = (await h.ExchangeRateAsync(rate, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        bill.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.NonCurrentAsset, currency: lineCurrency, context: db), amount));
        await db.PostAsync(bill);
    }

    [Fact]
    public async Task ReportingPeriodRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var period = new ReportingPeriod { PeriodCount = 1, CalendarYear = DateTime.Now.Year, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(period);
        await db.SaveChangesAsync();

        var last = await db.ReportingPeriods.OrderBy(p => p.Id).LastAsync();
        Assert.Equal(period.CalendarYear, last.CalendarYear);
    }

    [Fact]
    public async Task ReportingPeriodEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = new Entity { Name = "Other entity" };
        h.Db.Entities.Add(other);
        await h.Db.SaveChangesAsync();

        await using var otherDb = h.ContextFor(other.Id);

        Assert.Equal(0, await otherDb.ReportingPeriods.CountAsync());
        Assert.Equal(1, await h.Db.ReportingPeriods.CountAsync());
    }

    [Fact]
    public async Task ReportingPeriodRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        // An unsaved period has no record to recycle. EF cannot delete an unsaved entity, so the port checks it is detached.
        var period = new ReportingPeriod { PeriodCount = 1, CalendarYear = DateTime.Now.Year };

        Assert.Equal(Microsoft.EntityFrameworkCore.EntityState.Detached, db.Entry(period).State);
        Assert.Empty(await db.RecycledObjects.ToListAsync());
    }

    [Fact]
    public async Task ReportingPeriodDates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await db.RequireEntityAsync(h.Entity.Id);

        Assert.Equal(DateTime.Now.Year, Periods.Year(DateTime.Now, entity.YearStart));
        Assert.Equal(2025, Periods.Year(new DateTime(2025, 6, 25), entity.YearStart));
        Assert.Equal(new DateTime(2025, 1, 1), Periods.PeriodStart(new DateTime(2025, 6, 25), entity.YearStart));

        entity.YearStart = 4;
        await db.SaveChangesAsync();

        Assert.Equal(2024, Periods.Year(new DateTime(2025, 3, 25), entity.YearStart));
        Assert.Equal(new DateTime(2024, 4, 1), Periods.PeriodStart(new DateTime(2025, 3, 25), entity.YearStart));
        Assert.Equal(new DateTime(2025, 3, 31), Periods.PeriodEnd(new DateTime(2025, 3, 25), entity.YearStart));
    }

    [Fact]
    public async Task MissingReportPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await db.RequireEntityAsync(h.Entity.Id);

        var ex = await Assert.ThrowsAsync<MissingReportingPeriod>(() => db.GetPeriodAsync(new DateTime(1970, 1, 1), entity));
        Assert.Contains("has no reporting period defined for the year", ex.Message);
    }

    [Fact]
    public async Task TransactionCurrencies()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = h.Period;

        var currency1 = await h.CurrencyAsync(context: db);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        var receipt = await ReceiptAsync(h, db, receivable, currency1, 110m, 100m);
        var invoice = await InvoiceAsync(h, db, receivable, currency1, 100m, 100m);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex", context: db);
        db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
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

        var currencies = await db.TransactionCurrenciesAsync(period);
        Assert.Equal(2, currencies.Count);
        Assert.Equal(currency1.Id, currencies[0].CurrencyId);
        Assert.Equal(currency2.Id, currencies[1].CurrencyId);

        var receivableCurrencies = await db.TransactionCurrenciesAsync(period, receivable.Id);
        Assert.Single(receivableCurrencies);
        Assert.Equal(currency1.Id, receivableCurrencies[0].CurrencyId);

        var payableCurrencies = await db.TransactionCurrenciesAsync(period, payable.Id);
        Assert.Single(payableCurrencies);
        Assert.Equal(currency2.Id, payableCurrencies[0].CurrencyId);
    }

    [Fact]
    public async Task InvalidAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Receivable, context: db);

        var ex = await Assert.ThrowsAsync<Accounting.Exceptions.InvalidAccountType>(() =>
            db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id));

        // The library's text: its other account type messages are in lower case too
        Assert.Contains("Transaltion Forex Account must be of type Equity", ex.Message);
    }

    [Fact]
    public async Task PeriodStatus()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);

        var ex = await Assert.ThrowsAsync<InvalidPeriodStatus>(() => db.PrepareBalancesTranslationAsync(h.Period, forex.Id));
        Assert.Contains("Reporting Period must have Adjusting status to translate foreign balances", ex.Message);
    }

    [Fact]
    public async Task PeriodStatusUsesTheConfiguredLabel()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        db.AccountingOptions.ReportingPeriodStatusNames[Accounting.PeriodStatus.Adjusting] = "Translating";

        var ex = await Assert.ThrowsAsync<InvalidPeriodStatus>(() => db.PrepareBalancesTranslationAsync(h.Period, forex.Id));
        Assert.Equal("Reporting Period must have Translating status to translate foreign balances", ex.Message);
    }

    [Fact]
    public async Task MissingClosingRate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        var adjusting = Harness.AdjustingCopy(h.Period);

        Assert.Empty(await db.PrepareBalancesTranslationAsync(adjusting, forex.Id));

        var currency1 = await h.CurrencyAsync(context: db);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        await ReceiptAsync(h, db, receivable, currency1, 110m, 100m);

        var ex = await Assert.ThrowsAsync<MissingClosingRate>(() => db.PrepareBalancesTranslationAsync(adjusting, forex.Id));
        Assert.Contains($"Closing Rate for {currency1.CurrencyCode} is missing", ex.Message);
    }

    [Fact]
    public async Task BalancesTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);
        var adjusting = Harness.AdjustingCopy(h.Period);

        var currency1 = await h.CurrencyAsync(context: db);
        await ClosingRateAsync(h, db, h.Period, currency1, 100m);

        // Receivables
        var account1 = await h.AccountAsync(AccountType.Receivable, "Receivable 1", currency1, db);
        var account2 = await h.AccountAsync(AccountType.Receivable, "Receivable 2", currency1, db);
        await ReceiptAsync(h, db, account1, currency1, 110m, 100m);
        await ReceiptAsync(h, db, account2, currency1, 90m, 100m);

        var transactions = await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        await AssertTranslationAsync(db, transactions[0], account1.Id, credited: true, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
        await AssertTranslationAsync(db, transactions[1], account2.Id, credited: false, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);

        // Payables
        var account3 = await h.AccountAsync(AccountType.Payable, "Payable 3", currency1, db);
        var account4 = await h.AccountAsync(AccountType.Payable, "Payable 4", currency1, db);
        await BillAsync(h, db, account3, currency1, 110m, 100m, currency1);
        await BillAsync(h, db, account4, currency1, 90m, 100m, currency1);

        transactions = await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        await AssertTranslationAsync(db, transactions[0], account3.Id, credited: false, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
        await AssertTranslationAsync(db, transactions[1], account4.Id, credited: true, amount: 1000m, currency1.CurrencyCode, h.Period.CalendarYear);
    }

    /// <summary>A translation journal entry is unposted, credited as given, and of the given amount against the account.</summary>
    private static async Task AssertTranslationAsync(AccountingDbContext db, JournalEntry translation, long accountId, bool credited, decimal amount,
        string currencyCode, int calendarYear)
    {
        Assert.Equal(accountId, translation.AccountId);
        Assert.Equal(credited, translation.Credited);
        Assert.Equal($"{currencyCode} {calendarYear} Forex Balance Translation", translation.Narration);
        Assert.Equal(amount, await db.GetAmountAsync(translation));
        Assert.False(await db.IsPostedAsync(translation.Id));
    }

    [Fact]
    public async Task ClosingTransactions()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = h.Period;
        var forex = await h.AccountAsync(AccountType.Equity, context: db);

        var currency1 = await h.CurrencyAsync(context: db);
        await ClosingRateAsync(h, db, period, currency1, 100m);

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
        var closingRate2 = await h.ExchangeRateAsync(100m, currency2, context: db);
        db.ClosingRates.Add(new ClosingRate { ReportingPeriodId = period.Id, ExchangeRateId = closingRate2.Id });
        await db.SaveChangesAsync();

        await ReceiptAsync(h, db, account1, currency2, 90m, 100m);

        var adjusting = Harness.AdjustingCopy(period);
        await db.PrepareBalancesTranslationAsync(adjusting, forex.Id);

        var transactions = await db.GetTranslationsAsync(adjusting);

        Assert.Equal(
            [
                new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, -1000m, false),
                new TranslationLine(currency2.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, false),
            ],
            transactions[account1.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, false)],
            transactions[account2.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, 1000m, false)],
            transactions[account3.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, -1000m, false)],
            transactions[account4.Name]);

        await db.PostTranslationsAsync(adjusting);

        transactions = await db.GetTranslationsAsync(adjusting);

        Assert.Equal(
            [
                new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, -1000m, true),
                new TranslationLine(currency2.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, true),
            ],
            transactions[account1.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, 1000m, true)],
            transactions[account2.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -11000m, -10000m, 1000m, true)],
            transactions[account3.Name]);
        Assert.Equal(
            [new TranslationLine(currency1.CurrencyCode, 100m, -100m, -9000m, -10000m, -1000m, true)],
            transactions[account4.Name]);
    }
}
