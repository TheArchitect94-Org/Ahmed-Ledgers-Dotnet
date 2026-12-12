using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;

namespace Accounting.Tests.Feature;

public class FinancialYearTests
{
    private static async Task<Entity> StartYearInJulyAsync(Harness h, AccountingDbContext db)
    {
        var entity = await db.RequireEntityAsync(h.Entity.Id);
        entity.YearStart = 7;
        await db.SaveChangesAsync();
        return entity;
    }

    private static async Task<Entity> EntityAsync(Harness h, AccountingDbContext db) => await db.RequireEntityAsync(h.Entity.Id);

    private static async Task<Period> PeriodAsync(Harness h, AccountingDbContext db, int year)
    {
        var period = new Period { CalendarYear = year, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(period);
        await db.SaveChangesAsync();
        return period;
    }

    private static async Task OpeningBalanceAsync(Harness h, AccountingDbContext db, Account account, Period period, DateTime date,
        Side type, decimal amount)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = account.CurrencyId,
            ExchangeRateId = rate.Id,
            PeriodId = period.Id,
            EntryDate = date,
            Reference = "opening",
            BalanceType = type,
            BalanceValue = amount,
        });
        await db.SaveChangesAsync();
    }

    private static async Task PostJournalAsync(Harness h, AccountingDbContext db, Account account, DateTime date, decimal amount, bool credited,
        AccountType lineType = AccountType.Control)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = date;
        journal.Narration = "journal";
        journal.Credited = credited;
        journal.AddLine(Harness.Line(await h.AccountAsync(lineType, context: db), amount));
        await db.PostAsync(journal);
    }

    private static async Task PostCashFlowsAsync(Harness h, AccountingDbContext db, Period period, DateTime openingDate,
        DateTime firstSale, DateTime secondSale, Period? nextPeriod = null)
    {
        var bank = await h.AccountAsync(AccountType.Bank, context: db);
        await OpeningBalanceAsync(h, db, bank, period, openingDate, Side.Debit, 1000m);
        await PostJournalAsync(h, db, bank, firstSale, 300m, false, AccountType.OperatingRevenue);

        if (nextPeriod is not null)
        {
            await OpeningBalanceAsync(h, db, bank, nextPeriod, new DateTime(nextPeriod.CalendarYear, 1, 1), Side.Debit, 1300m);
        }

        await PostJournalAsync(h, db, bank, secondSale, 300m, false, AccountType.OperatingRevenue);
    }

    private static async Task AssertCashFlowsAsync(CashFlowStatement statement)
    {
        await statement.GetSectionsAsync();

        Assert.Equal(600m, statement.Balances[Statements.Profit]);
        Assert.Equal(600m, statement.Balances[Statements.NetCashFlow]);
        Assert.Equal(1000m, statement.Balances[Statements.StartCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.EndCashBalance]);
        Assert.Equal(1600m, statement.Results[Statements.CashbookBalance]);
    }

    private static async Task PeriodRateAsync(Harness h, AccountingDbContext db, Period period, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        db.PeriodRates.Add(new PeriodRate { PeriodId = period.Id, ExchangeRateId = exchangeRate.Id });
        await db.SaveChangesAsync();
    }

    private static async Task<(Account Account, Period Period, Account Forex, List<JournalEntry> Translations)> TranslateBalanceAsync(
        Harness h, AccountingDbContext db)
    {
        var period = await PeriodAsync(h, db, 2024);
        var currency = await h.CurrencyAsync(context: db);
        await PeriodRateAsync(h, db, period, currency, 2m);

        var account = await h.AccountAsync(AccountType.Receivable, "Foreign receivable", currency, db);
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = new DateTime(2024, 3, 15);
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(110m, currency, context: db)).Id;
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Foreign bank", currency, db), 100m));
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

        Assert.Equal(new DateTime(2024, 1, 1), PeriodMath.YearStart(2024, (await EntityAsync(h, db)).YearStart));

        var entity = await StartYearInJulyAsync(h, db);

        Assert.Equal(new DateTime(2024, 7, 1), PeriodMath.YearStart(2024, entity.YearStart));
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

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), Side.Credit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 1000m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 10), 250m, true);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetEntriesAsync();

        Assert.Equal(-2000m, statement.OpeningBalance);
        Assert.Equal(-1250m, statement.ClosingBalance);
        Assert.Equal(-1000m, statement.Entries[0].Balance);
        Assert.Equal(-1250m, statement.Entries[1].Balance);
    }

    [Fact]
    public async Task AccountStatementWithoutPriorPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await StartYearInJulyAsync(h, db);

        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), Side.Debit, 2000m);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetEntriesAsync();

        Assert.Equal(2000m, statement.OpeningBalance);
    }

    [Fact]
    public async Task AccountStatementPriorMovements()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var period = await PeriodAsync(h, db, 2024);
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), Side.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 3, 5), 300m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 1), 50m, false);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 1000m, false);

        var statement = new AccountStatement(db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetEntriesAsync();

        Assert.Equal(2, statement.Entries.Count);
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

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), Side.Debit, 2000m);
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
        await OpeningBalanceAsync(h, db, account, await PeriodAsync(h, db, 2023), new DateTime(2023, 1, 1), Side.Debit, 500m);
        await OpeningBalanceAsync(h, db, account, await PeriodAsync(h, db, 2024), new DateTime(2024, 1, 1), Side.Debit, 2000m);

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

        await OpeningBalanceAsync(h, db, account, prior, new DateTime(2023, 1, 1), Side.Debit, 500m);
        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), Side.Debit, 2000m);

        var schedule = new AccountSchedule(db, account, account.CurrencyId, new DateTime(2024, 10, 31));
        await schedule.GetEntriesAsync();

        Assert.Single(schedule.Entries);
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

        Assert.Equal(period.Id, trialBalance.Period!.Id);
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

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 7, 1), Side.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 10, 5), 500m, false);
        await PostJournalAsync(h, db, account, new DateTime(2025, 2, 5), 100m, false);

        var balanceSheet = new Accounting.Reports.BalanceSheet(db, entity, new DateTime(2025, 3, 31));
        await balanceSheet.GetSectionsAsync();

        Assert.Equal(period.Id, balanceSheet.Period!.Id);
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

        await OpeningBalanceAsync(h, db, account, period, new DateTime(2024, 1, 1), Side.Debit, 2000m);
        await PostJournalAsync(h, db, account, new DateTime(2024, 3, 5), 50m, false);

        var balances = await db.SectionBalancesAsync(entity, [AccountType.Receivable],
            new DateTime(2000, 1, 1), new DateTime(2024, 12, 31), true);

        Assert.Equal(0m, balances.SectionOpeningBalance);
        Assert.Equal(50m, balances.SectionMovement * -1);
    }

    [Fact]
    public async Task DeletedTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var (account, period, _, translations) = await TranslateBalanceAsync(h, db);

        Assert.True(await db.IsClosedAsync(account, 2024));

        db.Remove(translations[0]);
        await db.SaveChangesAsync();

        Assert.False(await db.IsClosedAsync(account, 2024));
        Assert.Empty((await db.TranslationsAsync(account, 2024)).Entries);

        var fresh = await db.Unscoped<Period>().FirstAsync(p => p.Id == period.Id);
        Assert.Empty(await db.GetTranslationsAsync(fresh));
        await db.PostTranslationsAsync(fresh);
    }

    [Fact]
    public async Task MisdatedTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var (account, period, forex, translations) = await TranslateBalanceAsync(h, db);

        await db.Unscoped<Entry>()
            .Where(t => t.Id == translations[0].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.EntryDate, new DateTime(2026, 10, 30, 10, 0, 0)));

        Assert.True(await db.IsClosedAsync(account, 2024));
        Assert.False(await db.IsClosedAsync(account, 2026));
        Assert.Empty(await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(period), forex.Id));
    }

    [Fact]
    public async Task CurrentPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = await EntityAsync(h, db);

        entity.YearStart = DateTime.Now.Month % 12 + 1;
        await db.SaveChangesAsync();

        var year = DateTime.Now.Month < entity.YearStart ? DateTime.Now.Year - 1 : DateTime.Now.Year;

        Assert.Equal(year, (await db.GetCurrentPeriodAsync(entity)).CalendarYear);
    }

    [Fact]
    public async Task ForexTranslation()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await StartYearInJulyAsync(h, db);

        var period = await PeriodAsync(h, db, 2024);
        var currency = await h.CurrencyAsync(context: db);
        await PeriodRateAsync(h, db, period, currency, 2m);

        var account = await h.AccountAsync(AccountType.Receivable, "Foreign receivable", currency, db);
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = new DateTime(2025, 3, 15);
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(110m, currency, context: db)).Id;
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Foreign bank", currency, db), 100m));
        await db.PostAsync(receipt);

        var currencies = await db.EntryCurrenciesAsync(period);
        Assert.Equal([currency.Id], currencies.Select(c => c.CurrencyId).ToArray());

        var forex = await h.AccountAsync(AccountType.Equity, "Forex", context: db);
        var translations = await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(period), forex.Id);

        Assert.Single(translations);
        Assert.Equal(new DateTime(2025, 6, 30), translations[0].EntryDate.Date);
        Assert.True(await db.IsClosedAsync(account, 2024));
        Assert.False(await db.IsClosedAsync(account, 2025));
    }
}
