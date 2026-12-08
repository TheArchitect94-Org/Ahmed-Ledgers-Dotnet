# Accounting

A .NET port of an MIT-licensed PHP double-entry accounting library by Edward Mungai.
It runs on Entity Framework Core and targets .NET 11.

The port follows the upstream behaviour. Its tests are ported from the upstream PHP suite and check the same figures.

## Projects

- `src/Accounting`: the library (`AccountingDbContext`, models, posting pipeline, ledgers, balances, statements).
- `tests/Accounting.Tests`: xUnit tests on an in-memory SQLite database.

## Setup

```csharp
var options = new AccountingOptions { HashSeed = "a stable secret for this database" };

var db = new AccountingDbContext(
    new DbContextOptionsBuilder().UseSqlite(connection).Options,
    options,
    userContext); // IAccountingUserContext: the signed in user's id and entity
```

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
```

Statements are `IncomeStatement`, `BalanceSheet`, `CashFlowStatement` and `TrialBalance`. Their maps are keyed the same
way as upstream's constants: section names such as `ASSETS` or `NET_PROFIT`, and account types as upper snake names
such as `NON_CURRENT_ASSET`.

## Deliberate deviations from upstream

- **Exception messages** have no trailing space when there is no detail.
- **Opening balances for a period that does not exist** are zero. Upstream throws.
- **Recycled objects** record the full CLR type name in `RecyclableType`, as the analogue of upstream's class name.
- **No Auth facade.** The user is an explicit `IAccountingUserContext`. Reports take the entity as an argument. Upstream's
  "logged out" tests are ported as the same tests with the entity given explicitly.
- **Async throughout**, and `decimal` in place of `float`.
- **Statements are idempotent.** `GetSectionsAsync` starts from empty maps, so calling it twice gives the same figures.
  Upstream's `getSections` accumulates the totals on each call.
- **Line items take their transaction's entity** when they are not given one.

## Status

Test status is recorded in the section below.

<!-- STATUS -->
