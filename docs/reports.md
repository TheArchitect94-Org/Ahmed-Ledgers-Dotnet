# Reports and statements

Every report is a static method (or a class) that takes the context, the entity and a date or date range. A range runs from
`start` to the end of `end`.

The four basic statements (`BalanceSheet`, `IncomeStatement`, `CashFlowStatement` and `TrialBalance`) are described in
[Setup and operations](setup.md). This page covers the rest.

## Journal listing

`JournalListing.GetEntriesAsync(db, entity, start, end, kind, ct)` returns the entity's non-deleted entries dated from `start` to
the end of `end`, in `Number` order, each with its postings. `kind` is optional. `DayBookAsync(db, entity, kind, start, end, ct)` is
the same call with the kind first, and gives a day book such as sales or receipts.

Each `JournalEntryRow` carries the entry's details, its `JournalLineRow` postings (amounts in the reporting currency) and its debit and credit totals. `JournalListing.TotalsOf(rows)` gives a listing's total debits and credits, which are equal when every entry balances.

## Extended trial balance

`ExtendedTrialBalance.GetAsync(db, entity, start, end, ct)` returns a row for each non-deleted account with a non-zero opening,
movement or closing balance. The opening balance is at `start`, the debit and credit movements are the postings from `start` to the
end of `end`, and the closing balance is at `end`. Balances are in the reporting currency and debit positive, as in `TrialBalance`. `Totals` gives the debit and
credit totals of each column, and each pair is equal when the ledger balances.

For a range within one financial year the closing balances equal those of `TrialBalance`. Nothing rolls balances forward between years.

`ComparativeTrialBalance.GetAsync(db, entity, currentStart, currentEnd, priorStart, priorEnd, ct)` returns, for each account with a
non-zero closing balance in either period, the closing balance at the end of each period and the change (current minus prior),
with the totals of each column.

## Statement of changes in equity

`EquityStatement.GetAsync(db, entity, start, end, ct)` returns one column per equity account (not per category). Each column has the
account's opening equity at `start`, its movements to the end of `end` (a credit is an increase) and its closing equity at `end`.
Figures are credit positive. `NetProfit` is the `NET_PROFIT` of `IncomeStatement` for the same period, and `ClosingEquity` is the
sum of the columns' closing equity plus that profit.

The statement does not reuse the balance sheet's profit, so the two match only when `start` is the first day of the financial
year that contains `end` and the revenue and expense accounts have no opening balances. Then `ClosingEquity` equals the balance
sheet's `TOTAL_EQUITY` for `end`. Nothing rolls profit forward: the profit of a prior year is in equity only when the application
enters it as opening balances of the equity accounts.

## Tax summary

`TaxSummary.GetAsync(db, entity, start, end, ct)` returns one row per tax of the entity, in id order, with its code, name and rate
and the figures below, in the reporting currency. They come from postings, not from `AppliedTax.Amount`, which is in the entry currency.

- `OutputTax` is the credits, and `InputTax` the debits, posted to the tax's account that carry that tax (`Posting.TaxId`). Other
  postings to the account, such as paying a tax liability, are not counted.
- `NetTax` is `OutputTax` minus `InputTax`.
- `TaxableBase` is the net amount of each line that carries the tax. The lines come from `AppliedTax`, so a zero rated tax has a
  base too. The amount is the postings on the line's own account, signed as a sale (credit) or a purchase (debit), so a tax
  inclusive line gives its net amount. A line with two taxes counts in both.

## Tax detail

`TaxDetail.GetAsync(db, entity, start, end, taxId, ct)` lists the entry lines that carry a tax in the period, one `TaxDetailRow` for
each line and tax, ordered by entry date, entry number and line. `taxId` is optional and limits the rows and totals to one tax.

- `LineNetAmount` is the line's taxable base in the reporting currency, the same amount `TaxSummary` adds up as `TaxableBase`, so a tax's rows sum to its base.
- `TaxAmount` is the tax posted to the tax's account for the line. `Direction` is `Output` when that posting is a credit and `Input`
  when it is a debit. A zero rated tax has no posting, so its direction follows the line: `Output` for a credited (sales) line and
  `Input` otherwise.
- `Totals` has one `TaxDetailTotal` per tax, with the base, output tax and input tax from `TaxSummary`.

## Control account reconciliation

`ControlReconciliation.GetAsync(db, entity, endDate, ct)` returns a `ControlReconciliationRow` for each non-deleted receivable and
payable account that has a closing balance or party-tagged postings, ordered by account code. The columns are in the reporting currency.

- `ControlBalance` is the closing balance at `endDate`, as `ClosingBalanceAsync` gives it.
- `PartyTotal` is the sum of the account's balances over all parties, from `PartyReport.BalancesAsync`.
- `OpeningBalance` is the account's opening balance for the financial year of `endDate`. Opening balances carry no party.
- `PartylessPostings` is the net of the account's postings with no party, from the first posting through `endDate`.
- `Difference` is `ControlBalance` minus `PartyTotal`.

Balances are debit positive, as in `PartyReport`, so a receivable is normally positive and a payable normally negative.
`ControlBalance = PartyTotal + OpeningBalance + PartylessPostings`, so `Difference` equals the opening balance plus the party-less
postings. That holds only when the account has no postings before the financial year of `endDate`, because the closing balance
starts from the opening balance while the party totals count postings from the first date.

## Open items

`OpenItems.GetAsync(db, entity, endDate, type, ct)` lists the entries on receivable or payable accounts that are dated on or before
`endDate` and not fully settled at its end. `type` must be `AccountType.Receivable` or `AccountType.Payable`, and any other type
throws `ArgumentException`. Each `OpenItemRow` has the entry, its party (null when it has none), the due date, the amount, the amount settled, the outstanding amount and the days overdue. `Totals` adds them up.

- Amounts are in the reporting currency, as in the aging schedule. Only invoices, bills and journals are items, and a journal that increases what is owed is skipped, as in the account schedule.
  Receipts and payments settle items but are not listed. Opening balances are not entries and are not listed, so the totals can
  differ from the aging schedule.
- The due date is the entry date plus `LedgerOptions.DefaultCreditTermDays` (30 by default), because entries carry no credit term.
  Days overdue is the number of days from the due date to `endDate`, and zero when the item is not yet due.
- Rows with nothing outstanding are left out, and a settlement dated after `endDate` does not reduce the amount.

## Aging by party

`PartyAging.GetAsync(db, entity, endDate, type, ct)` ages the open items of a receivable or payable type by party. It returns a
`PartyAgingResult` with a `PartyAgingRow` for each party that has an open item, ordered by party code, then a row with a null
`Party` for items that have none. Each row holds the outstanding amount per bracket, keyed by the bracket label, and a total. The result carries the brackets and the overall totals.

The brackets are `LedgerOptions.AgingScheduleBrackets`, as in the aging schedule. An item's age is the number of days from its
entry date to `endDate`, and it falls in the first bracket whose limit is above that age. The outstanding amounts come from
`OpenItems`, so the settlement rules are the same.

## Receivable and payable ledgers

`SubLedger.GetAsync(db, entity, start, end, type, ct)` lists the postings on the entity's `Receivable` or `Payable` accounts from
`start` to the end of `end`, with one `SubLedgerGroup` per party in party code order. The postings with no party form the last
group, with a null `Party`. Other account types throw `ArgumentException`.

Each group has its `OpeningBalance` (the balance before `start`), `DebitTotal`, `CreditTotal`, `ClosingBalance` and the period's
`PartyStatementRow`s, all from `PartyReport`'s statement rows and in the reporting currency. Balances are debit positive, as in `ClosingBalanceAsync`.
`ControlTotal` is the sum of the closing balances. Deleted parties keep their groups. Opening `Balance` rows carry no party, so they
are in no group, and `ControlTotal` matches the control account only when the account has none.

## Statement of account

`StatementOfAccount.GetAsync(db, party, start, end, ct, account)` returns a `StatementOfAccountResult`: the party's statement from
`start` to the end of `end`, the opening and closing balances, the rows (from `PartyReport.StatementAsync`) and the aging of the
party's open receivables at `end`. `account` is optional, but pass the receivable account. Without one, the balances are the
party's total across all accounts, which is zero for balanced entries. The aging is always of the party's open items on receivable
accounts, whichever account you pass.

## Chart of accounts

`ChartOfAccounts.GetAsync(db, entity, ct)` returns the entity's non-deleted accounts in account tree order, parents before
children, with no balances. Each `ChartOfAccountsRow` has the account code (as text), name, type, category (null when none), depth, whether it is a group, and its currency code. Roots are ordered by code and each account's children follow it in code order, so a child with a lower code than its parent still comes after it.

## Voucher

`Voucher.GetAsync(db, entity, entryId, ct)` lays out one non-deleted entry as a `VoucherResult`: the entry, its party name and code
(null when it has none), its postings as `VoucherLine`s in posting order, its source documents (from
`EntryDocuments.DocumentsOfAsync`) and the debit and credit totals of the postings. An entry that the entity does not have, or that
is deleted, throws `EntryNotFound`.

Lines are the entry's postings in the reporting currency, with the cost centre code when the posting has one. The tax code and amount are set only on postings that carry a tax (`Posting.TaxId`).

## Monthly income statement

`MonthlyIncomeStatement.GetAsync(db, entity, yearStart, months, ct)` returns a `MonthlyIncomeStatementResult` for `months`
consecutive calendar months from the month of `yearStart`. `months` must be at least one. `MonthLabels` holds a label for each
month, such as `Jan 2026`, and `Columns` holds each month's results, keyed as in `IncomeStatement.Results` (for example
`NET_PROFIT`). Each column is an `IncomeStatement` for that month, so the months add up to the statement of the whole period.

## Comparative statements

`ComparativeStatements.BalanceSheetAsync(db, entity, currentEnd, priorEnd, ct)` returns a `ComparativeBalanceSheetResult` with the
balance sheet at each end date.
`ComparativeStatements.IncomeStatementAsync(db, entity, currentStart, currentEnd, priorStart, priorEnd, ct)` returns a
`ComparativeIncomeStatementResult` with the income statement of each period.

`Change` holds current minus prior for each key of the statement's `Totals` and `Results` maps, and a key missing on one side
counts as zero. Both sides come from each statement's own `GetSectionsAsync`, so they agree with the statements run alone. Each
date or period needs a `Period` for its year, as a single statement does.

## Multi-period statements

Each of these takes at least one date or period, and each column comes from the statement's own `GetSectionsAsync`, so it matches
that statement run alone.

`MultiPeriodBalanceSheet.GetAsync(db, entity, endDates, ct)` returns a `MultiPeriodBalanceSheetResult` with a `BalanceSheetResult`
for each end date, in the order given. `Labels` holds each date as `yyyy-MM-dd`, and `Keys` lists the totals and results of all
columns in first-seen order, so a reader can lay out the rows.

`MultiPeriodTrialBalance.GetAsync(db, entity, endDates, ct)` returns a `MultiPeriodTrialBalanceResult` with a `TrialBalanceResult`
for each end date, labelled the same way. Each column is a `TrialBalance` at that date.

`MultiPeriodIncomeStatement.GetAsync(db, entity, periods, ct)` takes a list of `(Start, End)` periods and returns a
`MultiPeriodIncomeStatementResult` with an `IncomeStatementResult` for each, in the order given. `Labels` holds each period's start
as `yyyy-MM`, and `Keys` lists the totals and results of all columns in first-seen order.

## Cost centre matrix

`CostCentreMatrix.GetAsync(db, entity, start, end, ct)` returns a `CostCentreMatrixResult` of the revenue and expense accounts by
cost centre. `Columns` has one column for each non-deleted cost centre whose own postings, or a descendant's, fall in the period
(ordered by code), then a "No cost centre" column with an empty code. `Rows` has one row per account, with `Cells` keyed by column
code and the account's `Total`.

- Signs are those of `CostCentreReport`: revenue is credit minus debit, and expense is debit minus credit.
- A parent's column includes its descendants. `ColumnTotals` are results (revenue minus expense), so a parent's total already
  includes its children.
- `GrandTotal` is the result of the leaf postings only, so each posting counts once. It is not the sum of `ColumnTotals`, and a
  row's `Total` is the account's own sum, not the sum of its cells.
- Postings on deleted cost centres are left out.

## Cost centre trend

`CostCentreTrend.GetAsync(db, entity, periods, ct)` returns a `CostCentreTrendResult` with the revenue, expense and result of each
cost centre over each `(Start, End)` period, using `CostCentreReport.ResultAsync` for each. `PeriodLabels` holds each period's start
month as `yyyy-MM`. Each row is one cost centre, parents before children, with one `CostCentreResult` per period in the order
given. Figures include descendants, as in `CostCentreReport`. An empty list of periods gives no labels and no rows.

## Profit and loss by party

`PartyProfitAndLoss.GetAsync(db, entity, start, end, ct)` returns a `PartyProfitAndLossResult` with a `PartyProfitAndLossRow` for
each party that has postings on revenue or expense accounts in the period. Revenue and expense use the `CostCentreReport` signs, and
`Result` is revenue minus expense. `TotalRevenue`, `TotalExpense` and `TotalResult` add up the rows.

Rows are ordered by revenue descending, then party code, and the row for postings without a party comes last, with a null `Party`.
`Rank` is 1-based among the parties with positive revenue, in that order. Parties with no revenue, and the no-party row, have a null
rank. Postings of a deleted party are kept, so the totals agree with the income statement.

## Direct cash flow

`DirectCashFlow.GetAsync(db, entity, start, end, ct)` returns a `DirectCashFlowResult`. Cash means the bank accounts
(`AccountType.Bank`), as in the cash flow statement. `Receipts` are debits to bank accounts and `Payments` are credits, in the reporting currency. Each is
grouped into `DirectCashFlowLine`s by the account type of the counter account (`CounterType`, with its label, such as
`Receivable`) and ordered by label.

Transfers between bank accounts are left out of both lists, so they net to zero. `Net` is total receipts minus total payments.
`OpeningCash` and `ClosingCash` come from the bank accounts' balances at the start and end of the period, so `OpeningCash + Net`
equals `ClosingCash`.

## Entity hierarchy

An entity can have a parent entity (`ParentId`), and the entities below it are its daughters. 
`EntityHierarchy.GetAsync(db, root, ct)` returns the root and its non-deleted descendants, depth first, with each entity's daughters in id order. Each `EntityHierarchyRow` has the entity, its depth below the root, its own currency code (null when it has none) and its year start. The root must be the signed-in entity when a user is set (`EntityMismatch`). A parent chain that loops
back on itself throws `EntityCycle`.

## Entity summary

`EntitySummary.GetAsync(db, entity, start, end, ct)` returns an `EntitySummaryResult` for one entity, in its own currency. It
reuses the statements and balances rather than computing them again.

- `Cash` is the closing balance of its bank accounts at `end`.
- `Receivables` and `Payables` are the closing balances of its receivable and payable accounts (payables are normally negative).
- `Equity` is `TOTAL_EQUITY` of the balance sheet at `end`.
- `Revenue`, `Expense` and `NetProfit` come from the income statement from `start` to `end`. `Revenue` is operating plus non
  operating revenue and `Expense` is operating plus non operating expense, so `Revenue - Expense` equals `NetProfit`.
- `OpenItemsOutstanding` is the outstanding amount of the open receivables at `end`.

The entity must be the signed-in entity when a user is set.

## Group roll-up

`GroupStatements.BalanceSheetAsync(db, root, endDate, ct)` and `GroupStatements.IncomeStatementAsync(db, root, start, end, ct)` sum
each statement key over the root and its descendants, using `EntityHierarchy`. Each result has `Totals`, with the keys of
`BalanceSheet` or `IncomeStatement`, and `Members`, one `GroupMember` per entity. A member's `Amount` is its total assets for the
balance sheet and its net profit for the income statement.

- **Currency.** Every entity of the group must have the same currency code, compared on each entity's own currency. The check
  runs before any figure is computed, and a mismatch throws `MixedGroupCurrencies`. An entity with no currency throws
  `MissingReportingCurrency`.
- **No elimination.** Intercompany balances are not eliminated, because no intercompany marker exists yet. The group figures
  double count them, such as a receivable in one entity and the matching payable in another.
- **No signed-in entity.** Each daughter's statement checks the signed-in entity, so a user signed in to any entity gets
  `EntityMismatch` for a daughter. Run group statements from a context with no signed-in entity.
