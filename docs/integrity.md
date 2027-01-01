# Ledger hash and integrity report

How postings are chained together, and how the integrity report checks them.

## Ledger hash

Each posting row has a `Hash` that chains it to the row before it. The hash is the lowercase hex digest of the configured
`HashingAlgorithm` (SHA256 by default) over the UTF-8 bytes of one payload line. The payload is these fields, joined by `|`:

```
accounting-chain/v2|previous|id|entity id|entry id|posting date|currency id|line id|tax id|post account id|counter account id|side|amount|rate|cost centre id
```

- The first field is always `accounting-chain/v2`.
- `previous` is the hash of the row whose id is one less, when that row exists, is in the current entity and is not soft deleted.
  Otherwise it is the `HashSeed`. A found row with no hash gives an empty field. A context with no signed-in entity applies no
  entity check, so the row may belong to any entity.
- The row id, entity id and entry id are decimal integers. The line id, tax id and cost centre id are empty when they are not set.
- The posting date is `yyyy-MM-ddTHH:mm:ss`, formatted with the invariant culture, to the second.
- The side is `D` for a debit and `C` for a credit.
- The amount and rate are fixed decimal numbers with `ForexScale` places, formatted with the invariant culture, for example
  `100.0000`.

Rows are hashed in a second save, once their ids exist, so the row id is part of every hash. Changing any field of a posted row,
including its cost centre, makes `HasIntegrityAsync` return false. `PostingHashPayloadAsync` returns the payload of a stored row.

`HashSeed` is required, and posting or verifying fails without it. Parties are not part of the hash in this version: the payload
has no party field, so changing a posting's `PartyId` does not affect `HasIntegrityAsync`.

The library also protects the entry itself once it is posted. Changing its account, cost centre, party, currency, exchange rate,
date, number, side, compound flag or main account amount through the context throws `PostedEntry` ("Cannot change a posted
Entry"). `Narration` and `Reference` can still be edited, because the postings do not depend on them. The hash covers posting
rows only, so an edit made to an entry row directly in the database, outside the library, is not detected.

## Integrity report

`IntegrityReport.GetAsync(db, entity, start, end, ct)` checks the postings and entries dated from `start` to the end of `end` and
returns an `IntegrityReportResult` with three lists.

- **`HashFailures`** holds the ids of the period's non-deleted postings whose stored `Hash` does not match the hash computed from
  the row and the hash before it. Each posting is checked on its own, by the same test `HasIntegrityAsync` uses, so an altered
  field is listed on its own posting. A replaced stored hash is also listed on the posting after it, because that posting's check
  uses the stored hash before it.
- **`NumberGaps`** holds gaps and duplicates in the entry number sequences of the period. Entry numbers look like `IN01/0001`: the
  kind's code, a two digit period count, a `/`, and a four digit sequence. Entries are grouped by kind and by the part up to and
  including the `/` (`Prefix`). Each `NumberGap` is either a range of missing numbers from `From` to `To` (both inclusive) between
  the lowest and highest number used in the group, or one repeated number, where `From` equals `To` and `Duplicate` is true. A
  number with no `/`, or with no digits after it, is not counted.
- **`EntriesWithoutDocuments`** is the result of `EntryDocuments.EntriesWithoutDocumentsAsync` for the same dates, posted or not.

Soft deleted entries are left out of the number sequences, so a deleted entry's number shows as a gap. Auditors need to see that
gap, so it is not filled: the next number counts deleted entries too.
