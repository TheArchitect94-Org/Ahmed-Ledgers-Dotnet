# Setup and operations

Registering the library, posting and reading balances, the table prefix, migrations and the command-line tool.

## Setup

Register the options and your context:

```csharp
builder.Services.AddAccounting(builder.Configuration.GetSection("Accounting"));
builder.Services.AddSingleton<ILedgerUserContext, CurrentUserContext>(); // your user and entity
builder.Services.AddDbContext<LedgerDbContext>(o => o.UseSqlite(connectionString,
    s => s.MigrationsAssembly(typeof(LedgerDbContext).Assembly.FullName)));
```

`AddAccounting` registers `LedgerOptions` as a singleton, set by an action or bound from a configuration section. You register
your own context.

Two things need your attention:

- `LedgerOptions.HashSeed` seeds the posting hash chain. It is your application's secret for hashing. Set it before posting or
  verifying, and keep it the same once postings exist.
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

The statements are `IncomeStatement`, `BalanceSheet`, `CashFlowStatement` and `TrialBalance`. A result's maps are keyed by section
names such as `ASSETS` or `NET_PROFIT`, and by account types in upper snake case, such as `NON_CURRENT_ASSET`. The names come from
`LedgerOptions.StatementNames` and `AccountNames`. `GetSectionsAsync` returns an immutable result record, and the report's working
state is internal. `ToText()` and `ToText(TextWriter)` lay out the three printable statements as text.

Two accessors expose posting internals. `PostingHashPayloadAsync` returns the text a posting's hash is computed from.
`PostForexAsync` posts the realised gain or loss of a settlement. A saved settlement already posts it when its rates differ, so
call `PostForexAsync` only for rows that are not yet posted.

## Table prefix

Tables are named with the prefix `accounting_` by default, for example `accounting_postings`. Set `TablePrefix` before the
context is used to change it. Each prefix gets its own model, so contexts with different prefixes can share a process. A derived
context that overrides `OnConfiguring` must call `base.OnConfiguring`, or it loses this.

## Migrations

The library ships one initial migration (`src/Ahmed.Ledgers/Migrations`), created for SQLite with the default prefix. It creates
the tables of `LedgerDbContext` and nothing else. Apply it with the `MigrationsAssembly` option shown above, then:

```csharp
using var scope = app.Services.CreateScope();
scope.ServiceProvider.GetRequiredService<LedgerDbContext>().Database.Migrate();
```

It does not cover:

- **Other providers.** Migrations are provider specific, so create your own for SQL Server, PostgreSQL and so on.
- **A custom table prefix.** Create a migration in your own project with the prefix set in its options, for example
  `dotnet ef migrations add InitialAccounting --context LedgerDbContext` against a startup project that sets `TablePrefix`.
- **Users.** The library does not own your user table, so add an entity column to it in your own migration.
- **Derived contexts with extra entities.** Their model differs from `LedgerDbContext`, so they need their own migrations.

## Command-line tool

```
ledgers-cli audit-balances --connection "Data Source=ledgers.db"                 # every entity
ledgers-cli audit-balances --entity 1 --connection "Data Source=ledgers.db"
ledgers-cli repair-balances --entity 1 --connection "Data Source=ledgers.db" [--apply]
```

`--connection` is required. `--entity` limits the check to one entity, and without it every entity is checked.
`repair-balances` only lists what it would move unless you pass `--apply`.

`--provider` is `sqlite` (the default) or `postgresql`. The PostgreSQL provider takes an Npgsql connection string, for example:

```
ledgers-cli audit-balances --provider postgresql --connection "Host=localhost;Database=ledgers" --table-prefix accounting_
```

`--table-prefix` names the prefix of the library's tables. Exit codes: 0 for success, 1 for a failure such as an unknown entity,
and 2 for a command line that could not be understood, including an unknown provider.
