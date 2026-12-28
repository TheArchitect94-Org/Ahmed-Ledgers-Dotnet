using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>Maintenance of tombstone rows.</summary>
public static class Tombstones
{
    private const string EntrySubjectType = "Accounting.Models.Entry";

    private static readonly string[] LegacyEntrySubjectTypes =
    [
        "Accounting.Entries.CashSale",
        "Accounting.Entries.SalesInvoice",
        "Accounting.Entries.CreditNote",
        "Accounting.Entries.SalesReceipt",
        "Accounting.Entries.CashPurchase",
        "Accounting.Entries.PurchaseBill",
        "Accounting.Entries.DebitNote",
        "Accounting.Entries.PurchasePayment",
        "Accounting.Entries.BankTransfer",
        "Accounting.Entries.JournalEntry",
    ];

    /// <summary>Adds the legacy entry subject-type rewrite to a migration using its target model's table and column mappings.</summary>
    public static void RewriteLegacySubjectTypes(MigrationBuilder migrationBuilder, IModel targetModel)
    {
        // Scaffolded migrations identify entities by name, including when their snapshot uses shadow properties.
        var entity = targetModel.FindEntityType(typeof(Tombstone).FullName!)
            ?? throw new InvalidOperationException("The migration does not map the tombstone entity.");
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table)
            ?? throw new InvalidOperationException("The tombstone entity has no table name.");
        var property = entity.GetProperty(nameof(Tombstone.SubjectType));
        var column = property.GetColumnName(table)
            ?? throw new InvalidOperationException("The tombstone subject type has no mapped column.");
        var columnType = property.GetColumnType(table)
            ?? throw new InvalidOperationException("The tombstone subject type has no mapped column type.");

        foreach (var legacy in LegacyEntrySubjectTypes)
        {
            migrationBuilder.UpdateData(table: table.Name, schema: table.Schema,
                keyColumns: [column], keyColumnTypes: [columnType], keyValues: new object[] { legacy },
                columns: [column], columnTypes: [columnType], values: new object[] { EntrySubjectType });
        }
    }

    /// <summary>Sets the subject type of tombstones that name an entry subclass to the entry type, in the table the context maps, and returns the rows changed.</summary>
    public static async Task<int> RewriteLegacySubjectTypesAsync(LedgerDbContext db, CancellationToken ct = default)
    {
        var entityType = db.Model.FindEntityType(typeof(Tombstone))
            ?? throw new InvalidOperationException("The tombstone entity is not part of the model.");
        var table = entityType.GetTableName()
            ?? throw new InvalidOperationException("The tombstone entity has no table name.");
        var column = entityType.FindProperty(nameof(Tombstone.SubjectType))?.GetColumnName()
            ?? throw new InvalidOperationException("The tombstone subject type has no column name.");

        // Only identifiers from the model are interpolated, quoted by the provider. Every value is a parameter.
        var helper = db.GetService<ISqlGenerationHelper>();
        var tableName = helper.DelimitIdentifier(table, entityType.GetSchema());
        var columnName = helper.DelimitIdentifier(column);
        var placeholders = string.Join(", ", LegacyEntrySubjectTypes.Select((_, i) => "{" + (i + 1) + "}"));
        var sql = "UPDATE " + tableName + " SET " + columnName + " = {0} WHERE " + columnName + " IN (" + placeholders + ")";

        var parameters = new List<object> { EntrySubjectType };
        parameters.AddRange(LegacyEntrySubjectTypes);
        return await db.Database.ExecuteSqlRawAsync(sql, parameters, ct);
    }
}
