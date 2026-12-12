using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Accounting.Models;
using Accounting.Entries;

namespace Accounting.Data;

public static class ModelConfiguration
{
    /// <summary>Applies the mapping: table names (with the configured prefix), snake_case columns, enum converters.</summary>
    public static void ApplyAccountingModel(this ModelBuilder modelBuilder, AccountingOptions options)
    {
        var prefix = options.TablePrefix;

        modelBuilder.Entity<Entity>().ToTable(prefix + "entities");
        modelBuilder.Entity<Currency>().ToTable(prefix + "currencies");
        modelBuilder.Entity<ExchangeRate>().ToTable(prefix + "exchange_rates");
        modelBuilder.Entity<Category>().ToTable(prefix + "categories");
        modelBuilder.Entity<CostCentre>().ToTable(prefix + "cost_centres");
        modelBuilder.Entity<Account>().ToTable(prefix + "accounts");
        modelBuilder.Entity<Tax>().ToTable(prefix + "taxes");
        modelBuilder.Entity<AppliedTax>().ToTable(prefix + "applied_taxes");
        modelBuilder.Entity<EntryLine>().ToTable(prefix + "entry_lines");
        modelBuilder.Entity<Posting>().ToTable(prefix + "postings");
        modelBuilder.Entity<Settlement>().ToTable(prefix + "settlements");
        modelBuilder.Entity<Balance>().ToTable(prefix + "balances");
        modelBuilder.Entity<Period>().ToTable(prefix + "periods");
        modelBuilder.Entity<PeriodRate>().ToTable(prefix + "period_rates");
        modelBuilder.Entity<Translation>().ToTable(prefix + "translations");
        modelBuilder.Entity<Tombstone>().ToTable(prefix + "tombstones");
        modelBuilder.Entity<SourceDocument>().ToTable(prefix + "source_documents");
        modelBuilder.Entity<EntryDocument>().ToTable(prefix + "entry_documents");

        // One table for every entry kind, discriminated by the kind code.
        var entries = modelBuilder.Entity<Entry>();
        entries.ToTable(prefix + "entries");
        entries.HasDiscriminator<string>("entry_kind")
            .HasValue(typeof(CashSale), EntryKinds.Code(EntryKind.CashSale))
            .HasValue(typeof(SalesInvoice), EntryKinds.Code(EntryKind.Invoice))
            .HasValue(typeof(CreditNote), EntryKinds.Code(EntryKind.CreditNote))
            .HasValue(typeof(SalesReceipt), EntryKinds.Code(EntryKind.Receipt))
            .HasValue(typeof(CashPurchase), EntryKinds.Code(EntryKind.CashPurchase))
            .HasValue(typeof(PurchaseBill), EntryKinds.Code(EntryKind.Bill))
            .HasValue(typeof(DebitNote), EntryKinds.Code(EntryKind.DebitNote))
            .HasValue(typeof(PurchasePayment), EntryKinds.Code(EntryKind.Payment))
            .HasValue(typeof(BankTransfer), EntryKinds.Code(EntryKind.Contra))
            .HasValue(typeof(JournalEntry), EntryKinds.Code(EntryKind.Journal));

        ApplyColumnsAndTypes(modelBuilder, options);
        // Entity and Currency reference each other, and both navigations are singular, so EF would read them as one-to-one
        modelBuilder.Entity<Entity>().HasOne(e => e.Currency).WithMany().HasForeignKey(e => e.CurrencyId).IsRequired(false);
        modelBuilder.Entity<Entity>().HasOne(e => e.Parent).WithMany(e => e.Daughters).HasForeignKey(e => e.ParentId).IsRequired(false);
        modelBuilder.Entity<Currency>().HasOne(c => c.Entity).WithMany().HasForeignKey(c => c.EntityId);
        modelBuilder.Entity<CostCentre>().HasOne(c => c.ParentCostCentre).WithMany(c => c.ChildCostCentres).HasForeignKey(c => c.ParentCostCentreId).IsRequired(false);
        modelBuilder.Entity<Account>().HasOne(a => a.ParentAccount).WithMany(a => a.ChildAccounts).HasForeignKey(a => a.ParentAccountId).IsRequired(false);
        modelBuilder.Entity<EntryDocument>().HasOne(d => d.Entry).WithMany(e => e.Documents).HasForeignKey(d => d.EntryId);
        modelBuilder.Entity<EntryDocument>().HasOne(d => d.SourceDocument).WithMany().HasForeignKey(d => d.SourceDocumentId);
        modelBuilder.Entity<SourceDocument>().Property(d => d.Location).HasMaxLength(SourceDocument.MaxLocationLength);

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
                    if (property.Name == "Rate" && (entityType.ClrType == typeof(ExchangeRate) || entityType.ClrType == typeof(Posting)))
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
                else if (clrType == typeof(Side))
                {
                    property.SetValueConverter(new SideConverter());
                }
                else if (clrType == typeof(PeriodStatus))
                {
                    property.SetValueConverter(new EnumNameConverter<PeriodStatus>(ToUpperSnake));
                }
                else if (clrType == typeof(EntryKind))
                {
                    property.SetValueConverter(new EntryKindConverter());
                }
                else if (clrType == typeof(DocumentKind))
                {
                    property.SetValueConverter(new EnumNameConverter<DocumentKind>(ToUpperSnake));
                }
            }
        }

        // Column names that do not follow the property name.
        modelBuilder.Entity<Balance>().Property(b => b.BalanceValue).HasColumnName("balance");
    }

    private static void RestrictDeletes(ModelBuilder modelBuilder)
    {
        foreach (var foreignKey in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            foreignKey.DeleteBehavior = DeleteBehavior.ClientNoAction;
        }
    }

    private static void AddIndexes(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Posting>().HasIndex(l => l.EntryId);
        modelBuilder.Entity<Posting>().HasIndex(l => new { l.PostAccountId, l.PostingDate });
        modelBuilder.Entity<Settlement>().HasIndex(a => a.EntryId);
        modelBuilder.Entity<Settlement>().HasIndex(a => new { a.TargetType, a.TargetId });
        modelBuilder.Entity<Balance>().HasIndex(b => new { b.AccountId, b.PeriodId });
        modelBuilder.Entity<Entry>().HasIndex(t => new { t.EntityId, t.EntryDate });
        modelBuilder.Entity<EntryLine>().HasIndex(l => l.EntryId);
        modelBuilder.Entity<Period>().HasIndex(p => new { p.EntityId, p.CalendarYear });
        // A removed link is soft deleted, so the index only covers live links and a document can be linked again.
        modelBuilder.Entity<EntryDocument>().HasIndex(d => new { d.EntryId, d.SourceDocumentId }).IsUnique().HasFilter("deleted_at IS NULL");
    }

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

    private sealed class EntryKindConverter : ValueConverter<EntryKind, string>
    {
        public EntryKindConverter()
            : base(
                value => EntryKinds.Code(value),
                code => EntryKinds.FromCode(code))
        {
        }
    }

    private sealed class SideConverter : ValueConverter<Side, string>
    {
        public SideConverter()
            : base(
                value => value == Side.Debit ? "D" : "C",
                code => code == "D" ? Side.Debit : Side.Credit)
        {
        }
    }

    internal static string FormatTimestamp(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
