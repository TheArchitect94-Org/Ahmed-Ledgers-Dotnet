using System;
using Ahmed.Ledgers.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

#nullable disable

namespace Ahmed.Ledgers.Migrations;

[DbContext(typeof(LedgerDbContext))]
partial class LedgerDbContextModelSnapshot : ModelSnapshot
{
    // If you encounter a merge conflict in the line below, it means you need to
    // discard one of the migration branches and recreate its migrations on top of
    // the other branch. See https://aka.ms/efcore-docs-migrations-conflicts for more info.
    public override string LastMigrationId => "20261212151614_InitialCreate";

    protected override void BuildModel(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
        modelBuilder.HasAnnotation("ProductVersion", "11.0.0");

        modelBuilder.Entity("Ahmed.Ledgers.Models.Account", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<string>("AccountType")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("account_type");

                b.Property<long?>("CategoryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("category_id");

                b.Property<int>("Code")
                    .HasColumnType("INTEGER")
                    .HasColumnName("code");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<string>("Description")
                    .HasColumnType("TEXT")
                    .HasColumnName("description");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<long?>("ParentAccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("parent_account_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("CategoryId");

                b.HasIndex("CurrencyId");

                b.HasIndex("EntityId");

                b.HasIndex("ParentAccountId");

                b.ToTable("accounting_accounts");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.AppliedTax", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<decimal>("Amount")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("amount");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("LineId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("line_id");

                b.Property<long>("TaxId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("tax_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("LineId");

                b.HasIndex("TaxId");

                b.ToTable("accounting_applied_taxes");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Balance", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<long>("AccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("account_id");

                b.Property<string>("BalanceType")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("balance_type");

                b.Property<decimal>("BalanceValue")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("balance");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<DateTime>("EntryDate")
                    .HasColumnType("TEXT")
                    .HasColumnName("entry_date");

                b.Property<string>("EntryKind")
                    .IsRequired()
                    .HasMaxLength(5)
                    .HasColumnType("TEXT")
                    .HasColumnName("entry_kind");

                b.Property<long>("ExchangeRateId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("exchange_rate_id");

                b.Property<string>("Number")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("number");

                b.Property<long>("PeriodId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("period_id");

                b.Property<string>("Reference")
                    .HasColumnType("TEXT")
                    .HasColumnName("reference");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("CurrencyId");

                b.HasIndex("EntityId");

                b.HasIndex("ExchangeRateId");

                b.HasIndex("PeriodId");

                b.HasIndex("AccountId", "PeriodId");

                b.ToTable("accounting_balances");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Category", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<string>("CategoryType")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("category_type");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.ToTable("accounting_categories");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.CostCentre", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<string>("Code")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("code");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<bool>("IsActive")
                    .HasColumnType("INTEGER")
                    .HasColumnName("is_active");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<long?>("ParentCostCentreId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("parent_cost_centre_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.HasIndex("ParentCostCentreId");

                b.ToTable("accounting_cost_centres");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Currency", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<string>("CurrencyCode")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("currency_code");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.ToTable("accounting_currencies");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entity", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long?>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<string>("Locale")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("locale");

                b.Property<bool>("MidYearBalances")
                    .HasColumnType("INTEGER")
                    .HasColumnName("mid_year_balances");

                b.Property<bool>("MultiCurrency")
                    .HasColumnType("INTEGER")
                    .HasColumnName("multi_currency");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<long?>("ParentId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("parent_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.Property<int>("YearStart")
                    .HasColumnType("INTEGER")
                    .HasColumnName("year_start");

                b.HasKey("Id");

                b.HasIndex("CurrencyId");

                b.HasIndex("ParentId");

                b.ToTable("accounting_entities");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entry", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<long>("AccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("account_id");

                b.Property<bool>("Compound")
                    .HasColumnType("INTEGER")
                    .HasColumnName("compound");

                b.Property<long?>("CostCentreId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("cost_centre_id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<bool>("Credited")
                    .HasColumnType("INTEGER")
                    .HasColumnName("credited");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<DateTime>("EntryDate")
                    .HasColumnType("TEXT")
                    .HasColumnName("entry_date");

                b.Property<string>("EntryKind")
                    .IsRequired()
                    .HasMaxLength(5)
                    .HasColumnType("TEXT")
                    .HasColumnName("entry_kind");

                b.Property<long>("ExchangeRateId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("exchange_rate_id");

                b.Property<decimal>("MainAccountAmount")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("main_account_amount");

                b.Property<string>("Narration")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("narration");

                b.Property<string>("Number")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("number");

                b.Property<long?>("PartyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("party_id");

                b.Property<string>("Reference")
                    .HasColumnType("TEXT")
                    .HasColumnName("reference");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("AccountId");

                b.HasIndex("CostCentreId");

                b.HasIndex("CurrencyId");

                b.HasIndex("ExchangeRateId");

                b.HasIndex("PartyId");

                b.HasIndex("EntityId", "EntryDate");

                b.ToTable("accounting_entries");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.EntryDocument", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("AttachedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("attached_at");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("EntryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entry_id");

                b.Property<long>("SourceDocumentId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("source_document_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.HasIndex("SourceDocumentId");

                b.HasIndex("EntryId", "SourceDocumentId")
                    .IsUnique()
                    .HasFilter("deleted_at IS NULL");

                b.ToTable("accounting_entry_documents");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.EntryLine", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<long>("AccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("account_id");

                b.Property<decimal>("Amount")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("amount");

                b.Property<bool>("CompoundTax")
                    .HasColumnType("INTEGER")
                    .HasColumnName("compound_tax");

                b.Property<long?>("CostCentreId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("cost_centre_id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<bool>("Credited")
                    .HasColumnType("INTEGER")
                    .HasColumnName("credited");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long?>("EntryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entry_id");

                b.Property<string>("Narration")
                    .HasColumnType("TEXT")
                    .HasColumnName("narration");

                b.Property<decimal>("Quantity")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("quantity");

                b.Property<bool>("TaxInclusive")
                    .HasColumnType("INTEGER")
                    .HasColumnName("tax_inclusive");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("AccountId");

                b.HasIndex("CostCentreId");

                b.HasIndex("EntityId");

                b.HasIndex("EntryId");

                b.ToTable("accounting_entry_lines");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.ExchangeRate", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<decimal>("Rate")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("rate");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.Property<DateTime>("ValidFrom")
                    .HasColumnType("TEXT")
                    .HasColumnName("valid_from");

                b.Property<DateTime?>("ValidTo")
                    .HasColumnType("TEXT")
                    .HasColumnName("valid_to");

                b.HasKey("Id");

                b.HasIndex("CurrencyId");

                b.HasIndex("EntityId");

                b.ToTable("accounting_exchange_rates");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Party", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<string>("Code")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("code");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<string>("Email")
                    .HasColumnType("TEXT")
                    .HasColumnName("email");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<bool>("IsActive")
                    .HasColumnType("INTEGER")
                    .HasColumnName("is_active");

                b.Property<string>("Kind")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("kind");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<string>("Phone")
                    .HasColumnType("TEXT")
                    .HasColumnName("phone");

                b.Property<string>("TaxNumber")
                    .HasColumnType("TEXT")
                    .HasColumnName("tax_number");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.ToTable("accounting_parties");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Period", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<int>("CalendarYear")
                    .HasColumnType("INTEGER")
                    .HasColumnName("calendar_year");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<int>("PeriodCount")
                    .HasColumnType("INTEGER")
                    .HasColumnName("period_count");

                b.Property<string>("Status")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("status");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId", "CalendarYear");

                b.ToTable("accounting_periods");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.PeriodRate", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("ExchangeRateId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("exchange_rate_id");

                b.Property<long>("PeriodId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("period_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.HasIndex("ExchangeRateId");

                b.HasIndex("PeriodId");

                b.ToTable("accounting_period_rates");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Posting", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<decimal>("Amount")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("amount");

                b.Property<long?>("CostCentreId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("cost_centre_id");

                b.Property<long>("CounterAccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("counter_account_id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("EntryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entry_id");

                b.Property<string>("Hash")
                    .HasColumnType("TEXT")
                    .HasColumnName("hash");

                b.Property<long?>("LineId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("line_id");

                b.Property<long?>("PartyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("party_id");

                b.Property<long>("PostAccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("post_account_id");

                b.Property<DateTime>("PostingDate")
                    .HasColumnType("TEXT")
                    .HasColumnName("posting_date");

                b.Property<decimal>("Rate")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("rate");

                b.Property<string>("Side")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("side");

                b.Property<long?>("TaxId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("tax_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("CostCentreId");

                b.HasIndex("CounterAccountId");

                b.HasIndex("CurrencyId");

                b.HasIndex("EntityId");

                b.HasIndex("EntryId");

                b.HasIndex("LineId");

                b.HasIndex("PartyId");

                b.HasIndex("TaxId");

                b.HasIndex("PostAccountId", "PostingDate");

                b.ToTable("accounting_postings");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Settlement", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<decimal>("Amount")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("amount");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("EntryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entry_id");

                b.Property<long?>("ForexAccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("forex_account_id");

                b.Property<DateTime>("SettlementDate")
                    .HasColumnType("TEXT")
                    .HasColumnName("settlement_date");

                b.Property<long>("TargetId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("target_id");

                b.Property<string>("TargetType")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("target_type");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.HasIndex("EntryId");

                b.HasIndex("ForexAccountId");

                b.HasIndex("TargetType", "TargetId");

                b.ToTable("accounting_settlements");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.SourceDocument", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<string>("ContentHash")
                    .HasColumnType("TEXT")
                    .HasColumnName("content_hash");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<DateTime>("DocumentDate")
                    .HasColumnType("TEXT")
                    .HasColumnName("document_date");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<string>("Kind")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("kind");

                b.Property<string>("Location")
                    .IsRequired()
                    .HasMaxLength(2048)
                    .HasColumnType("TEXT")
                    .HasColumnName("location");

                b.Property<string>("Notes")
                    .HasColumnType("TEXT")
                    .HasColumnName("notes");

                b.Property<string>("Number")
                    .HasColumnType("TEXT")
                    .HasColumnName("number");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.ToTable("accounting_source_documents");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Tax", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<long?>("AccountId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("account_id");

                b.Property<string>("Code")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("code");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<string>("Name")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("name");

                b.Property<decimal>("Rate")
                    .HasPrecision(13, 4)
                    .HasColumnType("TEXT")
                    .HasColumnName("rate");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("AccountId");

                b.HasIndex("EntityId");

                b.ToTable("accounting_taxes");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Tombstone", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("SubjectId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("subject_id");

                b.Property<string>("SubjectType")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("subject_type");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.Property<string>("UserId")
                    .HasColumnType("TEXT")
                    .HasColumnName("user_id");

                b.HasKey("Id");

                b.HasIndex("EntityId");

                b.ToTable("accounting_tombstones");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Translation", b =>
            {
                b.Property<long>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("INTEGER")
                    .HasColumnName("id");

                b.Property<DateTime>("CreatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("created_at");

                b.Property<long>("CurrencyId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("currency_id");

                b.Property<DateTime?>("DeletedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("deleted_at");

                b.Property<DateTime?>("DestroyedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("destroyed_at");

                b.Property<long>("EntityId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entity_id");

                b.Property<long>("EntryId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("entry_id");

                b.Property<long>("PeriodId")
                    .HasColumnType("INTEGER")
                    .HasColumnName("period_id");

                b.Property<DateTime>("UpdatedAt")
                    .HasColumnType("TEXT")
                    .HasColumnName("updated_at");

                b.HasKey("Id");

                b.HasIndex("CurrencyId");

                b.HasIndex("EntityId");

                b.HasIndex("EntryId");

                b.HasIndex("PeriodId");

                b.ToTable("accounting_translations");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Account", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Category", "Category")
                    .WithMany("Accounts")
                    .HasForeignKey("CategoryId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Account", "ParentAccount")
                    .WithMany("ChildAccounts")
                    .HasForeignKey("ParentAccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Category");

                b.Navigation("Currency");

                b.Navigation("Entity");

                b.Navigation("ParentAccount");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.AppliedTax", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.EntryLine", "Line")
                    .WithMany("AppliedTaxes")
                    .HasForeignKey("LineId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Tax", "Tax")
                    .WithMany()
                    .HasForeignKey("TaxId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Line");

                b.Navigation("Tax");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Balance", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Account", "Account")
                    .WithMany("Balances")
                    .HasForeignKey("AccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.ExchangeRate", "ExchangeRate")
                    .WithMany()
                    .HasForeignKey("ExchangeRateId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Period", "Period")
                    .WithMany()
                    .HasForeignKey("PeriodId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Account");

                b.Navigation("Currency");

                b.Navigation("Entity");

                b.Navigation("ExchangeRate");

                b.Navigation("Period");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Category", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.CostCentre", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.CostCentre", "ParentCostCentre")
                    .WithMany("ChildCostCentres")
                    .HasForeignKey("ParentCostCentreId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Entity");

                b.Navigation("ParentCostCentre");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Currency", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entity", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Parent")
                    .WithMany("Daughters")
                    .HasForeignKey("ParentId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Currency");

                b.Navigation("Parent");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entry", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Account", "Account")
                    .WithMany()
                    .HasForeignKey("AccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.CostCentre", "CostCentre")
                    .WithMany()
                    .HasForeignKey("CostCentreId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.ExchangeRate", "ExchangeRate")
                    .WithMany()
                    .HasForeignKey("ExchangeRateId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Party", "Party")
                    .WithMany()
                    .HasForeignKey("PartyId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Account");

                b.Navigation("CostCentre");

                b.Navigation("Currency");

                b.Navigation("Entity");

                b.Navigation("ExchangeRate");

                b.Navigation("Party");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.EntryDocument", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entry", "Entry")
                    .WithMany("Documents")
                    .HasForeignKey("EntryId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.SourceDocument", "SourceDocument")
                    .WithMany()
                    .HasForeignKey("SourceDocumentId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");

                b.Navigation("Entry");

                b.Navigation("SourceDocument");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.EntryLine", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Account", "Account")
                    .WithMany()
                    .HasForeignKey("AccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.CostCentre", "CostCentre")
                    .WithMany()
                    .HasForeignKey("CostCentreId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entry", "Entry")
                    .WithMany("Lines")
                    .HasForeignKey("EntryId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Account");

                b.Navigation("CostCentre");

                b.Navigation("Entity");

                b.Navigation("Entry");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.ExchangeRate", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany("ExchangeRates")
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Currency");

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Party", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Period", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.PeriodRate", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.ExchangeRate", "ExchangeRate")
                    .WithMany()
                    .HasForeignKey("ExchangeRateId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Period", "Period")
                    .WithMany("PeriodRates")
                    .HasForeignKey("PeriodId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");

                b.Navigation("ExchangeRate");

                b.Navigation("Period");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Posting", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.CostCentre", "CostCentre")
                    .WithMany()
                    .HasForeignKey("CostCentreId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Account", "CounterAccount")
                    .WithMany()
                    .HasForeignKey("CounterAccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entry", "Entry")
                    .WithMany("Postings")
                    .HasForeignKey("EntryId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.EntryLine", "Line")
                    .WithMany("Postings")
                    .HasForeignKey("LineId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Party", "Party")
                    .WithMany()
                    .HasForeignKey("PartyId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Account", "PostAccount")
                    .WithMany()
                    .HasForeignKey("PostAccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Tax", "Tax")
                    .WithMany()
                    .HasForeignKey("TaxId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("CostCentre");

                b.Navigation("CounterAccount");

                b.Navigation("Currency");

                b.Navigation("Entity");

                b.Navigation("Entry");

                b.Navigation("Line");

                b.Navigation("Party");

                b.Navigation("PostAccount");

                b.Navigation("Tax");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Settlement", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entry", "Entry")
                    .WithMany("Settlements")
                    .HasForeignKey("EntryId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Account", "ForexAccount")
                    .WithMany()
                    .HasForeignKey("ForexAccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.Navigation("Entity");

                b.Navigation("Entry");

                b.Navigation("ForexAccount");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.SourceDocument", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Tax", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Account", "Account")
                    .WithMany()
                    .HasForeignKey("AccountId")
                    .OnDelete(DeleteBehavior.ClientNoAction);

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Account");

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Tombstone", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Entity");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Translation", b =>
            {
                b.HasOne("Ahmed.Ledgers.Models.Currency", "Currency")
                    .WithMany()
                    .HasForeignKey("CurrencyId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entity", "Entity")
                    .WithMany()
                    .HasForeignKey("EntityId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Entry", "Entry")
                    .WithMany()
                    .HasForeignKey("EntryId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.HasOne("Ahmed.Ledgers.Models.Period", "Period")
                    .WithMany("Translations")
                    .HasForeignKey("PeriodId")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();

                b.Navigation("Currency");

                b.Navigation("Entity");

                b.Navigation("Entry");

                b.Navigation("Period");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Account", b =>
            {
                b.Navigation("Balances");

                b.Navigation("ChildAccounts");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Category", b =>
            {
                b.Navigation("Accounts");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.CostCentre", b =>
            {
                b.Navigation("ChildCostCentres");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Currency", b =>
            {
                b.Navigation("ExchangeRates");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entity", b =>
            {
                b.Navigation("Daughters");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Entry", b =>
            {
                b.Navigation("Documents");

                b.Navigation("Lines");

                b.Navigation("Postings");

                b.Navigation("Settlements");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.EntryLine", b =>
            {
                b.Navigation("AppliedTaxes");

                b.Navigation("Postings");
            });

        modelBuilder.Entity("Ahmed.Ledgers.Models.Period", b =>
            {
                b.Navigation("PeriodRates");

                b.Navigation("Translations");
            });
#pragma warning restore 612, 618
    }
}
