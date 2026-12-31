# Ahmed.Ledgers

A double-entry accounting library for .NET and Entity Framework Core.

Adding a proper ledger to an app is more work than it looks. Debits and credits have to balance, entries need numbers,
receipts have to be matched to invoices, foreign currency leaves gains and losses behind, and sooner or later someone asks
for a balance sheet that agrees with everything else. Many developers have never had to learn how that fits together, and the
ones who have rarely enjoy building it again. This library does that part. You describe what happened in the business, and
ask for the statements you need.

It is early. The version is 0.x, the API can still change, and the tests run on SQLite (plus PostgreSQL for the command-line
tool). If you try it, I would like to hear how it went.

It is inspired by the MIT-licensed double-entry accounting library by Edward Mungai.

## Install

```
dotnet add package Ahmed.Ledgers
```

You need the .NET 11 SDK. The library targets Entity Framework Core 11.

## A first ledger

Register the library and your context:

```csharp
builder.Services.AddAccounting(builder.Configuration.GetSection("Accounting"));
builder.Services.AddSingleton<ILedgerUserContext, CurrentUserContext>(); // your user and entity
builder.Services.AddDbContext<LedgerDbContext>(o => o.UseSqlite(connectionString,
    s => s.MigrationsAssembly(typeof(LedgerDbContext).Assembly.FullName)));
```

Set `LedgerOptions.HashSeed` to a secret of your own. It seeds the hash chain, so keep it the same once you have postings.

Then post an entry and read a statement:

```csharp
var sale = new Entry(EntryKind.CashSale) { AccountId = bank.Id, EntryDate = DateTime.Today, Narration = "Sale" };
sale.AddLine(new EntryLine { AccountId = revenue.Id, Amount = 200m, Quantity = 1m });
await db.PostAsync(sale);

var statement = new BalanceSheet(db, entity);
var result = await statement.GetSectionsAsync();
decimal netAssets = result.Results["NET_ASSETS"];
Console.Write(statement.ToText());
```

The [FirstLedger sample](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/tree/main/samples/FirstLedger) does this from
start to finish. Run `dotnet run` in its folder and it posts a cash sale and an invoice, settles the invoice, and prints a
balance sheet and an income statement.

## What it does

**Entries.** There are ten kinds: cash sale, invoice, credit note, receipt, cash purchase, bill, debit note, payment, contra and
journal. Each kind knows which side it debits, which accounts it may use, and whether it can carry tax or be settled. Entries are
numbered by kind and period, for example `IN01/0001`.

**Accounts and context.** Accounts can sit in a tree, and a parent's balance is the sum of its children. Entries can be tagged
with cost centres and with parties such as customers and suppliers, and can link to the documents that support them.

**Settlements and currency.** Receipts and payments are matched against invoices and bills, in full or in part, and the foreign
exchange gain or loss is posted for you.

**Tamper evidence.** Every posting carries a hash that chains it to the one before. If someone changes a posted row, the integrity
report finds it. The same report lists gaps in entry numbers and entries with no supporting document.

**Statements and reports.** Balance sheet, income statement, cash flow (indirect and direct), changes in equity, trial balances,
aging, receivable and payable ledgers, party statements, tax summaries, a journal listing, and comparisons across periods.
Several entities can be rolled up into a group.

**Housekeeping.** Deletes are soft, and a recycle bin lets you restore them. The `ledgers-cli` tool checks and repairs balances
that were attached to the wrong period.

## Documentation

The rest is in the `docs` folder, one page per topic:

- [Setup and operations](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/docs/setup.md): options, posting,
  table prefix, migrations and the command-line tool
- [Accounts and entries](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/docs/accounts-and-entries.md):
  entry kinds, the account tree, cost centres, parties and source documents
- [Reports and statements](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/docs/reports.md): every report
  and how its figures are worked out
- [Ledger hash and integrity report](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/docs/integrity.md):
  how postings are chained and checked
- [Behaviour notes](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/docs/notes.md): smaller details

## Things to know before you rely on it

- The bundled migration is for SQLite with the default table prefix. For another provider or prefix, create your own migration.
- Group statements need every entity to use the same currency, and they do not eliminate intercompany balances yet.
- The statement of changes in equity matches the balance sheet only for a full financial year that starts on the year start.
- Opening balances carry no party, so a receivable or payable sub-ledger ties to its control account only when there are none.
- Parties are not part of the ledger hash.
- `ledgers-cli` works with SQLite and PostgreSQL.

## Contributing

Feedback, bug reports and pull requests are welcome. [CONTRIBUTING.md](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet/blob/main/CONTRIBUTING.md) explains how to build and test, and the
issues labelled `good first issue` are a good place to start.

## Status

Test run: 604 total, 604 passed, 0 failed, 0 skipped. The PostgreSQL test runs when `LEDGERS_TEST_POSTGRES` names an empty
database, as it does in CI, and is skipped otherwise.

Released under the MIT License.
