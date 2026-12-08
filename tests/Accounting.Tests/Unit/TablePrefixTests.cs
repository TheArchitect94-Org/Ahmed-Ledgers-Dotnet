using Accounting;
using Accounting.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>The table prefix option: each context names its tables with the prefix of its own options.</summary>
public class TablePrefixTests
{
    [Fact]
    public async Task EachContextUsesTheTablePrefixOfItsOwnOptions()
    {
        var defaultTables = await TablesAfterCreateAsync(new AccountingOptions());
        var customTables = await TablesAfterCreateAsync(new AccountingOptions { TablePrefix = "ledger_" });

        Assert.Contains("accounting_accounts", defaultTables);
        Assert.Contains("ledger_accounts", customTables);
        Assert.DoesNotContain("accounting_accounts", customTables);
    }

    private static async Task<List<string>> TablesAfterCreateAsync(AccountingOptions options)
    {
        var connection = $"Data Source=prefix-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        await using var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();
        await using var db = new AccountingDbContext(new DbContextOptionsBuilder().UseSqlite(keeper).Options, options);
        await db.Database.EnsureCreatedAsync();

        await using var command = keeper.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
