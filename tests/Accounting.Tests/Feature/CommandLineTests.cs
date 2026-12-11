using Accounting;
using Accounting.Cli;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Feature;

/// <summary>
/// The <c>accounting-cli</c> commands, run through <see cref="AccountingCommands"/> on a shared in-memory SQLite database
/// created with the library's model. The messages are upstream's console messages.
/// </summary>
public class CommandLineTests
{
    /// <summary>
    /// A named shared-cache in-memory database with the library's schema and one entity. The returned connection keeps the
    /// database alive; the command opens its own connection to it.
    /// </summary>
    private static async Task<(SqliteConnection Keeper, string Connection, long EntityId)> OpenDatabaseAsync()
    {
        var connection = $"Data Source=cli-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();

        await using var db = new AccountingDbContext(new DbContextOptionsBuilder().UseSqlite(keeper).Options, new AccountingOptions());
        await db.Database.EnsureCreatedAsync();
        var entity = new Entity { Name = "CLI entity" };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        return (keeper, connection, entity.Id);
    }

    [Fact]
    public async Task UnknownEntityExitsWithOne()
    {
        var (keeper, connection, _) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var output = new StringWriter();
        var error = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(["audit-balances", "--entity", "999", "--connection", connection], output, error);

        Assert.Equal(1, exitCode);
        Assert.Equal("There is no Entity with the id 999", error.ToString().Trim());
        Assert.Equal("", output.ToString());
    }

    /// <summary>
    /// Seeds a new entity with a foreign currency balance of 100 at a rate of 2, that was saved after it was created, which the
    /// audit lists. The balance is stored as 200 in the reporting currency. Returns the entity and balance ids.
    /// </summary>
    private static async Task<(long EntityId, long BalanceId)> SeedAuditCandidateAsync(
        SqliteConnection keeper, string name, string reportingCode, string foreignCode)
    {
        await using var db = new AccountingDbContext(
            new DbContextOptionsBuilder().UseSqlite(keeper).Options, new AccountingOptions { HashSeed = "test-seed" });

        var entity = new Entity { Name = name };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        var reporting = new Currency { Name = reportingCode, CurrencyCode = reportingCode, EntityId = entity.Id };
        var foreign = new Currency { Name = foreignCode, CurrencyCode = foreignCode, EntityId = entity.Id };
        db.Currencies.AddRange(reporting, foreign);
        await db.SaveChangesAsync();

        entity.CurrencyId = reporting.Id;
        var period = new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = entity.Id };
        var rate = new ExchangeRate { CurrencyId = foreign.Id, ValidFrom = DateTime.Now.AddDays(-1), Rate = 2m, EntityId = entity.Id };
        var account = new Account { Name = name + " receivable", AccountType = AccountType.Receivable, CurrencyId = foreign.Id, EntityId = entity.Id };
        db.ReportingPeriods.Add(period);
        db.ExchangeRates.Add(rate);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = foreign.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = period.Id,
            TransactionDate = new DateTime(DateTime.Now.Year - 1, 12, 31),
            Reference = "opening",
            BalanceType = EntryType.Debit,
            BalanceValue = 100m,
            EntityId = entity.Id,
        };
        db.Balances.Add(balance);
        await db.SaveChangesAsync();

        await db.Unscoped<Balance>()
            .Where(b => b.Id == balance.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.UpdatedAt, b => b.CreatedAt.AddDays(1)));

        return (entity.Id, balance.Id);
    }

    /// <summary>The cells of the table rows that start with the given balance id and entity id.</summary>
    private static bool HasAuditRow(string output, long balanceId, long entityId, string stored) =>
        output.Split('\n').Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Any(cells => cells.Length >= 5 && cells[0] == balanceId.ToString() && cells[1] == entityId.ToString() && cells[3] == stored);

    [Fact]
    public async Task WithoutAnEntityTheAuditChecksEveryEntity()
    {
        var (keeper, connection, _) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var first = await SeedAuditCandidateAsync(keeper, "First", "GBP", "USD");
        var second = await SeedAuditCandidateAsync(keeper, "Second", "EUR", "JPY");
        var output = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(["audit-balances", "--connection", connection], output, new StringWriter());

        Assert.Equal(0, exitCode);
        // The stored amount is the reporting currency amount (200), not the amount in the balance's own currency (100)
        Assert.True(HasAuditRow(output.ToString(), first.BalanceId, first.EntityId, "200"), output.ToString());
        Assert.True(HasAuditRow(output.ToString(), second.BalanceId, second.EntityId, "200"), output.ToString());
    }

    [Fact]
    public async Task WithAnEntityTheAuditChecksOnlyThatEntity()
    {
        var (keeper, connection, _) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var first = await SeedAuditCandidateAsync(keeper, "First", "GBP", "USD");
        var second = await SeedAuditCandidateAsync(keeper, "Second", "EUR", "JPY");
        var output = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(
            ["audit-balances", "--entity", first.EntityId.ToString(), "--connection", connection], output, new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.True(HasAuditRow(output.ToString(), first.BalanceId, first.EntityId, "200"), output.ToString());
        Assert.False(HasAuditRow(output.ToString(), second.BalanceId, second.EntityId, "200"), output.ToString());
    }

    [Fact]
    public async Task WithoutAnEntityTheRepairChecksEveryEntity()
    {
        var (keeper, connection, _) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var output = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(["repair-balances", "--connection", connection], output, new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.Equal("No misattached Balances found.", output.ToString().Trim());
    }

    [Fact]
    public async Task MissingConnectionExitsWithTwo()
    {
        var error = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(["repair-balances", "--entity", "1"], new StringWriter(), error);

        Assert.Equal(2, exitCode);
        Assert.Contains("--connection is required.", error.ToString());
    }

    [Theory]
    [InlineData("mysql")]
    [InlineData("postgres")]
    public async Task OtherProvidersExitWithTwo(string provider)
    {
        var (keeper, connection, entityId) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var error = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(
            ["audit-balances", "--entity", entityId.ToString(), "--connection", connection, "--provider", provider],
            new StringWriter(),
            error);

        Assert.Equal(2, exitCode);
        Assert.Contains($"Unsupported provider '{provider}'", error.ToString());
    }

    [Fact]
    public async Task AuditOnAnEmptyDatabasePrintsNothingToReview()
    {
        var (keeper, connection, entityId) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var output = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(
            ["audit-balances", "--entity", entityId.ToString(), "--connection", connection],
            output,
            new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.Equal("Nothing to review.", output.ToString().Trim());
    }

    [Fact]
    public async Task RepairOnAnEmptyDatabasePrintsNoMisattachedBalances()
    {
        var (keeper, connection, entityId) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var output = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(
            ["repair-balances", "--entity", entityId.ToString(), "--connection", connection, "--apply"],
            output,
            new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.Equal("No misattached Balances found.", output.ToString().Trim());
    }
}
