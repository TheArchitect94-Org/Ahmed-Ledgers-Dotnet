using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Migrations;
using Ahmed.Ledgers.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Feature;

public class MigrationTests
{
    private static async Task<(SqliteConnection Keeper, LedgerDbContext Db)> MigrateFreshDatabaseAsync()
    {
        var connection = $"Data Source=migrate-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();

        var db = new LedgerDbContext(new DbContextOptionsBuilder().UseSqlite(keeper).Options, new LedgerOptions());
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

        // A table shared by a hierarchy (entries) has the columns of every type mapped to it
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

    [Fact]
    public async Task TombstonesOfTheEntrySubclassesAreRewrittenToTheEntryType()
    {
        var (keeper, db) = await MigrateFreshDatabaseAsync();
        await using var _keeper = keeper;
        await using var _db = db;

        db.Entities.Add(new Entity { Name = "Migrated entity" });
        await db.SaveChangesAsync();
        var entityId = db.Entities.Single().Id;

        var subjectTypes = new[]
        {
            "Accounting.Entries.CashSale",
            "Accounting.Entries.JournalEntry",
            "Accounting.Entries.PurchaseBill",
            "Accounting.Models.Entry",
            "Accounting.Models.Account",
        };
        foreach (var subjectType in subjectTypes)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO accounting_tombstones (subject_id, subject_type, created_at, updated_at, entity_id) VALUES (1, {subjectType}, '2026-12-12 00:00:00', '2026-12-12 00:00:00', {entityId})");
        }

        await db.Database.ExecuteSqlRawAsync(_20261212013739_InitialCreate.EntrySubjectTypeRewrite);

        var names = await db.Tombstones.IgnoreQueryFilters().OrderBy(t => t.Id).Select(t => t.SubjectType).ToListAsync();
        Assert.Equal(
            ["Accounting.Models.Entry", "Accounting.Models.Entry", "Accounting.Models.Entry", "Accounting.Models.Entry", "Accounting.Models.Account"],
            names);
    }
}
