# Ledger hash and integrity report

How postings are chained together and how the integrity report checks them.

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
