# Behaviour notes

Smaller details about how the library behaves, grouped by topic.

## Posting and entries

- Posting is atomic. `PostAsync` saves and posts inside one database transaction, and an unbalanced entry rolls back.
- Lines take their entry's entity when they are not given one.
- `AddLineAsync` runs the line checks at the call. The synchronous `AddLine` only stages the line, and the same checks run on save.
- Removing a tax from a line removes only that tax.
- `AddSettledAsync` replaces an earlier settlement of the same target. `ProcessSettledAsync` writes the staged settlements and then
  clears the staging.
- A period's rates are checked for duplicates without counting the rate being saved.
- The default currency rate is the one with the latest `ValidFrom`.
- Opening balances for a period that does not exist are zero.
- `Revaluation.PrepareBalancesTranslationAsync` returns a `List<Entry>`.

## Hashing

- `HashSeed` has no default, because a library should not ship a known seed. `HashingAlgorithm` accepts MD5, SHA1, SHA256, SHA384,
  SHA512 and the SHA3 family where the platform has it.
- Amounts and rates are hashed at the forex scale, `ForexScale` decimal places (4 by default). Store amounts with at least that many
  places. A column with fewer places rounds the stored value, so the hash of such a row does not verify.
- Postings are not rehashed on update, and the hash covers rows added in the same save.

## Reports

- `GetSectionsAsync` and `GetEntriesAsync` return a record built once from the report's working maps at the end of the call. The
  report keeps no public figures, and a second call starts again from empty working state, so calling a statement twice gives the
  same figures.
- Aging schedules are scoped to the entity.
- Report text uses `\n` line endings, prints zero amounts as `0` (never `-0`), and follows the .NET culture for dates and numbers.

## Users and the recycle bin

- The user is explicit. It comes from `ILedgerUserContext`, and reports take the entity as an argument.
- Tombstones are recorded only when a user is signed in, so there is no row for system actions. They record the full CLR type name
  in `SubjectType`.
- The shipped migration sets `SubjectType` to `Accounting.Models.Entry` on tombstones that name an `Accounting.Entries.*` entry class.
- To apply that rewrite in a migration of your own, such as one with a custom table prefix, call
  `Ahmed.Ledgers.Services.Tombstones.RewriteLegacySubjectTypes(migrationBuilder, TargetModel);` in `Up` after the tombstone table
  exists. EF uses the migration's mapped table and subject-type column. For an existing installation, put the call in a new
  migration so that databases with the previous migration already applied receive it. The original entry subclass cannot be
  inferred afterwards, so leave the data unchanged in `Down`. The `RewriteLegacySubjectTypesAsync(db)` method remains available for
  one-off maintenance.

## Schema and code

- Postings store `PostAccountId` and `CounterAccountId` for the two sides of a row. Soft-deletable rows carry a `DestroyedAt`
  timestamp, periods have no closing date, and `Tombstones.UserId` is a string. The tables have no database defaults or check
  constraints, and the shipped migration is fixed at forex scale 4 with the `accounting_` prefix. Create your own migration for
  other settings.
- Everything is async, and amounts are `decimal`.
- Exception messages have no trailing space when there is no detail.
- The command-line tool is `ledgers-cli`. It is a separate assembly, so its name does not clash with the library's
  `Ahmed.Ledgers.dll`.
