using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/RepairBalancesTest.php, against the library's <see cref="MisattachedBalances"/>. The upstream
/// <c>accounting:repair-balances</c> console command is a host CLI, so the port calls the library it runs: its "Nothing was changed"
/// and "No misattached Balances found" output is not asserted, and an unknown entity (exit code 1) is a <see cref="MissingEntity"/>.
/// </summary>
public sealed class RepairBalancesTests : IAsyncLifetime
{
    /// <summary>The created time of a balance written in March 2025: before the July year start, in the 2025 period.</summary>
    private static readonly DateTime March2025 = new(2025, 3, 10, 9, 0, 0);

    private Harness _h = null!;
    private AccountingDbContext _db = null!;
    private Entity _entity = null!;
    private ReportingPeriod _year2024 = null!;
    private ReportingPeriod _year2025 = null!;

    /// <summary>The upstream setUp: a July year start, and reporting periods for 2024 and 2025.</summary>
    public async Task InitializeAsync()
    {
        _h = await Harness.CreateAsync();
        _db = _h.Db;

        _entity = await _db.RequireEntityAsync(_h.Entity.Id);
        _entity.YearStart = 7;
        await _db.SaveChangesAsync();

        _year2024 = new ReportingPeriod { CalendarYear = 2024, PeriodCount = 1, EntityId = _entity.Id };
        _year2025 = new ReportingPeriod { CalendarYear = 2025, PeriodCount = 1, EntityId = _entity.Id };
        _db.ReportingPeriods.AddRange(_year2024, _year2025);
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _h.DisposeAsync();

    private async Task<Account> AccountAsync() => await _h.AccountAsync(AccountType.Receivable, context: _db);

    /// <summary>
    /// A debit opening balance of 2000 on the account in the period, written (created) at the given time. The transaction date
    /// is 1 July 2024, as the upstream factory has it, and <paramref name="transactionNo"/> overrides the generated number.
    /// </summary>
    private async Task<Balance> BalanceWrittenAtAsync(Account account, ReportingPeriod period, DateTime createdAt,
        DateTime? transactionDate = null, string? transactionNo = null)
    {
        var rate = await _h.ExchangeRateAsync(1m, context: _db);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = account.CurrencyId,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = period.Id,
            TransactionDate = transactionDate ?? new DateTime(2024, 7, 1),
            Reference = "opening",
            BalanceType = EntryType.Debit,
            BalanceValue = 2000m,
            TransactionNo = transactionNo ?? "",
        };
        _db.Balances.Add(balance);
        await _db.SaveChangesAsync();

        await _db.Unscoped<Balance>()
            .Where(b => b.Id == balance.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.CreatedAt, createdAt));

        return await Fresh(balance);
    }

    /// <summary>A balance as the database has it now, not as this context tracked it.</summary>
    private async Task<Balance> Fresh(Balance balance) =>
        await _db.Unscoped<Balance>().AsNoTracking().FirstAsync(b => b.Id == balance.Id);

    private async Task AssertOpeningBalancesAsync(Account account, decimal year2024, decimal year2025)
    {
        var currency = _entity.CurrencyId!.Value;
        Assert.Equal(year2024, (await _db.OpeningBalanceAsync(account, 2024))[currency]);
        Assert.Equal(year2025, (await _db.OpeningBalanceAsync(account, 2025))[currency]);
    }

    [Fact]
    public async Task FindingsReadInAFreshContextCarryTheirAmount()
    {
        // The console command runs in its own context, where nothing is tracked: the finding's amount must still be readable.
        var account = await AccountAsync();
        await BalanceWrittenAtAsync(account, _year2025, March2025);

        await using var fresh = _h.ContextFor(_entity.Id);
        var findings = await MisattachedBalances.FindAsync(fresh, _entity);

        var finding = Assert.Single(findings);
        Assert.Equal(2000m, finding.Balance.Amount);
    }

    [Fact]
    public async Task RepairRestoresReports()
    {
        var account = await AccountAsync();
        await BalanceWrittenAtAsync(account, _year2025, March2025);
        await AssertOpeningBalancesAsync(account, 0, 2000);

        var statement = new AccountStatement(_db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();
        Assert.Equal(0m, statement.OpeningBalance);

        Assert.Equal(1, await _db.RepairAsync(await _db.FindAsync()));

        await AssertOpeningBalancesAsync(account, 2000, 0);

        statement = new AccountStatement(_db, account, null, new DateTime(2024, 10, 1), new DateTime(2024, 10, 31));
        await statement.GetTransactionsAsync();
        Assert.Equal(2000m, statement.OpeningBalance);
        Assert.Empty(await _db.FindAsync());
    }

    [Fact]
    public async Task DryRun()
    {
        var account = await AccountAsync();
        await BalanceWrittenAtAsync(account, _year2025, March2025);

        // Listing finds it, and changes nothing
        Assert.Single(await _db.FindAsync());
        await AssertOpeningBalancesAsync(account, 0, 2000);
    }

    [Fact]
    public async Task CorrectBalancesAreNotFound()
    {
        await BalanceWrittenAtAsync(await AccountAsync(), _year2024, new DateTime(2025, 3, 10, 9, 0, 0));
        await BalanceWrittenAtAsync(await AccountAsync(), _year2025, new DateTime(2025, 8, 10, 9, 0, 0));
        await BalanceWrittenAtAsync(await AccountAsync(), _year2025, new DateTime(2024, 3, 10, 9, 0, 0));

        Assert.Empty(await _db.FindAsync());
    }

    [Fact]
    public async Task JanuaryYearIsNotChecked()
    {
        await BalanceWrittenAtAsync(await AccountAsync(), _year2025, March2025);

        _entity.YearStart = 1;
        await _db.SaveChangesAsync();

        Assert.Empty(await _db.FindAsync());
    }

    [Fact]
    public async Task TransactionNumbers()
    {
        var account = await AccountAsync();
        var defaultNo = $"{account.Id}{_h.Currency.CurrencyCode}";
        var generated = await BalanceWrittenAtAsync(account, _year2025, March2025, transactionNo: defaultNo + "2025");
        var manual = await BalanceWrittenAtAsync(account, _year2025, March2025, transactionNo: "OB-17");

        await _db.RepairAsync(await _db.FindAsync());

        Assert.Equal(defaultNo + "2024", (await Fresh(generated)).TransactionNo);
        Assert.Equal("OB-17", (await Fresh(manual)).TransactionNo);
    }

    [Fact]
    public async Task ClosedPeriodIsBlocked()
    {
        var account = await AccountAsync();
        await BalanceWrittenAtAsync(account, _year2025, March2025);

        _year2024.Status = PeriodStatus.Closed;
        await _db.SaveChangesAsync();

        var findings = await _db.FindAsync();
        Assert.Equal(MisattachedBalances.ClosedPeriod, findings[0].Blocked);
        Assert.Equal(0, await _db.RepairAsync(findings));
        await AssertOpeningBalancesAsync(account, 0, 2000);
    }

    [Fact]
    public async Task MissingPeriodIsBlocked()
    {
        var period = new ReportingPeriod { CalendarYear = 2022, PeriodCount = 1, EntityId = _entity.Id };
        _db.ReportingPeriods.Add(period);
        await _db.SaveChangesAsync();

        await BalanceWrittenAtAsync(await AccountAsync(), period, new DateTime(2022, 3, 10, 9, 0, 0),
            transactionDate: new DateTime(2022, 7, 1));

        var findings = await _db.FindAsync();
        Assert.Single(findings);
        Assert.Equal(MisattachedBalances.MissingPeriod, findings[0].Blocked);
    }

    [Fact]
    public async Task EntityOption()
    {
        await BalanceWrittenAtAsync(await AccountAsync(), _year2025, March2025);

        var other = new Entity { Name = "Other entity", YearStart = 7 };
        _db.Entities.Add(other);
        await _db.SaveChangesAsync();

        Assert.Empty(await _db.FindAsync(await _db.RequireEntityAsync(other.Id)));
        await Assert.ThrowsAsync<MissingEntity>(() => _db.RequireEntityAsync(999999));
    }

    [Fact]
    public async Task WithoutLoggedInUser()
    {
        var account = await AccountAsync();
        await BalanceWrittenAtAsync(account, _year2025, March2025);

        await using var anonymous = _h.AnonymousDb();
        await anonymous.RepairAsync(await anonymous.FindAsync());

        await AssertOpeningBalancesAsync(account, 2000, 0);
    }

    [Fact]
    public async Task NewBalancesAreNotMisattached()
    {
        _entity.YearStart = DateTime.Now.Month % 12 + 1;
        await _db.SaveChangesAsync();
        var year = DateTime.Now.Month < _entity.YearStart ? DateTime.Now.Year - 1 : DateTime.Now.Year;

        var account = await AccountAsync();
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = account.CurrencyId,
            TransactionDate = _entity.PeriodStartFor(DateTime.Now),
            BalanceValue = 2000m,
        };
        _db.Balances.Add(balance);
        await _db.SaveChangesAsync();

        var period = await _db.ReportingPeriods.FirstAsync(p => p.Id == balance.ReportingPeriodId);
        Assert.Equal(year, period.CalendarYear);
    }
}
