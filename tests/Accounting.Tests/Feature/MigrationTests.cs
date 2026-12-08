using Accounting;
using Accounting.Data;
using Accounting.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Feature;

/// <summary>
/// The included migration, applied to a fresh SQLite database. Its tables and columns must be the model's, so the migration
/// and <see cref="AccountingDbContext"/> cannot drift apart.
/// </summary>
public class MigrationTests
{
    /// <summary>A fresh in-memory SQLite database with the migrations applied, and the connection that keeps it alive.</summary>
    private static async Task<(SqliteConnection Keeper, AccountingDbContext Db)> MigrateFreshDatabaseAsync()
    {
        var connection = $"Data Source=migrate-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();

        var db = new AccountingDbContext(new DbContextOptionsBuilder().UseSqlite(keeper).Options, new AccountingOptions());
        await db.Database.MigrateAsync();
        return (keeper, db);
    }

    private static async Task<List<string>> ReadAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    [Fact]
    public async Task MigrationCreatesTheTablesOfTheModel()
    {
        var (keeper, db) = await MigrateFreshDatabaseAsync();
        await using var _keeper = keeper;
        await using var _db = db;

        var modelTables = db.Model.GetEntityTypes()
            .Select(type => type.GetTableName()!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        // The migration history and lock tables belong to EF Core, not to the model
        var databaseTables = (await ReadAsync(keeper,
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name"))
            .Where(name => !name.StartsWith("__EFMigrations", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(modelTables, databaseTables);
    }

    [Fact]
    public async Task MigrationCreatesTheColumnsOfTheModel()
    {
        var (keeper, db) = await MigrateFreshDatabaseAsync();
        await using var _keeper = keeper;
        await using var _db = db;

        // A table shared by a hierarchy (transactions) has the columns of every type mapped to it
        var modelColumns = db.Model.GetEntityTypes()
            .GroupBy(type => type.GetTableName()!, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.SelectMany(type => type.GetProperties()).Select(property => property.GetColumnName()).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);

        foreach (var (table, columns) in modelColumns)
        {
            var databaseColumns = await ReadAsync(keeper, $"SELECT name FROM pragma_table_info('{table}')");
            Assert.Equal(columns.OrderBy(name => name, StringComparer.Ordinal), databaseColumns.OrderBy(name => name, StringComparer.Ordinal));
        }
    }

    [Fact]
    public async Task MigratedDatabaseAcceptsTheModelsRecords()
    {
        var (keeper, db) = await MigrateFreshDatabaseAsync();
        await using var _keeper = keeper;
        await using var _db = db;

        db.Entities.Add(new Entity { Name = "Migrated entity" });
        await db.SaveChangesAsync();

        Assert.Equal(1, await db.Entities.CountAsync());
    }
}
