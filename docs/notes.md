# Behaviour notes

Smaller details about how the library behaves.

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
