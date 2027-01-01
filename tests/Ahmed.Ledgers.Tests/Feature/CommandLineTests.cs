using Ahmed.Ledgers;
using Ahmed.Ledgers.Cli;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Feature;

public class CommandLineTests
{
    private static async Task<(SqliteConnection Keeper, string Connection, long EntityId)> OpenDatabaseAsync()
    {
        var connection = $"Data Source=cli-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();

        await using var db = new LedgerDbContext(new DbContextOptionsBuilder().UseSqlite(keeper).Options, new LedgerOptions());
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

        var exitCode = await LedgerCommands.RunAsync(["audit-balances", "--entity", "999", "--connection", connection], output, error);

        Assert.Equal(1, exitCode);
        Assert.Equal("There is no Entity with the id 999", error.ToString().Trim());
        Assert.Equal("", output.ToString());
    }

    private static async Task<(long EntityId, long BalanceId)> SeedAuditCandidateAsync(
        SqliteConnection keeper, string name, string reportingCode, string foreignCode)
    {
        await using var db = new LedgerDbContext(
            new DbContextOptionsBuilder().UseSqlite(keeper).Options, new LedgerOptions { HashSeed = "test-seed" });

        return await SeedAuditCandidateAsync(db, name, reportingCode, foreignCode);
    }

    private static async Task<(long EntityId, long BalanceId)> SeedAuditCandidateAsync(
        LedgerDbContext db, string name, string reportingCode, string foreignCode)
    {
        var entity = new Entity { Name = name };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        var reporting = new Currency { Name = reportingCode, CurrencyCode = reportingCode, EntityId = entity.Id };
        var foreign = new Currency { Name = foreignCode, CurrencyCode = foreignCode, EntityId = entity.Id };
        db.Currencies.AddRange(reporting, foreign);
        await db.SaveChangesAsync();

        entity.CurrencyId = reporting.Id;
        var period = new Period { CalendarYear = DateTime.UtcNow.Year, PeriodCount = 1, EntityId = entity.Id };
        var rate = new ExchangeRate { CurrencyId = foreign.Id, ValidFrom = DateTime.UtcNow.AddDays(-1), Rate = 2m, EntityId = entity.Id };
        var account = new Account { Name = name + " receivable", AccountType = AccountType.Receivable, CurrencyId = foreign.Id, EntityId = entity.Id };
        db.Periods.Add(period);
        db.ExchangeRates.Add(rate);
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = foreign.Id,
            ExchangeRateId = rate.Id,
            PeriodId = period.Id,
            EntryDate = new DateTime(DateTime.UtcNow.Year - 1, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            Reference = "opening",
            BalanceType = Side.Debit,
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

        var exitCode = await LedgerCommands.RunAsync(["audit-balances", "--connection", connection], output, new StringWriter());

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

        var exitCode = await LedgerCommands.RunAsync(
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

        var exitCode = await LedgerCommands.RunAsync(["repair-balances", "--connection", connection], output, new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.Equal("No misattached Balances found.", output.ToString().Trim());
    }

    private sealed class PostgreSqlFactAttribute : FactAttribute
    {
        public PostgreSqlFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LEDGERS_TEST_POSTGRES")))
            {
                Skip = "Set LEDGERS_TEST_POSTGRES to an empty disposable PostgreSQL database.";
            }
        }
    }

    // The host that populated an existing PostgreSQL ledger can store its timestamps in UTC.
    // Apply that convention only to the fixture writer. The CLI opens a separate, ordinary context.
    private sealed class PostgreSqlSeedContext(DbContextOptions options, LedgerOptions ledgerOptions)
        : LedgerDbContext(options, ledgerOptions)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder builder)
        {
            base.ConfigureConventions(builder);
            builder.Properties<DateTime>().HaveConversion<UtcTimestamp>();
        }
    }

    private sealed class UtcTimestamp() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        value => value.ToUniversalTime(), value => value);

    [PostgreSqlFact]
    public async Task PostgreSqlCommandsUseCustomPrefixAndRepairOnlyWithApply()
    {
        var connection = Environment.GetEnvironmentVariable("LEDGERS_TEST_POSTGRES")!;
        const string prefix = "cli_test_";
        await using var db = new PostgreSqlSeedContext(new DbContextOptionsBuilder().UseNpgsql(connection).Options,
            new LedgerOptions { TablePrefix = prefix, HashSeed = "test-seed" });
        await db.Database.EnsureCreatedAsync();
        var (entityId, balanceId) = await SeedAuditCandidateAsync(db, "Postgres", "GBP", "USD");
        var entity = await db.Entities.SingleAsync(e => e.Id == entityId);
        entity.YearStart = 7;
        var current = await db.Periods.SingleAsync(p => p.EntityId == entityId);
        var previous = new Period { CalendarYear = current.CalendarYear - 1, PeriodCount = 1, EntityId = entityId };
        db.Periods.Add(previous);
        await db.SaveChangesAsync();
        var created = new DateTime(current.CalendarYear, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        await db.Unscoped<Balance>().Where(b => b.Id == balanceId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.CreatedAt, created)
                .SetProperty(b => b.UpdatedAt, created.AddDays(1)));

        async Task<string> Run(string command, params string[] extra)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var code = await LedgerCommands.RunAsync(
                [command, "--provider=PostgreSQL", "--connection", connection, "--table-prefix", prefix,
                    "--entity", entityId.ToString(), .. extra], output, error);
            Assert.True(code == 0, error.ToString());
            return output.ToString();
        }

        Task<long> ReadPeriod() => db.Unscoped<Balance>().Where(b => b.Id == balanceId)
            .Select(b => b.PeriodId).SingleAsync();

        var audit = await Run("audit-balances");
        Assert.True(HasAuditRow(audit, balanceId, entityId, "200"), audit);
        Assert.Contains("Nothing was changed", await Run("repair-balances"));
        Assert.Equal(current.Id, await ReadPeriod());
        Assert.Contains("1 of 1 Balances moved", await Run("repair-balances", "--apply"));
        Assert.Equal(previous.Id, await ReadPeriod());
    }

    [Fact]
    public async Task MissingConnectionExitsWithTwo()
    {
        var error = new StringWriter();

        var exitCode = await LedgerCommands.RunAsync(["repair-balances", "--entity", "1"], new StringWriter(), error);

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

        var exitCode = await LedgerCommands.RunAsync(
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

        var exitCode = await LedgerCommands.RunAsync(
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

        var exitCode = await LedgerCommands.RunAsync(
            ["repair-balances", "--entity", entityId.ToString(), "--connection", connection, "--apply"],
            output,
            new StringWriter());

        Assert.Equal(0, exitCode);
        Assert.Equal("No misattached Balances found.", output.ToString().Trim());
    }
}
