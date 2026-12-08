using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Accounting.Migrations;

/// <inheritdoc />
public partial class _20261208125616_InitialCreate : Migration
{
    /// <inheritdoc />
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
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_accounts", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_applied_vats",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                vat_id = table.Column<long>(type: "INTEGER", nullable: false),
                line_item_id = table.Column<long>(type: "INTEGER", nullable: false),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_applied_vats", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_assignments",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                transaction_id = table.Column<long>(type: "INTEGER", nullable: false),
                cleared_id = table.Column<long>(type: "INTEGER", nullable: false),
                cleared_type = table.Column<string>(type: "TEXT", nullable: false),
                assignment_date = table.Column<DateTime>(type: "TEXT", nullable: false),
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
                table.PrimaryKey("PK_accounting_assignments", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_assignments_accounting_accounts_forex_account_id",
                    column: x => x.forex_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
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
                reporting_period_id = table.Column<long>(type: "INTEGER", nullable: false),
                transaction_no = table.Column<string>(type: "TEXT", nullable: false),
                reference = table.Column<string>(type: "TEXT", nullable: true),
                transaction_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                transaction_type = table.Column<string>(type: "TEXT", nullable: false),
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
            name: "accounting_closing_rates",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                reporting_period_id = table.Column<long>(type: "INTEGER", nullable: false),
                exchange_rate_id = table.Column<long>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_closing_rates", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "accounting_closing_transactions",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                reporting_period_id = table.Column<long>(type: "INTEGER", nullable: false),
                transaction_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_closing_transactions", x => x.id);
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
            name: "accounting_recycled_objects",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                user_id = table.Column<string>(type: "TEXT", nullable: true),
                recyclable_id = table.Column<long>(type: "INTEGER", nullable: false),
                recyclable_type = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_recycled_objects", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_recycled_objects_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_reporting_periods",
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
                table.PrimaryKey("PK_accounting_reporting_periods", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_reporting_periods_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_vats",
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
                table.PrimaryKey("PK_accounting_vats", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_vats_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_vats_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_transactions",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                account_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                exchange_rate_id = table.Column<long>(type: "INTEGER", nullable: false),
                transaction_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                transaction_no = table.Column<string>(type: "TEXT", nullable: false),
                reference = table.Column<string>(type: "TEXT", nullable: true),
                narration = table.Column<string>(type: "TEXT", nullable: false),
                credited = table.Column<bool>(type: "INTEGER", nullable: false),
                compound = table.Column<bool>(type: "INTEGER", nullable: false),
                main_account_amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                attachment_type = table.Column<string>(type: "TEXT", nullable: true),
                attachment_id = table.Column<long>(type: "INTEGER", nullable: true),
                transaction_type = table.Column<string>(type: "TEXT", maxLength: 13, nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_transactions", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_transactions_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_transactions_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_transactions_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_transactions_accounting_exchange_rates_exchange_rate_id",
                    column: x => x.exchange_rate_id,
                    principalTable: "accounting_exchange_rates",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_line_items",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                account_id = table.Column<long>(type: "INTEGER", nullable: false),
                transaction_id = table.Column<long>(type: "INTEGER", nullable: true),
                narration = table.Column<string>(type: "TEXT", nullable: true),
                quantity = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                amount = table.Column<decimal>(type: "TEXT", precision: 13, scale: 4, nullable: false),
                vat_inclusive = table.Column<bool>(type: "INTEGER", nullable: false),
                credited = table.Column<bool>(type: "INTEGER", nullable: false),
                compound_vat = table.Column<bool>(type: "INTEGER", nullable: false),
                created_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                deleted_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                destroyed_at = table.Column<DateTime>(type: "TEXT", nullable: true),
                entity_id = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounting_line_items", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_line_items_accounting_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_line_items_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_line_items_accounting_transactions_transaction_id",
                    column: x => x.transaction_id,
                    principalTable: "accounting_transactions",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "accounting_ledgers",
            columns: table => new
            {
                id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                transaction_id = table.Column<long>(type: "INTEGER", nullable: false),
                currency_id = table.Column<long>(type: "INTEGER", nullable: false),
                posting_date = table.Column<DateTime>(type: "TEXT", nullable: false),
                line_item_id = table.Column<long>(type: "INTEGER", nullable: true),
                vat_id = table.Column<long>(type: "INTEGER", nullable: true),
                post_account_id = table.Column<long>(type: "INTEGER", nullable: false),
                folio_account_id = table.Column<long>(type: "INTEGER", nullable: false),
                entry_type = table.Column<string>(type: "TEXT", nullable: false),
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
                table.PrimaryKey("PK_accounting_ledgers", x => x.id);
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_accounts_folio_account_id",
                    column: x => x.folio_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_accounts_post_account_id",
                    column: x => x.post_account_id,
                    principalTable: "accounting_accounts",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_currencies_currency_id",
                    column: x => x.currency_id,
                    principalTable: "accounting_currencies",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_entities_entity_id",
                    column: x => x.entity_id,
                    principalTable: "accounting_entities",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_line_items_line_item_id",
                    column: x => x.line_item_id,
                    principalTable: "accounting_line_items",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_transactions_transaction_id",
                    column: x => x.transaction_id,
                    principalTable: "accounting_transactions",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "FK_accounting_ledgers_accounting_vats_vat_id",
                    column: x => x.vat_id,
                    principalTable: "accounting_vats",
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
            name: "IX_accounting_applied_vats_line_item_id",
            table: "accounting_applied_vats",
            column: "line_item_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_applied_vats_vat_id",
            table: "accounting_applied_vats",
            column: "vat_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_assignments_cleared_type_cleared_id",
            table: "accounting_assignments",
            columns: new[] { "cleared_type", "cleared_id" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_assignments_entity_id",
            table: "accounting_assignments",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_assignments_forex_account_id",
            table: "accounting_assignments",
            column: "forex_account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_assignments_transaction_id",
            table: "accounting_assignments",
            column: "transaction_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_balances_account_id_reporting_period_id",
            table: "accounting_balances",
            columns: new[] { "account_id", "reporting_period_id" });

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
            name: "IX_accounting_balances_reporting_period_id",
            table: "accounting_balances",
            column: "reporting_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_categories_entity_id",
            table: "accounting_categories",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_rates_entity_id",
            table: "accounting_closing_rates",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_rates_exchange_rate_id",
            table: "accounting_closing_rates",
            column: "exchange_rate_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_rates_reporting_period_id",
            table: "accounting_closing_rates",
            column: "reporting_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_transactions_currency_id",
            table: "accounting_closing_transactions",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_transactions_entity_id",
            table: "accounting_closing_transactions",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_transactions_reporting_period_id",
            table: "accounting_closing_transactions",
            column: "reporting_period_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_closing_transactions_transaction_id",
            table: "accounting_closing_transactions",
            column: "transaction_id");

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
            name: "IX_accounting_exchange_rates_currency_id",
            table: "accounting_exchange_rates",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_exchange_rates_entity_id",
            table: "accounting_exchange_rates",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_currency_id",
            table: "accounting_ledgers",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_entity_id",
            table: "accounting_ledgers",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_folio_account_id",
            table: "accounting_ledgers",
            column: "folio_account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_line_item_id",
            table: "accounting_ledgers",
            column: "line_item_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_post_account_id_posting_date",
            table: "accounting_ledgers",
            columns: new[] { "post_account_id", "posting_date" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_transaction_id",
            table: "accounting_ledgers",
            column: "transaction_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_ledgers_vat_id",
            table: "accounting_ledgers",
            column: "vat_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_line_items_account_id",
            table: "accounting_line_items",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_line_items_entity_id",
            table: "accounting_line_items",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_line_items_transaction_id",
            table: "accounting_line_items",
            column: "transaction_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_recycled_objects_entity_id",
            table: "accounting_recycled_objects",
            column: "entity_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_reporting_periods_entity_id_calendar_year",
            table: "accounting_reporting_periods",
            columns: new[] { "entity_id", "calendar_year" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_transactions_account_id",
            table: "accounting_transactions",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_transactions_currency_id",
            table: "accounting_transactions",
            column: "currency_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_transactions_entity_id_transaction_date",
            table: "accounting_transactions",
            columns: new[] { "entity_id", "transaction_date" });

        migrationBuilder.CreateIndex(
            name: "IX_accounting_transactions_exchange_rate_id",
            table: "accounting_transactions",
            column: "exchange_rate_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_vats_account_id",
            table: "accounting_vats",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_accounting_vats_entity_id",
            table: "accounting_vats",
            column: "entity_id");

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
            name: "FK_accounting_applied_vats_accounting_line_items_line_item_id",
            table: "accounting_applied_vats",
            column: "line_item_id",
            principalTable: "accounting_line_items",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_applied_vats_accounting_vats_vat_id",
            table: "accounting_applied_vats",
            column: "vat_id",
            principalTable: "accounting_vats",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_assignments_accounting_entities_entity_id",
            table: "accounting_assignments",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_assignments_accounting_transactions_transaction_id",
            table: "accounting_assignments",
            column: "transaction_id",
            principalTable: "accounting_transactions",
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
            name: "FK_accounting_balances_accounting_reporting_periods_reporting_period_id",
            table: "accounting_balances",
            column: "reporting_period_id",
            principalTable: "accounting_reporting_periods",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_categories_accounting_entities_entity_id",
            table: "accounting_categories",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_rates_accounting_entities_entity_id",
            table: "accounting_closing_rates",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_rates_accounting_exchange_rates_exchange_rate_id",
            table: "accounting_closing_rates",
            column: "exchange_rate_id",
            principalTable: "accounting_exchange_rates",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_rates_accounting_reporting_periods_reporting_period_id",
            table: "accounting_closing_rates",
            column: "reporting_period_id",
            principalTable: "accounting_reporting_periods",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_transactions_accounting_currencies_currency_id",
            table: "accounting_closing_transactions",
            column: "currency_id",
            principalTable: "accounting_currencies",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_transactions_accounting_entities_entity_id",
            table: "accounting_closing_transactions",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_transactions_accounting_reporting_periods_reporting_period_id",
            table: "accounting_closing_transactions",
            column: "reporting_period_id",
            principalTable: "accounting_reporting_periods",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_closing_transactions_accounting_transactions_transaction_id",
            table: "accounting_closing_transactions",
            column: "transaction_id",
            principalTable: "accounting_transactions",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "FK_accounting_currencies_accounting_entities_entity_id",
            table: "accounting_currencies",
            column: "entity_id",
            principalTable: "accounting_entities",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_accounting_entities_accounting_currencies_currency_id",
            table: "accounting_entities");

        migrationBuilder.DropTable(
            name: "accounting_applied_vats");

        migrationBuilder.DropTable(
            name: "accounting_assignments");

        migrationBuilder.DropTable(
            name: "accounting_balances");

        migrationBuilder.DropTable(
            name: "accounting_closing_rates");

        migrationBuilder.DropTable(
            name: "accounting_closing_transactions");

        migrationBuilder.DropTable(
            name: "accounting_ledgers");

        migrationBuilder.DropTable(
            name: "accounting_recycled_objects");

        migrationBuilder.DropTable(
            name: "accounting_reporting_periods");

        migrationBuilder.DropTable(
            name: "accounting_line_items");

        migrationBuilder.DropTable(
            name: "accounting_vats");

        migrationBuilder.DropTable(
            name: "accounting_transactions");

        migrationBuilder.DropTable(
            name: "accounting_accounts");

        migrationBuilder.DropTable(
            name: "accounting_exchange_rates");

        migrationBuilder.DropTable(
            name: "accounting_categories");

        migrationBuilder.DropTable(
            name: "accounting_currencies");

        migrationBuilder.DropTable(
            name: "accounting_entities");
    }
}
