using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ahmed.Ledgers.Migrations;

public partial class _20261212013739_InitialCreate : Migration
{
    /// <summary>Sets the subject type of tombstones that name an entry subclass to the entry type.</summary>
    internal const string EntrySubjectTypeRewrite =
        "UPDATE accounting_tombstones SET subject_type = 'Accounting.Models.Entry' WHERE subject_type IN ('Accounting.Entries.CashSale', 'Accounting.Entries.SalesInvoice', 'Accounting.Entries.CreditNote', 'Accounting.Entries.SalesReceipt', 'Accounting.Entries.CashPurchase', 'Accounting.Entries.PurchaseBill', 'Accounting.Entries.DebitNote', 'Accounting.Entries.PurchasePayment', 'Accounting.Entries.BankTransfer', 'Accounting.Entries.JournalEntry')";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "accounting_accounts",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", nullable: false),
                description = table.Column<string>(type: "TEXT", nullable: true),
                account_type = table.Column<string>(type: "TEXT", nullable: false),
                code = table.Column<int>(type: "INTEGER", nullable: false),
                category_id = table.Column<long>(type: "INTEGER", nullable: true),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                parent_account_id = table.Column<long>(type: "INTEGER", nullable: true),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_accounts", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_accounts_accounting_accounts_parent_account_id",
                    column: x => x.parent_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_applied_taxes",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                tax_id = table.Column<long>(type: "INTEGER", nullable: false),
                line_id = table.Column<long>(type: "INTEGER", nullable: false),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_applied_taxes", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_balances",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                account_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                exchange_rate_id = table.Column<long>(type: "INTEGER", nullable: false),
                period_id = table.Column<long>(type: "INTEGER", nullable: false),
                number = table.Column<string>(type: "TEXT", nullable: false),
                reference = table.Column<string>(type: "TEXT", nullable: true),
                entry_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                entry_kind = table.Column<string>(type: "TEXT", maxLength: 5, nullable: false),
                balance_type = table.Column<string>(type: "TEXT", nullable: false),
                balance = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_balances", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_balances_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_categories",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", nullable: false),
                category_type = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_categories", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_cost_centres",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                code = table.Column<string>(type: "TEXT", nullable: false),
                name = table.Column<string>(type: "TEXT", nullable: false),
                is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                parent_cost_centre_id = table.Column<long>(type: "INTEGER", nullable: true),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_cost_centres", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_cost_centres_accounting_cost_centres_parent_cost_centre_id",
                    column: x => x.parent_cost_centre_id,
                    principalTable: "accounting_cost_centres",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_currencies",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", nullable: false),
                currency_code = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_currencies", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_entities",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: true),
                parent_id = table.Column<long>(type: "INTEGER", nullable: true),
                year_start = table.Column<int>(type: "INTEGER", nullable: false),
                multi_currency = table.Column<bool>(type: "INTEGER", nullable: false),
                mid_year_balances = table.Column<bool>(type: "INTEGER", nullable: false),
                locale = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_entities", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_entities_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entities_accounting_entities_parent_id",
                    column: x => x.parent_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_exchange_rates",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                valid_from = table.Column<DateTime>(type: "TEXT", nullable: false),
                valid_to = table.Column<DateTime>(type: "TEXT", nullable: true),
                rate = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_exchange_rates", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_exchange_rates_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_exchange_rates_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_parties",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                code = table.Column<string>(type: "TEXT", nullable: false),
                name = table.Column<string>(type: "TEXT", nullable: false),
                kind = table.Column<string>(type: "TEXT", nullable: false),
                tax_number = table.Column<string>(type: "TEXT", nullable: true),
                email = table.Column<string>(type: "TEXT", nullable: true),
                phone = table.Column<string>(type: "TEXT", nullable: true),
                is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_parties", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_parties_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_periods",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                period_count = table.Column<int>(type: "INTEGER", nullable: false),
                calendar_year = table.Column<int>(type: "INTEGER", nullable: false),
                status = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_periods", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_periods_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_source_documents",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                kind = table.Column<string>(type: "TEXT", nullable: false),
                number = table.Column<string>(type: "TEXT", nullable: true),
                document_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                location = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                content_hash = table.Column<string>(type: "TEXT", nullable: true),
                notes = table.Column<string>(type: "TEXT", nullable: true),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_source_documents", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_source_documents_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_taxes",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                name = table.Column<string>(type: "TEXT", nullable: false),
                code = table.Column<string>(type: "TEXT", nullable: false),
                rate = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                account_id = table.Column<long>(type: "INTEGER", nullable: true),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_taxes", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_taxes_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_taxes_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_tombstones",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                user_id = table.Column<string>(type: "TEXT", nullable: true),
                subject_id = table.Column<long>(type: "INTEGER", nullable: false),
                subject_type = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_tombstones", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_tombstones_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_entries",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                account_id = table.Column<long>(type: "INTEGER", nullable: false),
                cost_centre_id = table.Column<long>(type: "INTEGER", nullable: true),
                party_id = table.Column<long>(type: "INTEGER", nullable: true),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                exchange_rate_id = table.Column<long>(type: "INTEGER", nullable: false),
                entry_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                number = table.Column<string>(type: "TEXT", nullable: false),
                reference = table.Column<string>(type: "TEXT", nullable: true),
                narration = table.Column<string>(type: "TEXT", nullable: false),
                credited = table.Column<bool>(type: "INTEGER", nullable: false),
                compound = table.Column<bool>(type: "INTEGER", nullable: false),
                main_account_amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                entry_kind = table.Column<string>(type: "TEXT", maxLength: 5, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_entries", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_cost_centres_cost_centre_id",
                    column: x => x.cost_centre_id,
                    principalTable: "accounting_cost_centres",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_exchange_rates_exchange_rate_id",
                    column: x => x.exchange_rate_id,
                    principalTable: "accounting_exchange_rates",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entries_accounting_parties_party_id",
                    column: x => x.party_id,
                    principalTable: "accounting_parties",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_period_rates",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                period_id = table.Column<long>(type: "INTEGER", nullable: false),
                exchange_rate_id = table.Column<long>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_period_rates", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_period_rates_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_period_rates_accounting_exchange_rates_exchange_rate_id",
                    column: x => x.exchange_rate_id,
                    principalTable: "accounting_exchange_rates",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_period_rates_accounting_periods_period_id",
                    column: x => x.period_id,
                    principalTable: "accounting_periods",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_entry_documents",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                entry_id = table.Column<long>(type: "INTEGER", nullable: false),
                source_document_id = table.Column<long>(type: "INTEGER", nullable: false),
                attached_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_entry_documents", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_entry_documents_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entry_documents_accounting_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "accounting_entries",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entry_documents_accounting_source_documents_source_document_id",
                    column: x => x.source_document_id,
                    principalTable: "accounting_source_documents",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_entry_lines",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                account_id = table.Column<long>(type: "INTEGER", nullable: false),
                entry_id = table.Column<long>(type: "INTEGER", nullable: true),
                cost_centre_id = table.Column<long>(type: "INTEGER", nullable: true),
                narration = table.Column<string>(type: "TEXT", nullable: true),
                quantity = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                tax_inclusive = table.Column<bool>(type: "INTEGER", nullable: false),
                credited = table.Column<bool>(type: "INTEGER", nullable: false),
                compound_tax = table.Column<bool>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_entry_lines", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_entry_lines_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entry_lines_accounting_cost_centres_cost_centre_id",
                    column: x => x.cost_centre_id,
                    principalTable: "accounting_cost_centres",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entry_lines_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_entry_lines_accounting_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "accounting_entries",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_settlements",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                entry_id = table.Column<long>(type: "INTEGER", nullable: false),
                target_id = table.Column<long>(type: "INTEGER", nullable: false),
                target_type = table.Column<string>(type: "TEXT", nullable: false),
                settlement_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                forex_account_id = table.Column<long>(type: "INTEGER", nullable: true),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_settlements", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_settlements_accounting_accounts_forex_account_id",
                    column: x => x.forex_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_settlements_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_settlements_accounting_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "accounting_entries",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_translations",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                period_id = table.Column<long>(type: "INTEGER", nullable: false),
                entry_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_translations", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_translations_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_translations_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_translations_accounting_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "accounting_entries",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_translations_accounting_periods_period_id",
                    column: x => x.period_id,
                    principalTable: "accounting_periods",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_postings",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                entry_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                posting_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                line_id = table.Column<long>(type: "INTEGER", nullable: true),
                tax_id = table.Column<long>(type: "INTEGER", nullable: true),
                cost_centre_id = table.Column<long>(type: "INTEGER", nullable: true),
                party_id = table.Column<long>(type: "INTEGER", nullable: true),
                post_account_id = table.Column<long>(type: "INTEGER", nullable: false),
                counter_account_id = table.Column<long>(type: "INTEGER", nullable: false),
                side = table.Column<string>(type: "TEXT", nullable: false),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                rate = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                hash = table.Column<string>(type: "TEXT", nullable: true),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_postings", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_accounts_counter_account_id",
                    column: x => x.counter_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_accounts_post_account_id",
                    column: x => x.post_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_cost_centres_cost_centre_id",
                    column: x => x.cost_centre_id,
                    principalTable: "accounting_cost_centres",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_entries_entry_id",
                    column: x => x.entry_id,
                    principalTable: "accounting_entries",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_entry_lines_line_id",
                    column: x => x.line_id,
                    principalTable: "accounting_entry_lines",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_parties_party_id",
                    column: x => x.party_id,
                    principalTable: "accounting_parties",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_postings_accounting_taxes_tax_id",
                    column: x => x.tax_id,
                    principalTable: "accounting_taxes",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_accounts_category_id",
            table: "accounting_accounts",
            column: "category_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_accounts_currency_id",
            table: "accounting_accounts",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_accounts_entity_id",
            table: "accounting_accounts",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_accounts_parent_account_id",
            table: "accounting_accounts",
            column: "parent_account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_applied_taxes_line_id",
            table: "accounting_applied_taxes",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_applied_taxes_tax_id",
            table: "accounting_applied_taxes",
            column: "tax_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_account_id_period_id",
            table: "accounting_balances",
            columns: new[] { "account_id", "period_id" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_currency_id",
            table: "accounting_balances",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_entity_id",
            table: "accounting_balances",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_exchange_rate_id",
            table: "accounting_balances",
            column: "exchange_rate_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_period_id",
            table: "accounting_balances",
            column: "period_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_categories_entity_id",
            table: "accounting_categories",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_cost_centres_entity_id",
            table: "accounting_cost_centres",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_cost_centres_parent_cost_centre_id",
            table: "accounting_cost_centres",
            column: "parent_cost_centre_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_currencies_entity_id",
            table: "accounting_currencies",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entities_currency_id",
            table: "accounting_entities",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entities_parent_id",
            table: "accounting_entities",
            column: "parent_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_account_id",
            table: "accounting_entries",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_cost_centre_id",
            table: "accounting_entries",
            column: "cost_centre_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_currency_id",
            table: "accounting_entries",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_entity_id_entry_date",
            table: "accounting_entries",
            columns: new[] { "entity_id", "entry_date" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_exchange_rate_id",
            table: "accounting_entries",
            column: "exchange_rate_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entries_party_id",
            table: "accounting_entries",
            column: "party_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_documents_entity_id",
            table: "accounting_entry_documents",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_documents_entry_id_source_document_id",
            table: "accounting_entry_documents",
            columns: new[] { "entry_id", "source_document_id" },
            unique: true,
            filter: "deleted_at IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_documents_source_document_id",
            table: "accounting_entry_documents",
            column: "source_document_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_lines_account_id",
            table: "accounting_entry_lines",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_lines_cost_centre_id",
            table: "accounting_entry_lines",
            column: "cost_centre_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_lines_entity_id",
            table: "accounting_entry_lines",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_entry_lines_entry_id",
            table: "accounting_entry_lines",
            column: "entry_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_exchange_rates_currency_id",
            table: "accounting_exchange_rates",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_exchange_rates_entity_id",
            table: "accounting_exchange_rates",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_parties_entity_id",
            table: "accounting_parties",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_period_rates_entity_id",
            table: "accounting_period_rates",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_period_rates_exchange_rate_id",
            table: "accounting_period_rates",
            column: "exchange_rate_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_period_rates_period_id",
            table: "accounting_period_rates",
            column: "period_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_periods_entity_id_calendar_year",
            table: "accounting_periods",
            columns: new[] { "entity_id", "calendar_year" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_cost_centre_id",
            table: "accounting_postings",
            column: "cost_centre_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_counter_account_id",
            table: "accounting_postings",
            column: "counter_account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_currency_id",
            table: "accounting_postings",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_entity_id",
            table: "accounting_postings",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_entry_id",
            table: "accounting_postings",
            column: "entry_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_line_id",
            table: "accounting_postings",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_party_id",
            table: "accounting_postings",
            column: "party_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_post_account_id_posting_date",
            table: "accounting_postings",
            columns: new[] { "post_account_id", "posting_date" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_postings_tax_id",
            table: "accounting_postings",
            column: "tax_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_settlements_entity_id",
            table: "accounting_settlements",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_settlements_entry_id",
            table: "accounting_settlements",
            column: "entry_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_settlements_forex_account_id",
            table: "accounting_settlements",
            column: "forex_account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_settlements_target_type_target_id",
            table: "accounting_settlements",
            columns: new[] { "target_type", "target_id" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_source_documents_entity_id",
            table: "accounting_source_documents",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_taxes_account_id",
            table: "accounting_taxes",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_taxes_entity_id",
            table: "accounting_taxes",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_tombstones_entity_id",
            table: "accounting_tombstones",
            column: "entity_id");

        migrationBuilder.Sql(EntrySubjectTypeRewrite);

        migrationBuilder.CreateIndex(
            name: "IX_accounting_translations_currency_id",
            table: "accounting_translations",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_translations_entity_id",
            table: "accounting_translations",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_translations_entry_id",
            table: "accounting_translations",
            column: "entry_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_translations_period_id",
            table: "accounting_translations",
            column: "period_id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_accounts_accounting_categories_category_id",
            table: "accounting_accounts",
            column: "category_id",
            principalTable: "accounting_categories",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_accounts_accounting_currencies_currency_id",
            table: "accounting_accounts",
            column: "currency_id",
            principalTable: "accounting_currencies",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_accounts_accounting_entities_entity_id",
            table: "accounting_accounts",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_applied_taxes_accounting_entry_lines_line_id",
            table: "accounting_applied_taxes",
            column: "line_id",
            principalTable: "accounting_entry_lines",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_applied_taxes_accounting_taxes_tax_id",
            table: "accounting_applied_taxes",
            column: "tax_id",
            principalTable: "accounting_taxes",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_balances_accounting_currencies_currency_id",
            table: "accounting_balances",
            column: "currency_id",
            principalTable: "accounting_currencies",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_balances_accounting_entities_entity_id",
            table: "accounting_balances",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_balances_accounting_exchange_rates_exchange_rate_id",
            table: "accounting_balances",
            column: "exchange_rate_id",
            principalTable: "accounting_exchange_rates",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_balances_accounting_periods_period_id",
            table: "accounting_balances",
            column: "period_id",
            principalTable: "accounting_periods",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_categories_accounting_entities_entity_id",
            table: "accounting_categories",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_cost_centres_accounting_entities_entity_id",
            table: "accounting_cost_centres",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_currencies_accounting_entities_entity_id",
            table: "accounting_currencies",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_accounting_entities_accounting_currencies_currency_id",
            table: "accounting_entities");

        migrationBuilder.DropTable(
            name: "accounting_applied_taxes");

        migrationBuilder.DropTable(
            name: "accounting_balances");

        migrationBuilder.DropTable(
            name: "accounting_entry_documents");

        migrationBuilder.DropTable(
            name: "accounting_period_rates");

        migrationBuilder.DropTable(
            name: "accounting_postings");

        migrationBuilder.DropTable(
            name: "accounting_settlements");

        migrationBuilder.DropTable(
            name: "accounting_tombstones");

        migrationBuilder.DropTable(
            name: "accounting_translations");

        migrationBuilder.DropTable(
            name: "accounting_source_documents");

        migrationBuilder.DropTable(
            name: "accounting_entry_lines");

        migrationBuilder.DropTable(
            name: "accounting_taxes");

        migrationBuilder.DropTable(
            name: "accounting_periods");

        migrationBuilder.DropTable(
            name: "accounting_entries");

        migrationBuilder.DropTable(
            name: "accounting_accounts");

        migrationBuilder.DropTable(
            name: "accounting_cost_centres");

        migrationBuilder.DropTable(
            name: "accounting_exchange_rates");

        migrationBuilder.DropTable(
            name: "accounting_parties");

        migrationBuilder.DropTable(
            name: "accounting_categories");

        migrationBuilder.DropTable(
            name: "accounting_currencies");

        migrationBuilder.DropTable(
            name: "accounting_entities");
    }
}
