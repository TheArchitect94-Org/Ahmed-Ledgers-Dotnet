# Accounts and entries

The rules for entry kinds, the account tree, cost centres, parties and source documents.

## Entry kinds

An entry is one `Entry` class. Its kind is passed to the constructor and stored as a two letter code in the `entry_kind` column.
`EntryKindRegistry` holds the fixed rules of each kind: `For(kind)` returns its `EntryKindDefinition`, and `All` lists them in enum
order. A definition gives the code, the side of the main account (none for `Journal`, which chooses its side), the account types
allowed for the main account and for lines (empty means any type), whether the kind allows tax, compound posting, settling and
being settled, and its posting rule.

The kinds are `CashSale`, `Invoice`, `CreditNote`, `Receipt`, `CashPurchase`, `Bill`, `DebitNote`, `Payment`, `Contra` and `Journal`.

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
