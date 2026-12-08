using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Accounting.Models;
using Accounting.Transactions;

namespace Accounting.Data;

/// <summary>Maps the models onto tables and columns, as the Laravel package's migrations do.</summary>
public static class ModelConfiguration
{
    /// <summary>
    /// Applies the mapping: table names (with the configured prefix), snake_case columns, enum converters, decimal
    /// precision, the transaction discriminator, restrictive deletes and indexes. Call it from
    /// <c>OnModelCreating</c>. <see cref="AccountingDbContext"/> does this for you.
    /// </summary>
    public static void ApplyAccountingModel(this ModelBuilder modelBuilder, AccountingOptions options)
    {
        var prefix = options.TablePrefix;

        modelBuilder.Entity<Entity>().ToTable(prefix + "entities");
        modelBuilder.Entity<Currency>().ToTable(prefix + "currencies");
        modelBuilder.Entity<ExchangeRate>().ToTable(prefix + "exchange_rates");
        modelBuilder.Entity<Category>().ToTable(prefix + "categories");
        modelBuilder.Entity<Account>().ToTable(prefix + "accounts");
        modelBuilder.Entity<Vat>().ToTable(prefix + "vats");
        modelBuilder.Entity<AppliedVat>().ToTable(prefix + "applied_vats");
        modelBuilder.Entity<LineItem>().ToTable(prefix + "line_items");
        modelBuilder.Entity<Ledger>().ToTable(prefix + "ledgers");
        modelBuilder.Entity<Assignment>().ToTable(prefix + "assignments");
        modelBuilder.Entity<Balance>().ToTable(prefix + "balances");
        modelBuilder.Entity<ReportingPeriod>().ToTable(prefix + "reporting_periods");
        modelBuilder.Entity<ClosingRate>().ToTable(prefix + "closing_rates");
        modelBuilder.Entity<ClosingTransaction>().ToTable(prefix + "closing_transactions");
        modelBuilder.Entity<RecycledObject>().ToTable(prefix + "recycled_objects");

        // One table for every transaction type, discriminated by the type code.
        var transactions = modelBuilder.Entity<Transaction>();
        transactions.ToTable(prefix + "transactions");
        transactions.HasDiscriminator<string>("transaction_type")
            .HasValue(typeof(CashSale), TransactionType.CS.ToString())
            .HasValue(typeof(ClientInvoice), TransactionType.IN.ToString())
            .HasValue(typeof(CreditNote), TransactionType.CN.ToString())
            .HasValue(typeof(ClientReceipt), TransactionType.RC.ToString())
            .HasValue(typeof(CashPurchase), TransactionType.CP.ToString())
            .HasValue(typeof(SupplierBill), TransactionType.BL.ToString())
            .HasValue(typeof(DebitNote), TransactionType.DN.ToString())
            .HasValue(typeof(SupplierPayment), TransactionType.PY.ToString())
            .HasValue(typeof(ContraEntry), TransactionType.CE.ToString())
            .HasValue(typeof(JournalEntry), TransactionType.JN.ToString());

        ApplyColumnsAndTypes(modelBuilder, options);
        // Entity and Currency reference each other, and both navigations are singular, so EF would read them as one-to-one
        modelBuilder.Entity<Entity>().HasOne(e => e.Currency).WithMany().HasForeignKey(e => e.CurrencyId).IsRequired(false);
        modelBuilder.Entity<Entity>().HasOne(e => e.Parent).WithMany().HasForeignKey(e => e.ParentId).IsRequired(false);
        modelBuilder.Entity<Currency>().HasOne(c => c.Entity).WithMany().HasForeignKey(c => c.EntityId);

        RestrictDeletes(modelBuilder);
        AddIndexes(modelBuilder);
    }

    private static void ApplyColumnsAndTypes(ModelBuilder modelBuilder, AccountingOptions options)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            // Entity types with only a table name and no keys (none here) are skipped.
            foreach (var property in entityType.GetDeclaredProperties())
            {
                if (property.IsShadowProperty())
                {
                    continue;
                }

                var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                property.SetColumnName(ToSnakeCase(property.Name));

                if (clrType == typeof(decimal))
                {
                    if (property.Name == "Rate" && (entityType.ClrType == typeof(ExchangeRate) || entityType.ClrType == typeof(Ledger)))
                    {
                        property.SetPrecision(9 + options.ForexScale);
                        property.SetScale(options.ForexScale);
                    }
                    else
                    {
                        property.SetPrecision(13);
                        property.SetScale(4);
                    }
                }
                else if (clrType == typeof(AccountType))
                {
                    property.SetValueConverter(new EnumNameConverter<AccountType>(ToUpperSnake));
                }
                else if (clrType == typeof(EntryType))
                {
                    property.SetValueConverter(new EntryTypeConverter());
                }
                else if (clrType == typeof(PeriodStatus))
                {
                    property.SetValueConverter(new EnumNameConverter<PeriodStatus>(ToUpperSnake));
                }
                else if (clrType == typeof(TransactionType))
                {
                    property.SetValueConverter(new EnumNameConverter<TransactionType>(name => name));
                }
            }
        }

        // Column names that do not follow the property name.
        modelBuilder.Entity<Balance>().Property(b => b.BalanceValue).HasColumnName("balance");
    }

    private static void RestrictDeletes(ModelBuilder modelBuilder)
    {
        // The upstream schema has no cascades. Deleting a parent that still has children is an error, not a silent removal.
        // ClientNoAction keeps the database constraint, and leaves tracked children alone: a soft delete (Remove) of a parent
        // with tracked children must not make EF null their required keys, as Restrict does.
        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            foreignKey.DeleteBehavior = DeleteBehavior.ClientNoAction;
        }
    }

    private static void AddIndexes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Ledger>().HasIndex(l => l.TransactionId);
        modelBuilder.Entity<Ledger>().HasIndex(l => new { l.PostAccountId, l.PostingDate });
        modelBuilder.Entity<Assignment>().HasIndex(a => a.TransactionId);
        modelBuilder.Entity<Assignment>().HasIndex(a => new { a.ClearedType, a.ClearedId });
        modelBuilder.Entity<Balance>().HasIndex(b => new { b.AccountId, b.ReportingPeriodId });
        modelBuilder.Entity<Transaction>().HasIndex(t => new { t.EntityId, t.TransactionDate });
        modelBuilder.Entity<LineItem>().HasIndex(l => l.TransactionId);
        modelBuilder.Entity<ReportingPeriod>().HasIndex(p => new { p.EntityId, p.CalendarYear });
    }

    /// <summary>snake_case, as the the Laravel package column names are: <c>PostAccountId</c> becomes <c>post_account_id</c>.</summary>
    public static string ToSnakeCase(string name)
    {
        return Regex.Replace(name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant();
    }

    /// <summary>An enum member name in upper snake case: <c>NonCurrentAsset</c> becomes <c>NON_CURRENT_ASSET</c>.</summary>
    public static string ToUpperSnake(string name) => ToSnakeCase(name).ToUpperInvariant();

    private sealed class EnumNameConverter<TEnum> : ValueConverter<TEnum, string>
        where TEnum : struct, Enum
    {
        public EnumNameConverter(Func<string, string> encode)
            : base(
                value => encode(value.ToString()),
                code => Parse(code, encode))
        {
        }

        private static TEnum Parse(string code, Func<string, string> encode)
        {
            foreach (var name in Enum.GetNames<TEnum>())
            {
                if (string.Equals(encode(name), code, StringComparison.Ordinal))
                {
                    return Enum.Parse<TEnum>(name);
                }
            }

            throw new InvalidOperationException($"'{code}' is not a valid {typeof(TEnum).Name} code.");
        }
    }

    private sealed class EntryTypeConverter : ValueConverter<EntryType, string>
    {
        public EntryTypeConverter()
            : base(
                value => value == EntryType.Debit ? "D" : "C",
                code => code == "D" ? EntryType.Debit : EntryType.Credit)
        {
        }
    }

    /// <summary>Formats a decimal with the four places that amounts are stored with.</summary>
    internal static string FormatAmount(decimal value) => value.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>Formats a timestamp to the second, the precision that is hashed, so that the hash survives a round trip through any database.</summary>
    internal static string FormatTimestamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static string Join(params string?[] parts)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                builder.Append('|');
            }

            builder.Append(parts[i] ?? "");
        }

        return builder.ToString();
    }
}
