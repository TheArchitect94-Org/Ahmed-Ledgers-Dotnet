using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/FinancialYearTest.php: financial years that do not start in January, and the statements,
/// balances and translations that depend on them. The entity is loaded through the test's context, so that its year start
/// is the one the services read. The upstream in-memory ADJUSTING status is a detached copy of the period, so that the
/// stored status is not changed.
/// </summary>
public class FinancialYearTests
{
    /// <summary>Makes the entity's financial year run from July to June, and returns the tracked entity.</summary>
    private static async Task<Entity> StartYearInJulyAsync(Harness h, AccountingDbContext db)
    {
        var entity = await db.RequireEntityAsync(h.Entity.Id);
        entity.YearStart = 7;
        await db.SaveChangesAsync();
        return entity;
    }

    private static async Task<Entity> EntityAsync(Harness h, AccountingDbContext db) => await db.RequireEntityAsync(h.Entity.Id);

    /// <summary>A reporting period (financial year) of the entity, labelled by its calendar year.</summary>
    private static async Task<ReportingPeriod> PeriodAsync(Harness h, AccountingDbContext db, int year)
    {
        var period = new ReportingPeriod { CalendarYear = year, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(period);
        await db.SaveChangesAsync();
        return period;
    }

    /// <summary>An opening balance of an account in a reporting period, dated as given, in the reporting currency.</summary>
    private static async Task OpeningBalanceAsync(Harness h, AccountingDbContext db, Account account, ReportingPeriod period, DateTime date,
        EntryType type, decimal amount)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = account.CurrencyId,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = period.Id,
            TransactionDate = date,
            Reference = "opening",
            BalanceType = type,
            BalanceValue = amount,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A journal entry of one amount against the account, with its counter entry on an account of the given type.</summary>
    private static async Task PostJournalAsync(Harness h, AccountingDbContext db, Account account, DateTime date, decimal amount, bool credited,
        AccountType lineType = AccountType.Control)
    {
        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = date,
            Narration = "journal",
            Credited = credited,
        };
        journal.AddLineItem(Harness.LineItem(await h.AccountAsync(lineType, context: db), amount));
        await db.PostAsync(journal);
    }

    /// <summary>
    /// Posts the cash flows shared by the cash flow tests: 1000 of opening cash, and two 300 sales. The second sale is in the
    /// calendar year after the first, when a next period is given, and the cash carried into it is opened there.
    /// </summary>
    private static async Task PostCashFlowsAsync(Harness h, AccountingDbContext db, ReportingPeriod period, DateTime openingDate,
        DateTime firstSale, DateTime secondSale, ReportingPeriod? nextPeriod = null)
    {
        var bank = await h.AccountAsync(AccountType.Bank, context: db);
        await OpeningBalanceAsync(h, db, bank, period, openingDate, EntryType.Debit, 1000m);
        await PostJournalAsync(h, db, bank, firstSale, 300m, false, AccountType.OperatingRevenue);

        if (nextPeriod is not null)
        {
            await OpeningBalanceAsync(h, db, bank, nextPeriod, new DateTime(nextPeriod.CalendarYear, 1, 1), EntryType.Debit, 1300m);
        }

        await PostJournalAsync(h, db, bank, secondSale, 300m, false, AccountType.OperatingRevenue);
    }

    /// <summary>The cash flow figures of the shared cash flow tests.</summary>
    private static async Task AssertCashFlowsAsync(CashFlowStatement statement)
    {
        await statement.GetSectionsAsync();

        Assert.Equal(600m, statement.Balances[Statements.Profit]);
        Assert.Equal(600m, statement.Balances[Statements.NetCashFlow]);
        Assert.Equal(1000m, statement.Balances[Statements.StartCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.EndCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.CashbookBalance]);
    }

    /// <summary>A closing rate of a currency in a period.</summary>
    private static async Task ClosingRateAsync(Harness h, AccountingDbContext db, ReportingPeriod period, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        db.ClosingRates.Add(new ClosingRate { ReportingPeriodId = period.Id, ExchangeRateId = exchangeRate.Id });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// A receipt of 100 of a foreign currency at 110 in a 2024 period, the upstream translateBalance set-up, prepared for
    /// translation. The receivable is the first foreign account, so it is the first translation.
    /// </summary>
    private static async Task<(Account Account, ReportingPeriod Period, Account Forex, List<JournalEntry> Translations)> TranslateBalanceAsync(
        Harness h, AccountingDbContext db)
    {
        var period = await PeriodAsync(h, db, 2024);
        var currency = await h.CurrencyAsync(context: db);
        await ClosingRateAsync(h, db, period, currency, 2m);

        var account = await h.AccountAsync(AccountType.Receivable, "Foreign receivable", currency, db);
        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = new DateTime(2024, 3, 15),
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(110m, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Foreign bank", currency, db), 100m));
        await db.PostAsync(receipt);

        var forex = await h.AccountAsync(AccountType.Equity, "Forex", context: db);
        var translations = await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(period), forex.Id);
        return (account, period, forex, translations);
    }

    [Fact]
    public async Task YearStart()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        Assert.Equal(new DateTime(2024, 1, 1), Periods.YearStart(2024, (await EntityAsync(h, db)).YearStart));

        var entity = await StartYearInJulyAsync(h, db);

        Assert.Equal(new DateTime(2024, 7, 1), Periods.YearStart(2024, entity.YearStart));
    }

    [Fact]
    public async Task AccountStatementOpeningBalance()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await StartYearInJulyAsync(h, db);

        await PeriodAsync(h, db, 2023);
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), EntryType.Credit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 1000m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 10), 250m, true);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();

        Assert.Equal(-2000m, statement.OpeningBalance);
        Assert.Equal(-1250m, statement.ClosingBalance);
        Assert.Equal(-1000m, statement.Transactions[0].Balance);
        Assert.Equal(-1250m, statement.Transactions[1].Balance);
    }

    [Fact]
    public async Task AccountStatementWithoutPriorPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await StartYearInJulyAsync(h, db);

        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), EntryType.Debit, 2000m);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();

        Assert.Equal(2000m, statement.OpeningBalance);
    }

    [Fact]
    public async Task AccountStatementPriorMovements()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), EntryType.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 3, 5), 300m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 1), 50m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 1000m, false);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();

        Assert.Equal(2, statement.Transactions.Count);
        Assert.Equal(2300m, statement.OpeningBalance);
        Assert.Equal(3350m, statement.ClosingBalance);
    }

    [Fact]
    public async Task AccountBalances()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await StartYearInJulyAsync(h, db);

        await PeriodAsync(h, db, 2023);
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), EntryType.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 500m, false);

        var reportingCurrencyId = h.ReportingCurrencyId;

        Assert.Equal(2000m, (await db.OpeningBalanceAsync(account, 2024))[reportingCurrencyId]);
        Assert.Equal(2500m, (await db.ClosingBalanceAsync(account, new DateTime(2025, 3, 31)))[reportingCurrencyId]);
        Assert.Equal(2000m, (await db.OpeningBalancesAsync(entity, 2024)).Debit);
    }

    [Fact]
    public async Task OpeningBalanceInCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var account = await h.AccountAsync(AccountType.Receivable, context: db);
        await OpeningBalanceAsync(h, db, account, await PeriodAsync(h, db, 2023), new DateTime(2023, 1, 1), EntryType.Debit, 500m);
        await OpeningBalanceAsync(h, db, account, await PeriodAsync(h, db, 2024), new DateTime(2024, 1, 1), EntryType.Debit, 2000m);

        Assert.Equal(2000m, (await db.OpeningBalanceAsync(account, 2024, account.CurrencyId))[account.CurrencyId]);
    }

    [Fact]
    public async Task AccountScheduleInCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var account = await h.AccountAsync(AccountType.Receivable, context: db);
        var prior = await PeriodAsync(h, db, 2023);
        var period = await PeriodAsync(h, db, 2024);

        await OpeningBalanceAsync(h, db, account, prior, new DateTime(2023, 1, 1), EntryType.Debit, 500m);
        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), EntryType.Debit, 2000m);

        var schedule = new AccountSchedule(db, account, account.CurrencyId, new DateTime(2024, 10, 31));
        await schedule.GetTransactionsAsync();

        Assert.Single(schedule.Transactions);
        Assert.Equal(2000m, schedule.OriginalAmount);
    }

    [Fact]
    public async Task TrialBalance()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await StartYearInJulyAsync(h, db);

        await PeriodAsync(h, db, 2023);
        var period = await PeriodAsync(h, db, 2024);

        var trialBalance = new Accounting.Reports.TrialBalance(db, entity, 2024);
        await trialBalance.GetSectionsAsync();

        Assert.Equal(period.Id, trialBalance.ReportingPeriod!.Id);
        Assert.Equal(new DateTime(2025, 6, 30), trialBalance.EndDate);
    }

    [Fact]
    public async Task SectionBalancesStartDate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);
        await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 1), 50m, false);

        var balances = await db.SectionBalancesAsync(entity, [AccountType.Receivable],
            new DateTime(2024, 10, 1), new DateTime(2024, 12, 31), true);

        Assert.Equal(0m, balances.SectionOpeningBalance);
        Assert.Equal(50m, balances.SectionClosingBalance);
    }

    [Fact]
    public async Task ClosingBalanceEndDate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await PostJournalAsync(h, db, account, new DateTime(2024, 12, 31, 14, 30, 0), 50m, false);

        var reportingCurrencyId = h.ReportingCurrencyId;

        Assert.Equal(0m, (await db.ClosingBalanceAsync(account, new DateTime(2024, 12, 30)))[reportingCurrencyId]);
        Assert.Equal(50m, (await db.ClosingBalanceAsync(account, new DateTime(2024, 12, 31)))[reportingCurrencyId]);
    }

    [Fact]
    public async Task SectionBalancesEndDate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);
        await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await PostJournalAsync(h, db, account, new DateTime(2024, 12, 31, 14, 30, 0), 50m, false);

        var balances = await db.SectionBalancesAsync(entity, [AccountType.Receivable],
            new DateTime(2024, 10, 1), new DateTime(2024, 12, 31), true);

        Assert.Equal(50m, balances.SectionClosingBalance);
    }

    [Fact]
    public async Task BalanceSheet()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await StartYearInJulyAsync(h, db);

        await PeriodAsync(h, db, 2023);
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), EntryType.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 500m, false);
        await PostJournalAsync(h, db, account, new DateTime(2025, 2, 5), 100m, false);

        var balanceSheet = new Accounting.Reports.BalanceSheet(db, entity, new DateTime(2025, 3, 31));
        await balanceSheet.GetSectionsAsync();

        Assert.Equal(period.Id, balanceSheet.ReportingPeriod!.Id);
        Assert.Equal(new DateTime(2024, 7, 1), balanceSheet.StartDate);
        Assert.Equal(2600m, balanceSheet.Totals[Statements.Assets]);
        Assert.Equal(-600m, balanceSheet.Totals[Statements.Liabilities]);
    }

    [Fact]
    public async Task CashFlowStatementPastYear()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        await PostCashFlowsAsync(h, db, await PeriodAsync(h, db, 2024), new DateTime(2024, 1, 1),
            new DateTime(2024, 3, 5), new DateTime(2024, 10, 5));

        await AssertCashFlowsAsync(new CashFlowStatement(db, entity, new DateTime(2024, 1, 1), new DateTime(2024, 12, 31)));
    }

    [Fact]
    public async Task CashFlowStatementFinancialYear()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await StartYearInJulyAsync(h, db);

        await PeriodAsync(h, db, 2023);
        await PostCashFlowsAsync(h, db, await PeriodAsync(h, db, 2024), new DateTime(2024, 7, 1),
            new DateTime(2024, 10, 5), new DateTime(2025, 2, 5));

        await AssertCashFlowsAsync(new CashFlowStatement(db, entity, new DateTime(2024, 7, 1), new DateTime(2025, 6, 30)));
    }

    [Fact]
    public async Task CashFlowStatementPartOfYear()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        await PostCashFlowsAsync(h, db, await PeriodAsync(h, db, 2024), new DateTime(2024, 1, 1),
            new DateTime(2024, 3, 5), new DateTime(2024, 10, 1));

        var statement = new CashFlowStatement(db, entity, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetSectionsAsync();

        Assert.Equal(300m, statement.Balances[Statements.Profit]);
        Assert.Equal(1300m, statement.Balances[Statements.StartCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.EndCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.CashbookBalance]);

        var earlier = new CashFlowStatement(db, entity, new DateTime(2024, 4, 1), new DateTime(2024, 9, 30));
        await earlier.GetSectionsAsync();

        Assert.Equal(0m, earlier.Balances[Statements.Profit]);
        Assert.Equal(1300m, earlier.Results[Statements.EndCashBalance]);
    }

    [Fact]
    public async Task CashFlowStatementAcrossYears()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        await PostCashFlowsAsync(h, db, await PeriodAsync(h, db, 2023), new DateTime(2023, 1, 1),
            new DateTime(2023, 11, 5), new DateTime(2024, 2, 5), await PeriodAsync(h, db, 2024));

        await AssertCashFlowsAsync(new CashFlowStatement(db, entity, new DateTime(2023, 10, 1), new DateTime(2024, 3, 31)));
    }

    [Fact]
    public async Task CashFlowStatementDefaultStartDate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        await PostCashFlowsAsync(h, db, await PeriodAsync(h, db, 2024), new DateTime(2024, 1, 1),
            new DateTime(2024, 3, 5), new DateTime(2024, 10, 5));

        await AssertCashFlowsAsync(new CashFlowStatement(db, entity, null, new DateTime(2024, 12, 31)));
    }

    [Fact]
    public async Task SectionBalancesBeforeFirstPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), EntryType.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 3, 5), 50m, false);

        var balances = await db.SectionBalancesAsync(entity, [AccountType.Receivable],
            new DateTime(2000, 1, 1), new DateTime(2024, 12, 31), true);

        Assert.Equal(0m, balances.SectionOpeningBalance);
        Assert.Equal(50m, balances.SectionMovement * -1);
    }

    [Fact]
    public async Task DeletedClosingTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var (account, period, _, translations) = await TranslateBalanceAsync(h, db);

        Assert.True(await db.IsClosedAsync(account, 2024));

        db.Remove(translations[0]);
        await db.SaveChangesAsync();

        Assert.False(await db.IsClosedAsync(account, 2024));
        Assert.Empty((await db.ClosingTransactionsAsync(account, 2024)).Transactions);

        var fresh = await db.Unscoped<ReportingPeriod>().FirstAsync(p => p.Id == period.Id);
        Assert.Empty(await db.GetTranslationsAsync(fresh));
        await db.PostTranslationsAsync(fresh);
    }

    [Fact]
    public async Task MisdatedClosingTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var (account, period, forex, translations) = await TranslateBalanceAsync(h, db);

        // Raw update, as the upstream test does it: the pipeline is not involved
        await db.Unscoped<Transaction>()
            .Where(t => t.Id == translations[0].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.TransactionDate, new DateTime(2026, 10, 30, 10, 0, 0)));

        Assert.True(await db.IsClosedAsync(account, 2024));
        Assert.False(await db.IsClosedAsync(account, 2026));
        Assert.Empty(await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(period), forex.Id));
    }

    [Fact]
    public async Task CurrentReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        entity.YearStart = DateTime.Now.Month % 12 + 1;
        await db.SaveChangesAsync();

        var year = DateTime.Now.Month < entity.YearStart ? DateTime.Now.Year - 1 : DateTime.Now.Year;

        Assert.Equal(year, (await db.GetCurrentReportingPeriodAsync(entity)).CalendarYear);
    }

    [Fact]
    public async Task ForexTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await StartYearInJulyAsync(h, db);

        var period = await PeriodAsync(h, db, 2024);
        var currency = await h.CurrencyAsync(context: db);
        await ClosingRateAsync(h, db, period, currency, 2m);

        var account = await h.AccountAsync(AccountType.Receivable, "Foreign receivable", currency, db);
        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = new DateTime(2025, 3, 15),
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(110m, currency, context: db)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Foreign bank", currency, db), 100m));
        await db.PostAsync(receipt);

        var currencies = await db.TransactionCurrenciesAsync(period);
        Assert.Equal([currency.Id], currencies.Select(c => c.CurrencyId).ToArray());

        var forex = await h.AccountAsync(AccountType.Equity, "Forex", context: db);
        var translations = await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(period), forex.Id);

        Assert.Single(translations);
        Assert.Equal(new DateTime(2025, 6, 30), translations[0].TransactionDate.Date);
        Assert.True(await db.IsClosedAsync(account, 2024));
        Assert.False(await db.IsClosedAsync(account, 2025));
    }
}
