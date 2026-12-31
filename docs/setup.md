# Setup and operations

Registering the library, posting and reading balances, the table prefix, migrations and the command-line tool.

## Setup

Register the options and the context in the host's service collection:

```csharp
builder.Services.AddAccounting(builder.Configuration.GetSection("Accounting"));
builder.Services.AddSingleton<ILedgerUserContext, CurrentUserContext>(); // your user and entity
builder.Services.AddDbContext<LedgerDbContext>(o => o.UseSqlite(connectionString,
    s => s.MigrationsAssembly(typeof(LedgerDbContext).Assembly.FullName)));
```

`AddAccounting` registers `LedgerOptions` as a singleton, configured by an action or bound from a configuration section.
The host registers its own context.

- `LedgerOptions.HashSeed` seeds the posting hash chain. It is the application's secret key for hashing. Set it before
  posting or verifying postings, and keep it the same once postings exist.
- `ILedgerUserContext` supplies the signed-in user and entity. Records saved through a context with no user must name their entity.

## Posting and balances

```csharp
var sale = new Entry(EntryKind.CashSale) { AccountId = bank.Id, EntryDate = DateTime.Today, Narration = "Sale" };
sale.AddLine(new EntryLine { AccountId = revenue.Id, Amount = 200m, Quantity = 1m });
await db.PostAsync(sale);

var balances = await db.ClosingBalanceAsync(receivable);          // by currency id
var statement = new BalanceSheet(db, entity);
var result = await statement.GetSectionsAsync();
decimal netAssets = result.Results["NET_ASSETS"];
Console.Write(statement.ToText());                                // the statement as text
```

Statements are `IncomeStatement`, `BalanceSheet`, `CashFlowStatement` and `TrialBalance`. The result's maps are keyed by section names such
as `ASSETS` or `NET_PROFIT`, and by account types as upper snake names such as `NON_CURRENT_ASSET`. `ToText()` (and
`ToText(TextWriter)`) lays out the three printable statements as text. The names come from `LedgerOptions.StatementNames`
and `AccountNames`. `GetSectionsAsync` returns an immutable result record, and the report's working state is internal.

Two accessors expose posting internals. `PostingHashPayloadAsync` returns the text a posting row's hash is computed from, and
`PostForexAsync` posts the realised gain or loss of a settlement. A saved settlement already posts that gain or loss when
its rates differ, so call `PostForexAsync` only for rows that are not yet posted.

## Table prefix

Tables are named with the prefix `accounting_` by default, for example `accounting_postings`. `TablePrefix` changes the names
this library reads and writes, before the context is used. Each prefix gets its own model, so
contexts with different prefixes can share a process. A derived context must call `base.OnConfiguring` if it overrides
`OnConfiguring`, or it loses that behaviour.

## Migrations

The library includes one initial migration (`src/Ahmed.Ledgers/Migrations`), created for SQLite with the default prefix.
It creates the tables of `LedgerDbContext` only. Apply it with the `MigrationsAssembly` option shown in Setup, then:

```csharp
using var scope = app.Services.CreateScope();
scope.ServiceProvider.GetRequiredService<LedgerDbContext>().Database.Migrate();
```

Things the migration does not cover:

- Other providers. Migrations are provider specific; create your own for SQL Server, PostgreSQL and so on.
- A custom table prefix. Create a migration in your own project with the prefix set in its options, for example
  `dotnet ef migrations add InitialAccounting --context LedgerDbContext` against a startup project that sets `TablePrefix`.
- Users. The library does not own your user table, so an entity column on it is added by your own migration.
- Derived contexts with extra entities. Their model differs from `LedgerDbContext`, so they need their own migrations.

## Command-line tool

```
ledgers-cli audit-balances --connection "Data Source=ledgers.db"                 # every entity
ledgers-cli audit-balances --entity 1 --connection "Data Source=ledgers.db"
ledgers-cli repair-balances --entity 1 --connection "Data Source=ledgers.db" [--apply]
```

`--connection` is required. `--entity` limits the check to one entity; without it every entity is checked. `--provider sqlite` is the default. Use `--provider postgresql` with an Npgsql connection string to check an existing PostgreSQL ledger.
For example, `ledgers-cli audit-balances --provider postgresql --connection "Host=localhost;Database=ledgers" --table-prefix accounting_`.
Unknown providers exit with code 2. `--table-prefix` names the prefix of the library's tables. Exit codes: 0 success, 1 failure
(such as an unknown entity), 2 a command line that could not be understood.
