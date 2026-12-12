using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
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
