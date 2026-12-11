# Accounting

A double-entry accounting library for Entity Framework Core, targeting .NET 11. It is inspired by the MIT-licensed PHP
double-entry accounting library by Edward Mungai. Its behaviour follows that library closely; the deliberate differences are
listed below.

## Projects

- `src/Accounting`: the library (`AccountingDbContext`, models, posting pipeline, ledgers, balances, statements, migrations).
- `src/Accounting.Cli`: the `accounting-cli` command-line tool (`audit-balances`, `repair-balances`).
- `tests/Accounting.Tests`: xUnit tests on in-memory SQLite databases.

## Setup

Register the options and the context in the host's service collection:

```csharp
builder.Services.AddAccounting(builder.Configuration.GetSection("Accounting"));
builder.Services.AddSingleton<IAccountingUserContext, CurrentUserContext>(); // your user and entity
builder.Services.AddDbContext<AccountingDbContext>(o => o.UseSqlite(connectionString,
    s => s.MigrationsAssembly(typeof(AccountingDbContext).Assembly.FullName)));
```

`AddAccounting` registers `AccountingOptions` as a singleton, configured by an action or bound from a configuration section.
The host registers its own context.

- `AccountingOptions.HashSeed` seeds the ledger hash chain. It is the .NET counterpart of Laravel's `APP_KEY`. Set it before
  posting or verifying ledgers, and keep it the same once ledgers exist.
- `IAccountingUserContext` replaces Laravel's `Auth` facade. Records saved through a context with no user must name their entity.

## Posting and balances

```csharp
var sale = new CashSale { AccountId = bank.Id, TransactionDate = DateTime.Today, Narration = "Sale" };
sale.AddLineItem(new LineItem { AccountId = revenue.Id, Amount = 200m, Quantity = 1m });
await db.PostAsync(sale);

var balances = await db.ClosingBalanceAsync(receivable);          // by currency id
var statement = new BalanceSheet(db, entity);
await statement.GetSectionsAsync();
decimal netAssets = statement.Results["NET_ASSETS"];
Console.Write(statement.ToText());                                // the statement as text
```

Statements are `IncomeStatement`, `BalanceSheet`, `CashFlowStatement` and `TrialBalance`. Their maps are keyed the same way as
the reference library's constants: section names such as `ASSETS` or `NET_PROFIT`, and account types as upper snake names
such as `NON_CURRENT_ASSET`. `ToText()` (and `ToText(TextWriter)`) lays out the three printable statements as the reference
library's `toString` does. The names come from `AccountingOptions.StatementNames` and `AccountNames`.

Two accessors expose posting internals. `LedgerHashPayloadAsync` returns the text a ledger row's hash is computed from, and
`PostForexAsync` posts the realised gain or loss of an assignment. A saved assignment already posts that gain or loss when
its rates differ, so call `PostForexAsync` only for rows that are not yet posted.

## Table prefix

Tables are named with the prefix `accounting_` by default, for example `accounting_ledgers`. `TablePrefix` changes the names
this library reads and writes, before the context is used. It does not make a database created by another package
compatible: the column set differs (see the schema note under the deviations). Each prefix gets its own model, so
contexts with different prefixes can share a process. A derived context must call `base.OnConfiguring` if it overrides
`OnConfiguring`, or it loses that behaviour.

## Migrations

The library includes one initial migration (`src/Accounting/Migrations`), generated for SQLite with the default prefix.
It creates the tables of `AccountingDbContext` only. Apply it with the `MigrationsAssembly` option shown in Setup, then:

```csharp
using var scope = app.Services.CreateScope();
scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database.Migrate();
```

Things the migration does not cover:

- Other providers. Migrations are provider specific; generate your own for SQL Server, PostgreSQL and so on.
- A custom table prefix. Generate a migration in your own project with the prefix set in its options, for example
  `dotnet ef migrations add InitialAccounting --context AccountingDbContext` against a startup project that sets `TablePrefix`.
- Users. The library does not own your user table, so an entity column on it is added by your own migration.
- Derived contexts with extra entities. Their model differs from `AccountingDbContext`, so they need their own migrations.

## Command-line tool

```
accounting-cli audit-balances --connection "Data Source=ledgers.db"                 # every entity
accounting-cli audit-balances --entity 1 --connection "Data Source=ledgers.db"
accounting-cli repair-balances --entity 1 --connection "Data Source=ledgers.db" [--apply]
```

`--connection` is required. `--entity` limits the check to one entity; without it every entity is checked. `--provider sqlite` is the default and the only provider supported now; any
other value exits with code 2. `--table-prefix` names the prefix of the library's tables. Exit codes: 0 success, 1 failure
(such as an unknown entity), 2 a command line that could not be understood.

## Not applicable to .NET

- **Users-table tests.** They test a schema the host owns, so the library does not run them.
- **The service provider's register and boot mechanics.** `AddAccounting` replaces them.
- **The user model, and the `user_model`, `load_migrations` and `load_factories` configuration keys.** The host supplies the
  user through `IAccountingUserContext`.
- **The `attributes()` serialization methods.** Statements expose their maps and `ToText()` instead.
- **ORM-only relations.** Navigation properties and queries replace them.
- **Factories.** The test harness creates the records the reference library's factories created.
- **The artisan commands.** `accounting-cli` replaces them, and supports the SQLite provider only.

## Deliberate deviations from the reference library

- **Exception messages** have no trailing space when there is no detail.
- **Opening balances for a period that does not exist** are zero. The reference library throws.
- **Recycled objects** record the full CLR type name in `RecyclableType`, as the .NET analogue of the PHP class name.
- **No Auth facade.** The user is an explicit `IAccountingUserContext`. Reports take the entity as an argument. The reference
  library's "logged out" tests are written as the same tests with the entity given explicitly.
- **Async throughout**, and `decimal` in place of `float`.
- **Statements are idempotent.** `GetSectionsAsync` starts from empty maps, so calling it twice gives the same figures.
  The reference library's `getSections` accumulates the totals on each call.
- **Line items take their transaction's entity** when they are not given one.
- **Line-item checks.** `AddLineItemAsync` runs the reference library's `addLineItem` checks at the call, as that library does.
  The synchronous `AddLineItem` only stages the line, and the same checks run on save.
- **Report text uses `\n` line endings.** The reference library prints `PHP_EOL`.
- **Zero amounts in report text print as `0`.** The reference library can print `-0` where it negates a float zero.
- **Hashes match the reference library byte for byte, but amounts are hashed at in-memory precision.** A database that stores
  amounts with fewer decimal places than the in-memory value rounds them, so the hash of such a row does not verify. Keep the
  column scale at the forex scale (4 by default), or accept that those rows fail verification.
- **The schema is this library's own.** Accounts keep `PostAccountId` and `FolioAccountId` for the clearing and folio sides
  of a posting, assignments and ledgers carry a `DestroyedAt` timestamp, reporting periods have no closing date, and
  `RecycledObjects.UserId` is a string. The tables have no database defaults or enum constraints, and the shipped migration is
  fixed at forex scale 4 with the `accounting_` prefix. Generate your own migration for other settings.
- **Hashing.** `HashSeed` has no default, because a library should not ship a known seed. The reference library falls back to
  a fixed test key. `HashingAlgorithm` accepts MD5, SHA1, SHA256, SHA384, SHA512 and the SHA3 family where the platform has it.
- **Entry side.** `Credited` is fixed by the transaction type and ignored if assigned. Only `JournalEntry` lets you choose it.
- **Recycled objects** are recorded only when a user is signed in, so there is no row for system actions.
- **Marker interfaces** (`IRecyclable`, `ISegregatable`, `IAssignable` and the like) have no members. Behaviour hangs off the entities.
- **Posting is atomic.** `PostAsync` saves and posts inside one database transaction, and an unbalanced transaction rolls back.
- **Assignment clean-up.** `ProcessAssignedAsync` clears the staged assignments afterwards, and `AddAssignedAsync` matches
  on the cleared transaction's type. The reference library leaves the staging in place.
- **Closing rates** are checked for duplicates without counting the rate being saved.
- **Ledgers are not rehashed on update**, and the hash covers rows added in the same save.
- **Culture.** Dates and numbers in report text follow the .NET culture, where PHP uses ICU.
- **Aging schedules** are scoped to the entity.
- **Removing a VAT** from a compound line deletes only the one applied VAT, where the reference library clears all of them.
- **Default currency rate** takes the latest `ValidFrom` rate.
- **The command is `accounting-cli`, not `accounting`.** A program named `accounting` would overwrite the library's
  `Accounting.dll` on a case-insensitive file system.

## Status

Test run: 403 total, 403 passed, 0 failed, 0 skipped.

The tests are written against the reference library's test suite and check the same figures. The users-table suite
(`UsersTableTest`) is not applicable. The reference suite's `DateKeyIsIgnored` test is `DefaultTransactionDateIsNow` here.
