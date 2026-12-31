# Ahmed Ledgers Dotnet

Ahmed Ledgers Dotnet is a double-entry accounting library for Entity Framework Core, targeting .NET 11. It is inspired by the MIT-licensed
double-entry accounting library by Edward Mungai.

## Install

```
dotnet add package Ahmed.Ledgers
```

The package is on [nuget.org](https://www.nuget.org/packages/Ahmed.Ledgers). Feedback and contributions are welcome: open an
issue or a pull request on [GitHub](https://github.com/TheArchitect94-Org/Ahmed-Ledgers-Dotnet).

## Projects

- `src/Ahmed.Ledgers`: the library (`LedgerDbContext`, models, posting pipeline, postings, balances, statements, migrations).
- `src/Ahmed.Ledgers.Cli`: the `ledgers-cli` command-line tool (`audit-balances`, `repair-balances`).
- `tests/Ahmed.Ledgers.Tests`: xUnit tests on in-memory SQLite databases.

## Run the sample

From [samples/FirstLedger](samples/FirstLedger), run `dotnet run` with the .NET 11 SDK. The sample creates a fresh in-memory SQLite ledger, posts a £25 cash sale and a £75 invoice, then settles the invoice and prints both financial statements. The bank balance and net profit should each be £100.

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

## Entry kinds

An entry is one `Entry` class. Its kind is passed to the constructor and stored as a two letter code in the `entry_kind` column.
`EntryKindRegistry` holds the fixed rules of each kind: `For(kind)` returns its `EntryKindDefinition`, and `All` lists them in enum
order. A definition gives the code, the side of the main account (none for `Journal`, which chooses its side), the account types
allowed for the main account and for lines (empty means any type), whether the kind allows tax, compound posting, settling and
being settled, and its posting rule.

The kinds are `CashSale`, `Invoice`, `CreditNote`, `Receipt`, `CashPurchase`, `Bill`, `DebitNote`, `Payment`, `Contra` and `Journal`.

## Table prefix

Tables are named with the prefix `accounting_` by default, for example `accounting_postings`. `TablePrefix` changes the names
this library reads and writes, before the context is used. Each prefix gets its own model, so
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

## Cost centres

A cost centre is a reporting segment of an entity, with a `Code`, a `Name`, an `IsActive` flag (true by default) and an optional
parent (`ParentCostCentreId`).

- **Code.** Unique among the non-deleted cost centres of the entity, ignoring case (`DuplicateCostCentreCode`).
- **Tree.** A parent must exist, be non-deleted and belong to the same entity (`InvalidParentCostCentre`). A cost centre cannot be
  its own parent, and a cycle in the parent chain is refused (`CostCentreCycle`). A parent given through the navigation in the same
  save is handled. The tree has no posting rules: a cost centre with children can still take postings directly.
- **Optional or required.** Entries and lines may name a cost centre: `Entry.CostCentreId` for the main account and
  `EntryLine.CostCentreId` for a line's account. `LedgerOptions.CostCentreRequiredFor` lists the account types whose entries
  and lines must name one (`CostCentreRequired`). A cost centre that is set must belong to the entity, be non-deleted and be active
  (`InvalidCostCentre`). Inactive cost centres stay valid on rows that were already saved.
- **Posting.** Each posting row takes the cost centre of the side its `PostAccountId` belongs to: the entry's for the main account,
  the line's for the line account. Tax control rows and the forex account rows of a settlement carry none.
- **Deleting.** A cost centre can be soft deleted unless postings use it (`CostCentreInUse`) or it has non-deleted children
  (`HangingChildCostCentres`).
- **Report.** `CostCentreReport.ResultAsync(db, entity, start, end, ct)` returns every non-deleted cost centre of the entity, parents
  before children, each with its `Depth`, `Revenue`, `Expense` and `Result`. Postings dated from `start` to the end of `end` are
  counted. Revenue is credits minus debits on operating and non operating revenue accounts, expense is debits minus credits on
  direct, operating, overhead and other expense accounts, and result is revenue minus expense. Each figure includes all the
  descendants of the cost centre. Postings without a cost centre are not reported.

## Source documents

A source document is a reference to a file that supports entries, such as a supplier's invoice or a receipt. The library stores
the reference, never the file. `SourceDocument` has these fields:

- **Kind.** A `DocumentKind`: `Invoice`, `Receipt`, `Statement`, `Contract`, `Voucher` or `Other`. It is required (`MissingDocumentKind`).
- **Number, date and notes.** `Number` is the document's own number, for example the supplier's invoice number. `DocumentDate` is
  stored to the second. `Notes` is free text.
- **Location.** A URI or file path, required after trimming and at most 2048 characters (`InvalidSourceDocument`).
- **Content hash.** `ContentHash` is optional. When set it must be the SHA-256 digest of the file as 64 hexadecimal characters.
  Uppercase is accepted and stored in lowercase. Anything else is refused (`InvalidContentHash`).

Documents are linked to entries through `EntryDocument` rows:

- **Optional and many.** An entry has zero or more documents, and a document can support several entries. A document can be linked
  to the same entry only once (`DuplicateDocumentLink`).
- **Entity.** A document and its link must belong to the entity of the entry (`InvalidSourceDocument`).
- **Posting.** Documents are not part of the posting rules and do not enter the ledger hash. A link can be added to a posted entry,
  so evidence can be added later. A link cannot be removed from a posted entry (`PostedEntry`, "Cannot remove documents from a
  posted Entry"). Removing a link from an unposted entry soft deletes it, and the document can be linked again.
- **Deleting.** A document can be soft deleted only when no entry links to it (`DocumentInUse`). It is recycled like other
  segregated records.

Three helpers in `EntryDocuments` answer the common questions:

- `DocumentsOfAsync(db, entryId, ct)` returns the non-deleted documents of an entry, by document date then id.
- `EntriesUsingAsync(db, documentId, ct)` returns the non-deleted entries that link to a document.
- `EntriesWithoutDocumentsAsync(db, entity, start, end, ct)` returns the entity's non-deleted entries dated from `start` to the end
  of `end` that have no document. It is the missing evidence list for audit.

## Parties

A party is a person or organisation that entries and postings can be tagged with, such as a customer or a supplier. `Party` has a
`Code`, a `Name`, a `Kind`, the optional `TaxNumber`, `Email` and `Phone`, and an `IsActive` flag (true by default). The parties
of an entity form a flat list with no hierarchy.

- **Kind.** A `PartyKind`: `Person`, `Organisation` or `Other`. There is no default, so the kind must be set explicitly. A party whose
  kind is `Undefined` (the zero value) is refused (`MissingPartyKind`), and so is an entry whose party has an undefined kind.
- **Code and name.** Both are required (`InvalidParty`). The code is unique among the non-deleted parties of the entity, ignoring
  case (`DuplicatePartyCode`).
- **Optional or required.** `Entry.PartyId` is optional. `LedgerOptions.PartyRequiredFor` lists the account types that need a party.
  An entry needs one when its main account has such a type, and so does an entry with a line on such an account (`PartyRequired`).
  Lines have no party of their own: a line takes its entry's party.
- **Usable parties.** A party set on an entry must belong to the entity and be non-deleted (`InvalidParty`). An inactive party is
  refused when an entry is added or its party is changed. Entries saved earlier keep their party and still verify.
- **Posting.** Every posting row of an entry takes the entry's party in `Posting.PartyId`, including the forex rows of a settlement.
- **Settlement.** A settlement must use exactly the same party, or no party, as the entry it settles and the entry it clears. A
  party matches only the same party, and no party matches only no party (`InvalidSettlementParty`). So a party-less invoice cannot
  be settled by a receipt that has a party, and two party-less entries can be settled together. A settlement that clears an
  opening balance is not checked, because a balance has no party.
- **Deleting.** A party can be soft deleted unless postings use it, including soft deleted posting rows (`PartyInUse`).
- **Statement.** `PartyReport.StatementAsync(db, party, start, end, ct, account)` returns the party's postings from `start` to the
  end of `end`, with the opening balance (the balance before `start`), the closing balance, and one row per posting with its date,
  entry number, account name, debit, credit and running balance. The `account` argument is optional. With an account, the rows are
  that account's postings for the party and the balances are on that account. Without one, the rows are all of the party's postings,
  and the balances are the total of its net amounts across all accounts. Each balanced entry nets to zero, so this total is zero
  once all of an entry's postings are included, and a statement without an account normally shows zero balances.
- **Balances.** `PartyReport.BalancesAsync(db, entity, endDate, ct)` returns a `PartyAccountBalance` for each non-deleted party of
  the entity and each account it has postings on, at the end of `endDate`, when that balance is not zero. The balance is the party's
  debits minus credits on that account. A positive balance is a debit balance and a negative one is a credit balance. The results
  are ordered by party code, then account name.
- **Balance rule.** Every posting that carries a party counts, on any account. A sale therefore gives a party a receivable balance
  and a revenue balance, and the two offset in the party's total. Opening balances carry no party and are not part of party
  balances.

## Journal listing

`JournalListing.GetEntriesAsync(db, entity, start, end, kind, ct)` returns the entity's non-deleted entries dated from `start` to the end of `end`, in `Number` order, each with its postings. The `kind` argument is optional. `DayBookAsync(db, entity, kind, start, end, ct)` is the same call with the kind, and gives a day book such as sales or receipts.

Each `JournalEntryRow` holds the entry's id, number, date, kind, reference, narration, party id and party code, its `JournalLineRow` postings (account name and code, side, amount in the reporting currency and cost centre code), and the entry's debit and credit totals. `JournalListing.TotalsOf(rows)` gives the total debits and credits of a listing. They are equal when every entry balances.

## Extended trial balance

`ExtendedTrialBalance.GetAsync(db, entity, start, end, ct)` returns one row per non-deleted account with a non-zero opening, movement or
closing balance. The opening balance is at `start`, the debit and credit movements are the postings from `start` to the end of `end`,
and the closing balance is at `end`. Balances are in the reporting currency and debit positive, as in `TrialBalance`. `Totals` gives the
debit and credit totals of the opening, movement and closing columns. Each pair is equal when the ledger balances. Opening and closing
balances come from the same machinery as the statements, so for a range within one financial year the closing balances equal those of
`TrialBalance`. Nothing rolls balances forward between years.

`ComparativeTrialBalance.GetAsync(db, entity, currentStart, currentEnd, priorStart, priorEnd, ct)` returns, for each non-deleted account
with a non-zero closing balance in either period, the closing balance at the end of each period and the change (current minus prior),
with the totals of each column.

## Statement of changes in equity

`EquityStatement.GetAsync(db, entity, start, end, ct)` returns one column per equity account, not per category, with the account's
opening equity at `start`, its movements from `start` to the end of `end` (a credit is an increase) and its closing equity at `end`.
Figures are credit positive. The result's `NetProfit` is the `NET_PROFIT` of `IncomeStatement` for the same period, and `ClosingEquity`
is the sum of the columns' closing equity plus that profit. The statement does not reuse the balance sheet's profit, so the two match
only when `start` is the first day of the financial year that contains `end` and the revenue and expense accounts have no opening
balances. Then `ClosingEquity` equals the balance sheet's `TOTAL_EQUITY` for `end`.

Nothing rolls profit forward. The profit of a prior year is in equity only when the application enters it as opening balances of the
equity accounts.

## Tax summary

`TaxSummary.GetAsync(db, entity, start, end, ct)` returns one row per tax of the entity, in id order, with its code, name and rate, and
these figures in the reporting currency. They come from postings, not from `AppliedTax.Amount`, which is in the entry currency.

- `OutputTax` is the credits, and `InputTax` the debits, posted to the tax's account that carry that tax (`Posting.TaxId`). Other postings
  to the account, such as the payment of a tax liability, are not counted.
- `NetTax` is `OutputTax` minus `InputTax`.
- `TaxableBase` is the net amount of each line that carries the tax. The lines come from `AppliedTax`, so a zero rated tax has a base
  too, and the amount is the postings on the line's own account, signed as a sale (credit) or a purchase (debit) of that line. A tax
  inclusive line therefore gives its net amount. A line with two taxes counts in both.

## Tax detail

`TaxDetail.GetAsync(db, entity, start, end, taxId, ct)` lists the entry lines that carry a tax in the period, one `TaxDetailRow` for each line and tax, ordered by entry date, entry number and line. The `taxId` argument is optional and limits the rows and totals to one tax.

- `LineNetAmount` is the line's taxable base in the reporting currency, the same amount `TaxSummary` adds up as `TaxableBase`, so the rows of a tax sum to its base.
- `TaxAmount` is the tax posted to the tax's account for the line, and `Direction` is `Output` when that posting is a credit and `Input` when it is a debit. A zero rated tax has no posting, so its direction follows the line: `Output` for a credited (sales) line and `Input` otherwise.
- `Totals` has one `TaxDetailTotal` per tax, with the base, output tax and input tax from `TaxSummary`.

## Control account reconciliation

`ControlReconciliation.GetAsync(db, entity, endDate, ct)` returns a `ControlReconciliationRow` for each receivable and payable account
of the entity that is not deleted and has a closing balance or party-tagged postings, ordered by account code. The columns are in the
reporting currency:

- **ControlBalance.** The account's closing balance at `endDate`, as `ClosingBalanceAsync` gives it.
- **PartyTotal.** The sum of the account's balances over all parties, from `PartyReport.BalancesAsync`.
- **OpeningBalance.** The account's opening balance for the financial year of `endDate`. Opening balances carry no party.
- **PartylessPostings.** The net of the account's postings with no party, from the first posting through `endDate`.
- **Difference.** `ControlBalance` minus `PartyTotal`.

Balances are debit positive, as in `PartyReport`: a receivable is normally positive and a payable normally negative. The identity
`ControlBalance = PartyTotal + OpeningBalance + PartylessPostings` holds, so `Difference` equals the opening balance plus the party-less
postings. It holds only when the account has no postings before the financial year of `endDate`, because the closing balance starts
from the opening balance while the party totals count postings from the first date.

## Ledger hash

Each posting row has a `Hash` that chains it to the row before it. The hash is the lowercase hex digest of the configured
`HashingAlgorithm` (SHA256 by default) over the UTF-8 bytes of one payload line. The payload is the fields below, joined by `|`:

```
accounting-chain/v2|previous|id|entity id|entry id|posting date|currency id|line id|tax id|post account id|counter account id|side|amount|rate|cost centre id
```

- **Version.** The first field is always `accounting-chain/v2`.
- **Previous.** The hash of the row whose id is one less, when that row exists, is in the current entity and is not soft deleted.
  Otherwise it is the `HashSeed`. A found row with no hash gives an empty field. A context with no signed in entity applies no
  entity check, so the row may belong to any entity.
- **Ids.** The row id, the entity id and the entry id are decimal integers. The line id, tax id and cost centre id are empty when
  they are not set.
- **Posting date.** `yyyy-MM-ddTHH:mm:ss`, formatted with the invariant culture, to the second.
- **Side.** `D` for a debit and `C` for a credit.
- **Amount and rate.** Formatted with the invariant culture as fixed decimal numbers with `ForexScale` places, for example
  `100.0000`.

Rows are hashed in a second save, once their ids exist, so the row id is part of every hash. Changing any field of a posted row,
including its cost centre, makes `HasIntegrityAsync` return false. `PostingHashPayloadAsync` returns the payload of a stored row.

`HashSeed` is required, and posting or verifying fails without it.

## Integrity report

`IntegrityReport.GetAsync(db, entity, start, end, ct)` checks the postings and entries dated from `start` to the end of `end`. It returns
an `IntegrityReportResult` with three lists.

- **HashFailures.** The ids of the period's non-deleted postings whose stored `Hash` does not match the hash computed from the row and
  the hash before it. Each posting is checked by the same test that `HasIntegrityAsync` uses, one row at a time, so the result lists
  per posting rather than a single chain result. An altered field is listed on its own posting. A replaced stored hash is also listed on
  the posting after it, because that posting's check uses the stored hash before it.
- **NumberGaps.** Gaps and duplicates in the entry number sequences of the period. Entry numbers have the form `CODE` and a two digit
  period count, then `/` and a four digit sequence, such as `IN01/0001`. Entries are grouped by kind and by the part up to and including
  the `/` (`Prefix`). Each `NumberGap` is one range of missing sequence numbers from `From` to `To`, both inclusive, between the lowest and
  highest number used in the group, or one repeated number, where `From` equals `To` and `Duplicate` is true. A number with no `/`, or no
  digits after it, is not counted.
- **EntriesWithoutDocuments.** The result of `EntryDocuments.EntriesWithoutDocumentsAsync` for the same dates, posted or not.

Soft deleted entries are excluded from the number sequences, so a deleted entry's number is a gap. Auditors need to see that gap, and it
is not filled, because the next number counts deleted entries too. Entries saved together in one save can receive the same number, and
that shows as a duplicate.

Parties are not part of the ledger hash in this version. The payload has no party field, so a posting's `PartyId` is not covered by
its hash, and changing a party does not affect `HasIntegrityAsync`.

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

## Open items

`OpenItems.GetAsync(db, entity, endDate, type, ct)` lists the entries of the receivable or payable accounts that are dated on or before `endDate` and not fully settled at its end. `type` must be `AccountType.Receivable` or `AccountType.Payable`, and any other type throws an `ArgumentException`. Each `OpenItemRow` has the entry, its party (null when it has none), the due date, the amount, the amount settled by the end of `endDate`, the outstanding amount and the days overdue. The result also carries `Totals`, with the total amount, settled and outstanding.

- **Amounts** are in the reporting currency, as in the aging schedule. Only invoices, bills and journals are items, and a journal that increases what is owed is skipped, as in the account schedule. Receipts and payments settle items but are not listed. Opening balances are not entries and are not listed, so the totals can differ from the aging schedule.
- **Due date** is the entry date plus `LedgerOptions.DefaultCreditTermDays` (30 by default), because entries carry no credit term. Days overdue is the number of days from the due date to `endDate`, and zero when the item is not yet due.
- Rows with a zero outstanding amount are left out. A settlement dated after `endDate` does not reduce the amount.

## Aging by party

`PartyAging.GetAsync(db, entity, endDate, type, ct)` ages the open items of a receivable or payable type (see open items) by party. It returns a `PartyAgingResult` with one `PartyAgingRow` per party that has an open item, ordered by party code, then a row with a null `Party` for the items that have no party. Each row holds the outstanding amount in each bracket, keyed by the bracket label, and the row total. The result also carries the brackets and total across all rows.

- **Brackets** are `LedgerOptions.AgingScheduleBrackets`, the same as the aging schedule. An item's age is the number of days from its entry date to `endDate`, and it falls in the first bracket whose limit is above that age.
- **Outstanding amounts** come from `OpenItems`, so the settlement rules are the same.

## Receivable and payable ledgers

`SubLedger.GetAsync(db, entity, start, end, type, ct)` lists the postings on the entity's accounts of type `Receivable` or `Payable` from `start` to the end of `end`, with one `SubLedgerGroup` per party, in party code order. The postings with no party form the last group, with a null `Party`. Other account types throw `ArgumentException`.

Each group has its `OpeningBalance` (the balance before `start`), `DebitTotal`, `CreditTotal`, `ClosingBalance` and the period's `PartyStatementRow`s, all from `PartyReport`'s statement rows and in the reporting currency. Balances are debit positive, as in `ClosingBalanceAsync`. `ControlTotal` is the sum of the closing balances. Deleted parties keep their groups. Opening `Balance` rows carry no party, so they are in no group, and `ControlTotal` matches the control account only when the account has none.

## Statement of account

`StatementOfAccount.GetAsync(db, party, start, end, ct, account)` returns a `StatementOfAccountResult`: the party's statement from `start` to the end of `end`, the opening and closing balances, the rows (from `PartyReport.StatementAsync`), and the aging of the party's open receivables at `end`. The `account` argument is optional. Pass the receivable account, because without one the balances are the party's total across all accounts, which is zero for balanced entries. The aging is always of the party's open items on receivable accounts, whichever account is given.

## Chart of accounts

`ChartOfAccounts.GetAsync(db, entity, ct)` returns the entity's non-deleted accounts in the order of the account tree, parents before children, with no balances. Each `ChartOfAccountsRow` has the account code (as text), name, account type, category name (null when none), depth (zero for a root), whether it is a group (it has children) and its currency code. Roots are ordered by code, and the children of an account follow it in code order, so a child with a lower code than its parent still comes after the parent.

## Voucher

`Voucher.GetAsync(db, entity, entryId, ct)` lays out one non-deleted entry of the entity as a `VoucherResult`: the entry, its party name and code (null when it has no party), its postings as `VoucherLine`s in posting order, its source documents (from `EntryDocuments.DocumentsOfAsync`), and the debit and credit totals of the postings. An entry that the entity does not have, or that is deleted, throws `EntryNotFound`.

- **Lines** are the entry's postings in the reporting currency, with the account code and name, side, amount, and the cost centre code when the posting has one.
- **Tax** is set only on the postings that carry a tax (`Posting.TaxId`). Those lines have the tax code and the tax amount, which is the posting amount. Other lines have no tax code or amount.
- A balanced entry has equal debit and credit totals.

## Monthly income statement

`MonthlyIncomeStatement.GetAsync(db, entity, yearStart, months, ct)` returns a `MonthlyIncomeStatementResult` for `months` consecutive calendar months from the month of `yearStart`. `MonthLabels` holds a label for each month, such as `Jan 2026`, and `Columns` holds the results of each month, keyed as in `IncomeStatement.Results` (for example `NET_PROFIT`). Each column is one `IncomeStatement` for that month, so the months add up to the statement of the whole period. `months` must be at least one.

## Comparative statements

`ComparativeStatements.BalanceSheetAsync(db, entity, currentEnd, priorEnd, ct)` returns a `ComparativeBalanceSheetResult` with the balance sheet at each end date. `ComparativeStatements.IncomeStatementAsync(db, entity, currentStart, currentEnd, priorStart, priorEnd, ct)` returns a `ComparativeIncomeStatementResult` with the income statement of each period.

`Change` holds current minus prior for each key of the `Totals` and `Results` maps of the statement, and a key that is missing on one side counts as zero. Both sides come from each statement's own `GetSectionsAsync`, so they agree with the statements on their own. Each date or period needs a `Period` for its year, as a single statement does.

## Multi-period balance sheet

`MultiPeriodBalanceSheet.GetAsync(db, entity, endDates, ct)` returns a `MultiPeriodBalanceSheetResult` with the balance sheet at each end date, in the order given. `Labels` holds each end date as `yyyy-MM-dd`, and `Columns` holds one `BalanceSheetResult` per date, each from that statement's own `GetSectionsAsync`. `Keys` lists the totals and results of all the columns, in first-seen order, so a reader can lay out the rows. At least one end date is required.

## Multi-period trial balance

`MultiPeriodTrialBalance.GetAsync(db, entity, endDates, ct)` returns a `MultiPeriodTrialBalanceResult` with a `TrialBalanceResult` for each end date, in the order given, and `Labels` holds each date as `yyyy-MM-dd`. Each column is a `TrialBalance` taken at that date, so its debit and credit totals are the same as a single trial balance at that date. At least one end date is required.

## Multi-period income statement

`MultiPeriodIncomeStatement.GetAsync(db, entity, periods, ct)` takes a list of `(Start, End)` periods and returns a `MultiPeriodIncomeStatementResult` with an `IncomeStatementResult` for each period, in the order given. `Labels` holds each period's start as `yyyy-MM`, and `Keys` lists the totals and results of all the columns, in first-seen order. Each column is an `IncomeStatement` for its own period, so its `NET_PROFIT` matches that statement run alone. At least one period is required.

## Cost centre matrix

`CostCentreMatrix.GetAsync(db, entity, start, end, ct)` returns a `CostCentreMatrixResult` of the revenue and expense accounts by cost centre. `Columns` holds one column per non-deleted cost centre whose own postings, or those of a descendant, fall in the period (ordered by code), then a "No cost centre" column with an empty code. `Rows` holds one row per account with `Cells` keyed by column code and the account's `Total`.

- **Signs** are those of `CostCentreReport`: revenue is credit minus debit, expense is debit minus credit.
- **Roll-up**: a parent's column includes its descendants. `ColumnTotals` are results (revenue minus expense), so a parent's total already includes its children.
- **Totals**: `GrandTotal` is the result of the leaf postings only, so each posting counts once. It is not the sum of `ColumnTotals`, and `Total` on a row is the account's own sum, not the sum of its cells.
- Postings on deleted cost centres are left out.

## Cost centre trend

`CostCentreTrend.GetAsync(db, entity, periods, ct)` returns a `CostCentreTrendResult` with the revenue, expense and result of each cost centre over each `(Start, End)` period, using `CostCentreReport.ResultAsync` for each period. `PeriodLabels` holds each period's start month as `yyyy-MM`. Each row holds one cost centre, parents before children, and one `CostCentreResult` per period in the order given. Figures include descendants, as in `CostCentreReport`. An empty list of periods gives no labels and no rows.

## Profit and loss by party

`PartyProfitAndLoss.GetAsync(db, entity, start, end, ct)` returns a `PartyProfitAndLossResult` with one `PartyProfitAndLossRow` for each party that has postings on revenue or expense accounts in the period. Revenue and expense use the `CostCentreReport` signs, and `Result` is revenue minus expense. `TotalRevenue`, `TotalExpense` and `TotalResult` add up the rows.

- **Order**: revenue descending, then party code. The row for postings without a party comes last, with a null `Party`.
- **Rank** is 1-based among parties with positive revenue, in the order above. Parties with no revenue and the no-party row have a null rank.
- Postings of a deleted party are kept, so the totals agree with the income statement.

## Direct cash flow

`DirectCashFlow.GetAsync(db, entity, start, end, ct)` returns a `DirectCashFlowResult`. Cash means the bank accounts (`AccountType.Bank`), as in the cash flow statement. `Receipts` are debits to bank accounts and `Payments` are credits, in the reporting currency, each grouped into `DirectCashFlowLine`s by the account type of the counter account (`CounterType`, with its label, such as `Receivable`). Lines are ordered by label.

- **Transfers** between bank accounts are left out of both lists, so they net to zero.
- `Net` is total receipts minus total payments. `OpeningCash` and `ClosingCash` come from the bank accounts' balances at the start and end of the period, so `OpeningCash + Net` equals `ClosingCash`.

## Entity hierarchy

An entity can have a parent entity (`ParentId`), and the entities below it are its daughters. `EntityHierarchy.GetAsync(db, root, ct)` returns the root and its non-deleted descendants, depth first, with the daughters of each entity in id order. Each `EntityHierarchyRow` has the entity, its depth below the root (0 for the root), the code of its own currency (null when it has none) and its year start. The root must be the signed-in entity when a user is set (`EntityMismatch`). A parent chain that loops back on itself throws `EntityCycle`.

## Entity summary

`EntitySummary.GetAsync(db, entity, start, end, ct)` returns one `EntitySummaryResult` for an entity, in its own currency. It reuses the statements and balances rather than computing them again. `Cash` is the closing balance of its bank accounts at `end`, `Receivables` and `Payables` are the closing balances of its receivable and payable accounts (payables are normally negative), and `Equity` is `TOTAL_EQUITY` of the balance sheet at `end`. `Revenue`, `Expense` and `NetProfit` come from the income statement from `start` to `end`. `Revenue` is the operating and non-operating revenue, and `Expense` is the operating and non-operating expense, so `Revenue - Expense` equals `NetProfit`. `OpenItemsOutstanding` is the outstanding amount of the open receivables at `end`. The entity must be the signed-in entity when a user is set.

## Group roll-up

`GroupStatements.BalanceSheetAsync(db, root, endDate, ct)` and `GroupStatements.IncomeStatementAsync(db, root, start, end, ct)` sum each statement key over the root and its descendants, using `EntityHierarchy`. Each result has `Totals`, with the keys of `BalanceSheet` or `IncomeStatement`, and `Members`, one `GroupMember` per entity. A member's `Amount` is its total assets for the balance sheet and its net profit for the income statement.

- **Currency.** Every entity of the group must have the same currency code, compared on each entity's own currency. The check runs before any figure is computed, and a mismatch throws `MixedGroupCurrencies`. An entity with no currency throws `MissingReportingCurrency`.
- **No elimination.** Intercompany balances are not eliminated, because no intercompany marker exists yet. The group figures double count intercompany balances, such as a receivable in one entity and the matching payable in another.
- **No signed-in entity.** Each daughter's statement checks the signed-in entity, so a user signed in to any entity gets `EntityMismatch` for a daughter. Run group statements from a context with no signed-in entity.

## Behaviour notes

- **Exception messages** have no trailing space when there is no detail.
- **Opening balances for a period that does not exist** are zero.
- **Tombstones** record the full CLR type name in `SubjectType`.
- **The user is explicit.** It comes from `ILedgerUserContext`, and reports take the entity as an argument.
- **Async throughout**, and `decimal` amounts.
- **Statements are idempotent.** `GetSectionsAsync` starts from empty maps, so calling it twice gives the same figures.
- **Report results are records.** `GetSectionsAsync` and `GetEntriesAsync` return a record built once from the report's maps at the end of the call. The report keeps no public figures: a second call starts again from empty working state.
- **Lines take their entry's entity** when they are not given one.
- **Line checks.** `AddLineAsync` runs the line checks at the call. The synchronous `AddLine` only stages the line, and the same checks run on save.
- **Report text uses `\n` line endings.**
- **Zero amounts in report text print as `0`**, never `-0`.
- **Amounts are hashed at the forex scale.** The ledger hash formats amounts and rates with `ForexScale` decimal places (4 by
  default). Store amounts with at least that many places: a column with fewer places rounds the stored value, so the hash of such
  a row does not verify.
- **Schema.** Postings store `PostAccountId` and `CounterAccountId` for the two sides of a row. Soft-deletable rows carry a
  `DestroyedAt` timestamp, periods have no closing date, and `Tombstones.UserId` is a string. The tables have no database
  defaults or check constraints, and the shipped migration is fixed at forex scale 4 with the `accounting_` prefix.
  Create your own migration for other settings.
- **Hashing.** `HashSeed` has no default, because a library should not ship a known seed. `HashingAlgorithm` accepts MD5, SHA1, SHA256, SHA384, SHA512 and the SHA3 family where the platform has it.
- **Revaluation.** `Revaluation.PrepareBalancesTranslationAsync` returns a `List<Entry>`.
- **Tombstone subject types.** The shipped migration sets `SubjectType` to `Accounting.Models.Entry` on tombstones that name an `Accounting.Entries.*` entry class.
- **Custom prefix and the tombstone rewrite.** In an application-owned migration, call
  `Ahmed.Ledgers.Services.Tombstones.RewriteLegacySubjectTypes(migrationBuilder, TargetModel);` in `Up` after the
  tombstone table exists. EF uses the migration's mapped table and subject-type column. For an existing installation,
  put the call in a new migration so that databases with the previous migration already applied receive it.
  The original entry subclass cannot be inferred afterwards, so leave the data unchanged in `Down`.
  The existing `RewriteLegacySubjectTypesAsync(db)` method remains available for one-off maintenance.
- **Entry side.** `Credited` is fixed by the entry kind and ignored if set. Only `EntryKind.Journal` entries let you choose it, and only they can be `Compound` (other kinds throw `CompoundNotAllowed`).
- **Tombstones** are recorded only when a user is signed in, so there is no row for system actions.
- **Posting is atomic.** `PostAsync` saves and posts inside one database transaction, and an unbalanced entry rolls back.
- **Settlement clean-up.** `AddSettledAsync` replaces an earlier settlement of the same target. `ProcessSettledAsync` writes the
  staged settlements and then clears the staging.
- **Period rates** are checked for duplicates without counting the rate being saved.
- **Postings are not rehashed on update**, and the hash covers rows added in the same save.
- **Culture.** Dates and numbers in report text follow the .NET culture.
- **Aging schedules** are scoped to the entity.
- **Removing a tax** from a line removes only that tax.
- **Default currency rate** takes the latest `ValidFrom` rate.
- **The command is `ledgers-cli`.** The CLI is a separate assembly, so its name does not clash with the library's
  `Ahmed.Ledgers.dll`.

## Status

Test run: 604 total, 604 passed, 0 failed, 0 skipped. The PostgreSQL test runs when `LEDGERS_TEST_POSTGRES` names an empty database, as it does in CI, and is skipped otherwise.
