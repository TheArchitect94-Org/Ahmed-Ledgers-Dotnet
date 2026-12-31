# Reports and statements

Every report the library produces, with the arguments it takes and how its figures are worked out.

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
