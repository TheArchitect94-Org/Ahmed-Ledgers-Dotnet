# Accounting

A double-entry accounting library for Entity Framework Core, targeting .NET 11. It is inspired by the MIT-licensed
double-entry accounting library by Edward Mungai.

## Projects

- `src/Accounting`: the library (`AccountingDbContext`, models, posting pipeline, postings, balances, statements, migrations).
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

- `AccountingOptions.HashSeed` seeds the posting hash chain. It is the application's secret key for hashing. Set it before
  posting or verifying postings, and keep it the same once postings exist.
- `IAccountingUserContext` supplies the signed-in user and entity. Records saved through a context with no user must name their entity.

## Posting and balances

```csharp
var sale = new CashSale { AccountId = bank.Id, EntryDate = DateTime.Today, Narration = "Sale" };
sale.AddLine(new EntryLine { AccountId = revenue.Id, Amount = 200m, Quantity = 1m });
await db.PostAsync(sale);

var balances = await db.ClosingBalanceAsync(receivable);          // by currency id
var statement = new BalanceSheet(db, entity);
await statement.GetSectionsAsync();
decimal netAssets = statement.Results["NET_ASSETS"];
Console.Write(statement.ToText());                                // the statement as text
```

Statements are `IncomeStatement`, `BalanceSheet`, `CashFlowStatement` and `TrialBalance`. Their maps are keyed by section names such
as `ASSETS` or `NET_PROFIT`, and by account types as upper snake names such as `NON_CURRENT_ASSET`. `ToText()` (and
`ToText(TextWriter)`) lays out the three printable statements as text. The names come from `AccountingOptions.StatementNames`
and `AccountNames`.

Two accessors expose posting internals. `PostingHashPayloadAsync` returns the text a posting row's hash is computed from, and
`PostForexAsync` posts the realised gain or loss of a settlement. A saved settlement already posts that gain or loss when
its rates differ, so call `PostForexAsync` only for rows that are not yet posted.

## Table prefix

Tables are named with the prefix `accounting_` by default, for example `accounting_postings`. `TablePrefix` changes the names
this library reads and writes, before the context is used. It does not make a database created by another package
compatible: the column set differs (see the schema note under the deviations). Each prefix gets its own model, so
contexts with different prefixes can share a process. A derived context must call `base.OnConfiguring` if it overrides
`OnConfiguring`, or it loses that behaviour.

## Account hierarchy

An account may name a parent account (`ParentAccountId`). The rules:

- A parent must belong to the same entity and have the same `AccountType` and `CurrencyId` as its child. The type and currency of an account with children cannot change.
- An account cannot be its own parent, and a cycle in the parent chain is refused (`AccountCycle`).
- A parent that already has postings, balances, entries or entry lines cannot gain a child.
- A group is an account with at least one non-deleted child. A group cannot be the main account or a line account of an entry, and cannot receive a `Balance` (`GroupAccount`).
- An account with non-deleted children cannot be soft deleted (`HangingChildAccounts`).
- `AccountTree.ChartAsync` returns every non-deleted account of an entity, parents before children, with its depth. A group's closing balances, per currency, are the sum of its descendants' closing balances. `AccountTree.DescendantIdsAsync` returns the ids of an account's descendants.

## Migrations

The library includes one initial migration (`src/Accounting/Migrations`), created for SQLite with the default prefix.
It creates the tables of `AccountingDbContext` only. Apply it with the `MigrationsAssembly` option shown in Setup, then:

```csharp
using var scope = app.Services.CreateScope();
scope.ServiceProvider.GetRequiredService<AccountingDbContext>().Database.Migrate();
```

Things the migration does not cover:

- Other providers. Migrations are provider specific; create your own for SQL Server, PostgreSQL and so on.
- A custom table prefix. Create a migration in your own project with the prefix set in its options, for example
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

## Behaviour notes

- **Exception messages** have no trailing space when there is no detail.
- **Opening balances for a period that does not exist** are zero.
- **Tombstones** record the full CLR type name in `SubjectType`.
- **The user is explicit.** It comes from `IAccountingUserContext`, and reports take the entity as an argument.
- **Async throughout**, and `decimal` amounts.
- **Statements are idempotent.** `GetSectionsAsync` starts from empty maps, so calling it twice gives the same figures.
- **Lines take their entry's entity** when they are not given one.
- **Line checks.** `AddLineAsync` runs the line checks at the call. The synchronous `AddLine` only stages the line, and the same checks run on save.
- **Report text uses `\n` line endings.**
- **Zero amounts in report text print as `0`**, never `-0`.
- **Amounts are hashed at in-memory precision.** A database that stores
  amounts with fewer decimal places than the in-memory value rounds them, so the hash of such a row does not verify. Keep the
  column scale at the forex scale (4 by default), or accept that those rows fail verification.
- **Schema.** Postings keep `PostAccountId` and `CounterAccountId` for the two sides of a row, settlements and postings
  carry a `DestroyedAt` timestamp, periods have no closing date, and `Tombstones.UserId` is a string. The tables have no
  database defaults or enum constraints, and the shipped migration is fixed at forex scale 4 with the `accounting_` prefix.
  Create your own migration for other settings.
- **Hashing.** `HashSeed` has no default, because a library should not ship a known seed. `HashingAlgorithm` accepts MD5, SHA1, SHA256, SHA384, SHA512 and the SHA3 family where the platform has it.
- **Entry side.** `Credited` is fixed by the entry kind and ignored if set. Only `JournalEntry` lets you choose it.
- **Tombstones** are recorded only when a user is signed in, so there is no row for system actions.
- **Posting is atomic.** `PostAsync` saves and posts inside one database transaction, and an unbalanced entry rolls back.
- **Settlement clean-up.** `ProcessSettledAsync` clears the staged settlements afterwards, and `AddSettledAsync` matches
  on the cleared entry's type.
- **Period rates** are checked for duplicates without counting the rate being saved.
- **Postings are not rehashed on update**, and the hash covers rows added in the same save.
- **Culture.** Dates and numbers in report text follow the .NET culture.
- **Aging schedules** are scoped to the entity.
- **Removing a tax** from a compound line deletes only the one applied tax.
- **Default currency rate** takes the latest `ValidFrom` rate.
- **The command is `accounting-cli`, not `accounting`.** A program named `accounting` would overwrite the library's
  `Accounting.dll` on a case-insensitive file system.

## Status

Test run: 401 total, 401 passed, 0 failed, 0 skipped.
