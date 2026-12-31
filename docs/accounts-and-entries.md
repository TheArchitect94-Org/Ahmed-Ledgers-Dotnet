# Accounts and entries

The rules for entry kinds, the account tree, cost centres, parties and source documents. Rules that the library enforces are
followed by the exception that reports a breach, in parentheses.

## Entry kinds

An entry is one `Entry` class. You pass its kind to the constructor, and a two letter code for the kind is stored in the
`entry_kind` column. The kinds are `CashSale`, `Invoice`, `CreditNote`, `Receipt`, `CashPurchase`, `Bill`, `DebitNote`, `Payment`,
`Contra` and `Journal`.

`EntryKindRegistry` holds the fixed rules of each kind: `For(kind)` returns its `EntryKindDefinition`, and `All` lists them in enum
order. A definition gives the code, the side of the main account (none for `Journal`, which chooses its side), the account types
allowed for the main account and for lines (empty means any type), whether the kind allows tax, compound posting, settling and
being settled, and its posting rule.

`Credited` is fixed by the kind and ignored if you set it. Only `Journal` entries let you choose it, and only they can be
`Compound` (other kinds throw `CompoundNotAllowed`).

## Account hierarchy

An account can name a parent account (`ParentAccountId`).

- The parent must belong to the same entity and have the same `AccountType` and `CurrencyId` as its child. Once an account has
  children, its type and currency can no longer change.
- An account cannot be its own parent, and a cycle in the parent chain is refused (`AccountCycle`).
- A parent that already has postings, balances, entries or entry lines cannot gain a child.
- A group is an account with at least one non-deleted child. A group cannot be an entry's main account or a line account, and
  cannot receive a `Balance` (`GroupAccount`).
- An account with non-deleted children cannot be soft deleted (`HangingChildAccounts`).

`AccountTree.ChartAsync` returns an entity's non-deleted accounts, parents before children, with each one's depth. A group's
closing balances, per currency, are the sum of its descendants'. `AccountTree.DescendantIdsAsync` returns the ids of an account's
descendants.

## Cost centres

A cost centre is a reporting segment of an entity. It has a `Code`, a `Name`, an `IsActive` flag (true by default) and an optional
parent (`ParentCostCentreId`).

- The code is unique among the entity's non-deleted cost centres, ignoring case (`DuplicateCostCentreCode`).
- A parent must exist, be non-deleted and belong to the same entity (`InvalidParentCostCentre`). A cost centre cannot be its own
  parent, and a cycle is refused (`CostCentreCycle`). A parent given through the navigation in the same save is handled. The tree
  has no posting rules, so a cost centre with children can still take postings directly.
- Entries and lines may name a cost centre: `Entry.CostCentreId` for the main account and `EntryLine.CostCentreId` for a line's
  account. `LedgerOptions.CostCentreRequiredFor` lists the account types whose entries and lines must name one
  (`CostCentreRequired`). A cost centre that is set must belong to the entity, be non-deleted and be active
  (`InvalidCostCentre`). Inactive cost centres stay valid on rows that were already saved.
- Each posting row takes the cost centre of its own side: the entry's for the main account, the line's for the line account. Tax
  control rows and a settlement's forex account rows carry none.
- A cost centre can be soft deleted unless postings use it (`CostCentreInUse`) or it has non-deleted children
  (`HangingChildCostCentres`).

`CostCentreReport.ResultAsync(db, entity, start, end, ct)` returns each non-deleted cost centre, parents before children, with its
`Depth`, `Revenue`, `Expense` and `Result`, counting postings from `start` to the end of `end`. Revenue is credits minus debits on
operating and non operating revenue accounts. Expense is debits minus credits on direct, operating, overhead and other expense
accounts. Result is revenue minus expense. Each figure includes all the cost centre's descendants, and postings without a cost
centre are not reported.

## Parties

A party is a person or organisation that entries and postings can be tagged with, such as a customer or a supplier. `Party` has a
`Code`, a `Name`, a `Kind`, the optional `TaxNumber`, `Email` and `Phone`, and an `IsActive` flag (true by default). The parties
of an entity form a flat list with no hierarchy.

- `Kind` is a `PartyKind`: `Person`, `Organisation` or `Other`. There is no default. A party whose kind is `Undefined` (the zero
  value) is refused (`MissingPartyKind`), and so is an entry whose party has an undefined kind.
- The code and name are required (`InvalidParty`). The code is unique among the entity's non-deleted parties, ignoring case
  (`DuplicatePartyCode`).
- `Entry.PartyId` is optional. `LedgerOptions.PartyRequiredFor` lists the account types that need a party: an entry needs one when
  its main account has such a type, or when it has a line on such an account (`PartyRequired`). Lines have no party of their own
  and take their entry's.
- A party on an entry must belong to the entity and be non-deleted (`InvalidParty`). An inactive party is refused when an entry is
  added or its party is changed. Entries saved earlier keep their party and still verify.
- Every posting row takes the entry's party in `Posting.PartyId`, including a settlement's forex rows.
- A settlement must use exactly the same party, or no party, as the entry it settles and the entry it clears
  (`InvalidSettlementParty`). A party matches only the same party, and no party matches only no party. So a party-less invoice
  cannot be settled by a receipt that has a party, and two party-less entries can be settled together. A settlement that clears
  an opening balance is not checked, because a balance has no party.
- A party can be soft deleted unless postings use it, including soft deleted posting rows (`PartyInUse`).

### Party reports

`PartyReport.StatementAsync(db, party, start, end, ct, account)` returns the party's postings from `start` to the end of `end`, with the opening balance (before `start`), the closing balance, and a row per posting with a running balance. The `account` argument is optional. With an account, the rows and balances are
that account's. Without one, the rows are all of the party's postings and the balances are the total of its net amounts across
all accounts. A balanced entry nets to zero, so a statement without an account normally shows zero balances.

`PartyReport.BalancesAsync(db, entity, endDate, ct)` returns a `PartyAccountBalance` for each non-deleted party and each account it
has postings on, at the end of `endDate`, when that balance is not zero. The balance is the party's debits minus credits on that
account, so a positive balance is a debit balance and a negative one is a credit balance. Results are ordered by party code, then
account name.

Every posting that carries a party counts, on any account. A sale therefore gives a party a receivable balance and a revenue
balance, and the two offset in the party's total. Opening balances carry no party and are not part of party balances.

## Source documents

A source document (`SourceDocument`) is a reference to a file that supports entries, such as a supplier's invoice or a receipt.
The library stores the reference, never the file.

- `Kind` is required and is a `DocumentKind`: `Invoice`, `Receipt`, `Statement`, `Contract`, `Voucher` or `Other`
  (`MissingDocumentKind`).
- `Number` is the document's own number, for example the supplier's invoice number. `DocumentDate` is stored to the second.
  `Notes` is free text.
- The location is a URI or file path, required after trimming and at most 2048 characters (`InvalidSourceDocument`).
- `ContentHash` is optional. When set it must be the SHA-256 digest of the file as 64 hexadecimal characters. Uppercase is
  accepted and stored in lowercase, and anything else is refused (`InvalidContentHash`).

Documents are linked to entries through `EntryDocument` rows. An entry has zero or more documents, and a document can support
several entries, but only once per entry (`DuplicateDocumentLink`). A document and its link must belong to the entity of the
entry (`InvalidSourceDocument`).

Documents are not part of the posting rules and do not enter the ledger hash. A link can be added to a posted entry, so evidence
can come later, but a link cannot be removed from a posted entry (`PostedEntry`, "Cannot remove documents from a posted Entry").
Removing a link from an unposted entry soft deletes it, and the document can be linked again. A document can be soft deleted only
when no entry links to it (`DocumentInUse`), and it is recycled like other segregated records.

Three helpers in `EntryDocuments` answer the common questions:

- `DocumentsOfAsync(db, entryId, ct)` returns an entry's non-deleted documents, by document date then id.
- `EntriesUsingAsync(db, documentId, ct)` returns the non-deleted entries that link to a document.
- `EntriesWithoutDocumentsAsync(db, entity, start, end, ct)` returns the entity's non-deleted entries dated from `start` to the end
  of `end` that have no document. It is the missing evidence list for audit.
