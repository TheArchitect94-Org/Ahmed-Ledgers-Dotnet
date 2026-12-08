using Accounting;
using Accounting.Cli;
using Accounting.Data;
using Accounting.Models;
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

    [Fact]
    public async Task MissingEntityExitsWithTwo()
    {
        var (keeper, connection, _) = await OpenDatabaseAsync();
        await using var _keeper = keeper;
        var error = new StringWriter();

        var exitCode = await AccountingCommands.RunAsync(["audit-balances", "--connection", connection], new StringWriter(), error);

        Assert.Equal(2, exitCode);
        Assert.Contains("--entity is required.", error.ToString());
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
