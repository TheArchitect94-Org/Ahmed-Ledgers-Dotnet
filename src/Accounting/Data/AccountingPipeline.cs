using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Data;

/// <summary>
/// The save pipeline. Before a save it processes every pending change, in dependency order, the way upstream's
/// model <c>save()</c> and <c>delete()</c> methods do: defaults, validation, numbering, staged line items and
/// assignments, balance conversion, soft deletes and recycling. A change it adds (a default rate, a line item, a
/// forex row) is processed in the same pass.
/// </summary>
public static class AccountingPipeline
{    private static readonly TransactionType[] BalanceTypes = [TransactionType.IN, TransactionType.BL, TransactionType.JN];

    /// <summary>Processes all pending changes of the context, including those that processing adds.</summary>
    internal static async Task PrepareAsync(AccountingDbContext db, CancellationToken ct)
    {
        var handled = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var pass = 0; ; pass++)
        {
            db.ChangeTracker.DetectChanges();
            var pending = db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                            || (e.State == EntityState.Unchanged && e.Entity is Transaction { StagedLineItems.Count: > 0 }))
                .Where(e => !handled.Contains(e.Entity))
                .OrderBy(e => Rank(e.Entity))
                .ToList();

            if (pending.Count == 0)
            {
                return;
            }

            foreach (var entry in pending)
            {
                handled.Add(entry.Entity);
                await ProcessAsync(db, entry, ct);
            }

            if (pass > 1000)
            {
                throw new InvalidOperationException("The save pipeline did not settle after 1000 passes.");
            }
        }
    }

    /// <summary>Dependencies come before the records that use them: entities, then accounts, then transactions and their lines.</summary>
    private static int Rank(object entity) => entity switch
    {
        Entity => 0,
        Currency => 1,
        ExchangeRate => 2,
        Category => 3,
        Account => 4,
        Vat => 5,
        ReportingPeriod => 6,
        ClosingRate => 7,
        Balance => 8,
        Transaction => 9,
        LineItem => 10,
        AppliedVat => 11,
        Assignment => 12,
        Ledger => 13,
        ClosingTransaction => 14,
        RecycledObject => 15,
        _ => 16,
    };

    private static async Task ProcessAsync(AccountingDbContext db, EntityEntry entry, CancellationToken ct)
    {
        var now = Periods.ToSecond(DateTime.Now);

        if (entry.State == EntityState.Deleted)
        {
            if (!await HandleDeleteAsync(db, entry, now, ct))
            {
                return; // A hard delete (not a soft deletable record).
            }

            // The soft delete is saved as an update. Its checks are done; do not re-validate.
            return;
        }

        if (entry.State == EntityState.Added)
        {
            if (entry.Entity is AccountingModel added)
            {
                added.CreatedAt = now;
                added.UpdatedAt = now;
            }

            if (entry.Entity is SegregatedModel segregated && segregated.EntityId == 0)
            {
                segregated.EntityId = db.ResolveEntityId(0);
            }
        }
        else if (entry.Entity is AccountingModel modified)
        {
            modified.UpdatedAt = now;
        }

        switch (entry.Entity)
        {
            case Entity entity:
                ValidateEntity(db, entity);
                break;
            case ExchangeRate rate:
                rate.Rate = Math.Abs(rate.Rate);
                break;
            case Account account:
                await ProcessAccountAsync(db, entry, account, ct);
                break;
            case Vat vat:
                await ProcessVatAsync(db, vat, ct);
                break;
            case LineItem lineItem:
                await ProcessLineItemAsync(db, entry, lineItem, ct);
                break;
            case Transaction transaction:
                await ProcessTransactionAsync(db, entry, transaction, ct);
                break;
            case Balance balance:
                await ProcessBalanceAsync(db, entry, balance, ct);
                break;
            case ClosingRate closingRate:
                await ProcessClosingRateAsync(db, closingRate, ct);
                break;
            case Assignment assignment:
                await ProcessAssignmentAsync(db, entry, assignment, ct);
                break;
        }
    }

    // ---- Soft deletes and recycling -------------------------------------------------------------

    /// <summary>
    /// Runs the checks of a delete and turns it into a soft delete. A soft delete of a recyclable record records a
    /// <see cref="RecycledObject"/>, unless the record was destroyed (force deleted). Returns false for hard deletes.
    /// </summary>
    private static async Task<bool> HandleDeleteAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        if (entry.Entity is not SoftDeletableModel softDeletable)
        {
            return false;
        }

        switch (entry.Entity)
        {
            case Transaction transaction:
                await CheckTransactionDeleteAsync(db, transaction, now, ct);
                break;
            case Account account:
                var closing = await AccountBalances.ClosingBalanceAsync(db, account, null, null, ct);
                var entityCurrency = (await db.RequireEntityAsync(account.EntityId, ct)).CurrencyId ?? 0;
                if (closing.GetValueOrDefault(entityCurrency) != 0)
                {
                    throw new HangingTransactions();
                }

                break;
        }

        softDeletable.DeletedAt = now;
        softDeletable.UpdatedAt = now;
        entry.State = EntityState.Modified;

        // An entity has no entity of its own, so its recycle record is kept by the entity of the user who deleted it
        var recycledBy = entry.Entity switch
        {
            Entity self => db.CurrentEntityId ?? self.Id,
            SegregatedModel segregated => segregated.EntityId,
            _ => (long?)null,
        };
        // Recycling only functions when a user is signed in
        if (softDeletable.DestroyedAt is null && db.CurrentUserId is not null && recycledBy is { } recyclerEntityId && IsRecyclable(entry.Entity))
        {
            db.RecycledObjects.Add(new RecycledObject
            {
                EntityId = recyclerEntityId,
                UserId = db.CurrentUserId,
                RecyclableId = softDeletable.Id,
                RecyclableType = entry.Entity.GetType().FullName ?? entry.Entity.GetType().Name,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        return true;
    }

    /// <summary>Transactions that clear others, or are posted, cannot be deleted. Their clearances are removed.</summary>
    private static async Task CheckTransactionDeleteAsync(AccountingDbContext db, Transaction transaction, DateTime now, CancellationToken ct)
    {
        if (await db.Assignments.AnyAsync(a => a.TransactionId == transaction.Id, ct))
        {
            throw new HangingClearances();
        }

        if (await db.IsPostedAsync(transaction.Id, ct))
        {
            throw new PostedTransaction("delete");
        }

        await db.Unscoped<Assignment>()
            .Where(a => a.ClearedId == transaction.Id && a.ClearedType == ClearableType.Transaction && a.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletedAt, now), ct);
    }

    /// <summary>Records that are not recycled: ledger rows and assignments are soft deleted without a recycle record.</summary>
    private static bool IsRecyclable(object entity) => entity is not (Ledger or Assignment or AppliedVat or RecycledObject);

    // ---- Entities, currencies, accounts ----------------------------------------------------------

    private static void ValidateEntity(AccountingDbContext db, Entity entity)
    {
        var options = db.AccountingOptions;
        if (string.IsNullOrEmpty(entity.Locale))
        {
            entity.Locale = options.Locales[0];
        }
        else if (!options.Locales.Contains(entity.Locale))
        {
            throw new UnconfiguredLocale(entity.Locale);
        }
    }

    private static async Task ProcessAccountAsync(AccountingDbContext db, EntityEntry entry, Account account, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(account.EntityId, ct);

        if (account.CurrencyId == 0)
        {
            account.CurrencyId = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        }

        if (!Enum.IsDefined(account.AccountType))
        {
            throw new MissingAccountType();
        }

        var typeChanged = entry.State == EntityState.Modified
            && entry.OriginalValues.GetValue<AccountType>(nameof(Account.AccountType)) != account.AccountType;
        if (account.Code == 0 || typeChanged)
        {
            // The count includes soft deleted accounts and, for a type change, the account itself, as upstream does.
            var count = await db.Accounts.IgnoreQueryFilters()
                .CountAsync(a => a.EntityId == account.EntityId && a.AccountType == account.AccountType, ct);
            var baseCode = options.AccountCodes.GetValueOrDefault(account.AccountType);
            account.Code = baseCode + count + 1;
        }

        if (account.CategoryId is { } categoryId)
        {
            var category = await db.Unscoped<Category>().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
            if (category is not null && category.CategoryType != account.AccountType)
            {
                throw new InvalidCategoryType(Label(options, account.AccountType), Label(options, category.CategoryType));
            }
        }

        account.Name = UpperFirst(account.Name);
    }

    private static async Task ProcessVatAsync(AccountingDbContext db, Vat vat, CancellationToken ct)
    {
        vat.Rate = Math.Abs(vat.Rate);
        if (vat.Rate == 0)
        {
            vat.AccountId = null;
            vat.Account = null;
            return;
        }

        if (vat.AccountId is null)
        {
            throw new MissingVatAccount(vat.Rate);
        }

        var account = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == vat.AccountId, ct)
            ?? throw new MissingAccount("Vat");
        if (account.AccountType != AccountType.Control)
        {
            throw new InvalidAccountType("Vat", Label(db.AccountingOptions, AccountType.Control));
        }
    }

    private static string UpperFirst(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    // ---- Line items and VAT ---------------------------------------------------------------------

    private static async Task ProcessLineItemAsync(AccountingDbContext db, EntityEntry entry, LineItem lineItem, CancellationToken ct)
    {
        if (lineItem.Amount < 0)
        {
            throw new NegativeAmount("LineItem");
        }

        if (lineItem.Quantity < 0)
        {
            throw new NegativeQuantity();
        }

        if (entry.State == EntityState.Modified && lineItem.TransactionId is { } transactionId
            && HasChangedValues(entry) && await db.IsPostedAsync(transactionId, ct))
        {
            throw new PostedTransaction("change a LineItem of");
        }

        if (lineItem.HasStagedVatChanges && lineItem.Id != 0 && await db.Ledgers.AnyAsync(l => l.LineItemId == lineItem.Id, ct))
        {
            throw new PostedTransaction(lineItem.StagedAdditions.Count > 0 ? "add Vat to" : "remove Vat from");
        }

        await SyncVatsAsync(db, lineItem, ct);
    }

    /// <summary>Whether any value other than the timestamps changed.</summary>
    private static bool HasChangedValues(EntityEntry entry) =>
        entry.Properties.Any(p => p.IsModified && p.Metadata.Name is not ("UpdatedAt" or "CreatedAt"));

    /// <summary>
    /// Makes the line's applied VATs match its VATs (its applied VATs, less staged removals, plus staged additions), with
    /// their amounts computed from the line's amount, quantity and rules. Consumes the staged changes.
    /// </summary>
    internal static async Task SyncVatsAsync(AccountingDbContext db, LineItem lineItem, CancellationToken ct)
    {
        if (lineItem.Id != 0 && db.Entry(lineItem).State != EntityState.Detached
            && !db.Entry(lineItem).Collection(l => l.AppliedVats).IsLoaded)
        {
            await db.AppliedVats.Include(a => a.Vat).Where(a => a.LineItemId == lineItem.Id).ToListAsync(ct);
        }

        var existing = lineItem.AppliedVats.ToList();
        foreach (var applied in existing.Where(a => a.Vat is null))
        {
            applied.Vat = await db.Unscoped<Vat>().FirstAsync(v => v.Id == applied.VatId, ct);
        }

        var removed = lineItem.StagedRemovals;
        foreach (var applied in existing.Where(a => removed.Contains(a.VatId)))
        {
            lineItem.AppliedVats.Remove(applied);
            db.AppliedVats.Remove(applied);
        }

        var vats = existing
            .Where(a => a.Vat is not null && !removed.Contains(a.VatId))
            .OrderBy(a => a.Id)
            .Select(a => a.Vat!)
            .ToList();
        foreach (var added in lineItem.StagedAdditions)
        {
            if (vats.All(v => v.Id != added.Id))
            {
                vats.Add(added);
            }
        }

        foreach (var (vat, amount) in VatCalculator.Compute(lineItem, vats))
        {
            var row = lineItem.AppliedVats.FirstOrDefault(a => a.VatId == vat.Id);
            if (row is null)
            {
                lineItem.AppliedVats.Add(new AppliedVat { VatId = vat.Id, Vat = vat, Amount = amount });
            }
            else
            {
                row.Amount = amount;
            }
        }

        lineItem.ClearStagedVats();
    }

    // ---- Transactions ----------------------------------------------------------------------------

    private static async Task ProcessTransactionAsync(AccountingDbContext db, EntityEntry entry, Transaction transaction, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(transaction.EntityId, ct);

        // Main account. The subtype's rule runs first, as in upstream; a missing account fails it.
        var account = transaction.AccountId == 0
            ? null
            : transaction.Account is { } loadedAccount && loadedAccount.Id == transaction.AccountId
                ? loadedAccount
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == transaction.AccountId, ct);
        transaction.ValidateMainAccount(account!, options);
        if (account is null)
        {
            throw new MissingAccount(Rules.TypeLabel(db.AccountingOptions, transaction.TransactionType));
        }

        transaction.Account = account;

        // Exchange rate and currency.
        if (transaction.ExchangeRateId == 0 && transaction.ExchangeRate is null)
        {
            transaction.ExchangeRate = await db.FindOrAddDefaultRateAsync(entity, ct);
        }
        else if (transaction.ExchangeRate is null)
        {
            transaction.ExchangeRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == transaction.ExchangeRateId, ct);
        }

        if (transaction.CurrencyId == 0)
        {
            transaction.CurrencyId = transaction.ExchangeRate!.CurrencyId;
        }

        // Date and reporting period.
        transaction.TransactionDate = Periods.ToSecond(transaction.TransactionDate);
        var period = await db.GetPeriodAsync(transaction.TransactionDate, entity, ct);
        if (entity.PeriodStartFor(transaction.TransactionDate) == transaction.TransactionDate)
        {
            throw new InvalidTransactionDate();
        }

        if (period.Status == PeriodStatus.Closed)
        {
            throw new ClosedReportingPeriod(period.CalendarYear);
        }

        if (period.Status == PeriodStatus.Adjusting && transaction.TransactionType != TransactionType.JN)
        {
            throw new AdjustingReportingPeriod(Rules.TypeLabel(db.AccountingOptions, TransactionType.JN));
        }

        var reportingCurrency = entity.CurrencyId ?? 0;
        if (options.SingleCurrency.Contains(account.AccountType)
            && account.CurrencyId != transaction.CurrencyId
            && transaction.CurrencyId != reportingCurrency)
        {
            throw new InvalidCurrency("Transaction", Labels.Account(options, account, true));
        }

        if (transaction.CurrencyId == 0)
        {
            transaction.CurrencyId = account.CurrencyId;
        }

        if (string.IsNullOrEmpty(transaction.TransactionNo))
        {
            transaction.TransactionNo = await NextTransactionNumberAsync(db, transaction.TransactionType, transaction.TransactionDate, period, entity, ct);
        }

        transaction.ValidateBeforeSave(options);

        await FlushLineItemsAsync(db, transaction, ct);
    }

    /// <summary>
    /// The next transaction number of a type on a date, as upstream's <c>Transaction::transactionNo</c> gives it. The period
    /// and entity are those of the date. The entity defaults to the context's entity.
    /// </summary>
    public static async Task<string> TransactionNumberAsync(AccountingDbContext db, TransactionType type, DateTime date,
        Entity? entity = null, CancellationToken ct = default)
    {
        var owner = await db.RequireEntityAsync(db.ResolveEntityId(entity?.Id ?? 0), ct);
        var period = await db.GetPeriodAsync(date, owner, ct);
        return await NextTransactionNumberAsync(db, type, date, period, owner, ct);
    }

    /// <summary>
    /// The next transaction number of the type in the period: the type code, the two digit period count, a slash and a
    /// four digit sequence. The sequence counts soft deleted transactions too, as upstream does.
    /// </summary>
    internal static async Task<string> NextTransactionNumberAsync(AccountingDbContext db, TransactionType type, DateTime date,
        ReportingPeriod period, Entity entity, CancellationToken ct)
    {
        var code = type.ToString();
        var start = entity.PeriodStartFor(date);
        var end = Periods.EndOfDay(entity.PeriodEndFor(date));
        var count = await db.Transactions.IgnoreQueryFilters()
            .Where(t => t.EntityId == entity.Id
                        && EF.Property<string>(t, "transaction_type") == code
                        && t.TransactionDate >= start
                        && t.TransactionDate <= end)
            .CountAsync(ct);
        return $"{code}{period.PeriodCount:00}/{count + 1:0000}";
    }

    /// <summary>Validates the staged line items, then moves them onto the transaction to be saved.</summary>
    private static async Task FlushLineItemsAsync(AccountingDbContext db, Transaction transaction, CancellationToken ct)
    {
        if (transaction.StagedLineItems.Count == 0)
        {
            return;
        }

        var options = db.AccountingOptions;
        var posted = transaction.Id != 0 && await db.IsPostedAsync(transaction.Id, ct);

        foreach (var item in transaction.StagedLineItems.ToList())
        {
            var lineAccount = item.Account is { } loaded && loaded.Id == item.AccountId
                ? loaded
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == item.AccountId, ct)
                  ?? throw new MissingAccount(Rules.TypeLabel(db.AccountingOptions, transaction.TransactionType) + " LineItem");

            if (options.SingleCurrency.Contains(lineAccount.AccountType) && lineAccount.CurrencyId != transaction.CurrencyId)
            {
                throw new InvalidCurrency("Transaction", Labels.Account(db.AccountingOptions, lineAccount, true));
            }

            if (posted)
            {
                throw new PostedTransaction("add LineItem to");
            }

            if (item.AccountId == transaction.AccountId)
            {
                throw new RedundantTransaction();
            }

            transaction.ValidateLineItemAccount(lineAccount, options);
            item.Account = lineAccount;
            item.AccountId = lineAccount.Id;

            // A line item belongs to its transaction's entity, as the transaction does
            if (item.EntityId == 0)
            {
                item.EntityId = transaction.EntityId != 0 ? transaction.EntityId : db.ResolveEntityId(0);
            }

            await SyncVatsAsync(db, item, ct);
            transaction.ValidateLineItem(item, options);

            if (db.Entry(item).State == EntityState.Detached)
            {
                if (item.Id == 0)
                {
                    db.LineItems.Add(item);
                }
                else
                {
                    db.LineItems.Update(item);
                }
            }
        }

        transaction.MoveStagedLineItemsToNavigation();
    }

    // ---- Balances --------------------------------------------------------------------------------

    private static async Task ProcessBalanceAsync(AccountingDbContext db, EntityEntry entry, Balance balance, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(balance.EntityId, ct);

        if (balance.ExchangeRateId == 0 && balance.ExchangeRate is null)
        {
            balance.ExchangeRate = await db.FindOrAddDefaultRateAsync(entity, ct);
        }
        else if (balance.ExchangeRate is null)
        {
            balance.ExchangeRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == balance.ExchangeRateId, ct);
        }

        if (balance.ReportingPeriodId == 0 && balance.ReportingPeriod is null)
        {
            balance.ReportingPeriod = await db.FindOrAddPeriodAsync(DateTime.Now, entity, ct);
        }

        if (balance.BalanceValue < 0)
        {
            throw new NegativeAmount("Balance");
        }

        if (!BalanceTypes.Contains(balance.TransactionType))
        {
            throw new InvalidBalanceTransaction(string.Join(", ", BalanceTypes.Select(t => db.AccountingOptions.TransactionNames[t])));
        }

        if (!Enum.IsDefined(balance.BalanceType))
        {
            throw new InvalidBalanceType(string.Join(", ", db.AccountingOptions.BalanceNames.Values));
        }

        var account = balance.Account is { } loaded && loaded.Id == balance.AccountId
            ? loaded
            : await db.Unscoped<Account>().FirstAsync(a => a.Id == balance.AccountId, ct);
        if (IsIncomeStatementAccount(account.AccountType))
        {
            throw new InvalidAccountClassBalance();
        }

        if (balance.CurrencyId == 0)
        {
            balance.CurrencyId = account.CurrencyId;
        }

        if (options.SingleCurrency.Contains(account.AccountType) && account.CurrencyId != balance.CurrencyId)
        {
            throw new InvalidCurrency("Balance", Labels.Account(db.AccountingOptions, account, true));
        }

        balance.TransactionDate = Periods.ToSecond(balance.TransactionDate);
        var period = balance.ReportingPeriod ?? await db.Unscoped<ReportingPeriod>().FirstAsync(p => p.Id == balance.ReportingPeriodId, ct);

        var dateChanged = entry.State == EntityState.Added
            || entry.Property(nameof(Balance.TransactionDate)).IsModified
            || entry.Property(nameof(Balance.ReportingPeriodId)).IsModified;
        if (dateChanged && Periods.YearStart(period.CalendarYear, entity.YearStart) < balance.TransactionDate && !entity.MidYearBalances)
        {
            throw new InvalidBalanceDate();
        }

        var valueChanged = entry.State == EntityState.Added || entry.Property(nameof(Balance.BalanceValue)).IsModified;
        if (period.Status == PeriodStatus.Closed
            && (entry.State == EntityState.Added || valueChanged || entry.Property(nameof(Balance.ReportingPeriodId)).IsModified))
        {
            throw new ClosedReportingPeriod(period.CalendarYear);
        }

        if (string.IsNullOrEmpty(balance.TransactionNo))
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == balance.CurrencyId, ct);
            balance.TransactionNo = $"{balance.AccountId}{currency.CurrencyCode}{period.CalendarYear}";
        }

        // The balance is entered in its own currency and stored in the reporting currency.
        if (valueChanged)
        {
            balance.BalanceValue *= balance.ExchangeRate!.Rate;
        }
    }

    private static bool IsIncomeStatementAccount(AccountType type) =>
        type is AccountType.OperatingRevenue or AccountType.NonOperatingRevenue or AccountType.OperatingExpense
            or AccountType.DirectExpense or AccountType.OverheadExpense or AccountType.OtherExpense;

    // ---- Closing rates -----------------------------------------------------------------------------

    private static async Task ProcessClosingRateAsync(AccountingDbContext db, ClosingRate closingRate, CancellationToken ct)
    {
        var rate = closingRate.ExchangeRate ?? await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == closingRate.ExchangeRateId, ct);
        var period = closingRate.ReportingPeriod ?? await db.Unscoped<ReportingPeriod>().FirstAsync(p => p.Id == closingRate.ReportingPeriodId, ct);

        var duplicate = await db.Unscoped<ClosingRate>().AnyAsync(c =>
            c.ReportingPeriodId == period.Id && c.Id != closingRate.Id && c.ExchangeRate!.CurrencyId == rate.CurrencyId, ct);
        if (duplicate)
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == rate.CurrencyId, ct);
            throw new DuplicateClosingRate(currency.CurrencyCode, period.CalendarYear);
        }
    }

    // ---- Assignments ---------------------------------------------------------------------------------

    private sealed record Clearable(string Type, long Id, long AccountId, long CurrencyId, bool IsCredited, bool IsPosted,
        decimal Amount, decimal Rate, TransactionType TransactionType, bool Compound);

    private static async Task ProcessAssignmentAsync(AccountingDbContext db, EntityEntry entry, Assignment assignment, CancellationToken ct)
    {
        if (entry.State != EntityState.Added)
        {
            return;
        }

        if (assignment.AssignmentDate == default)
        {
            assignment.AssignmentDate = Periods.ToSecond(DateTime.Now);
        }

        var transaction = assignment.Transaction is { } loaded && loaded.Id == assignment.TransactionId
            ? loaded
            : await db.Unscoped<Transaction>().FirstAsync(t => t.Id == assignment.TransactionId, ct);
        var transactionRate = (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == transaction.ExchangeRateId, ct)).Rate;
        var transactionType = transaction.TransactionType;

        var cleared = await LoadClearableAsync(db, assignment.ClearedType, assignment.ClearedId, ct);
        var clearedRate = cleared.Rate;
        var clearedType = cleared.TransactionType;

        var transactionCode = Rules.TypeLabel(db.AccountingOptions, transactionType);
        var clearedCode = Rules.TypeLabel(db.AccountingOptions, clearedType);

        if (!Assignment.Assignables.Contains(transactionType))
        {
            throw new UnassignableTransaction(transactionCode, string.Join(", ", Assignment.Assignables.Select(t => Rules.TypeLabel(db.AccountingOptions, t))));
        }

        if (!Assignment.Clearables.Contains(clearedType))
        {
            throw new UnclearableTransaction(clearedCode, string.Join(", ", Assignment.Clearables.Select(t => Rules.TypeLabel(db.AccountingOptions, t))));
        }

        if (assignment.Amount < 0)
        {
            throw new NegativeAmount("Assignment");
        }

        if (assignment.ClearedId == assignment.TransactionId && assignment.ClearedType == ClearableType.Transaction)
        {
            throw new SelfClearance();
        }

        var transactionPosted = await db.IsPostedAsync(transaction.Id, ct);
        if (!transactionPosted || !cleared.IsPosted)
        {
            throw new UnpostedAssignment();
        }

        if (cleared.AccountId != transaction.AccountId)
        {
            throw new InvalidClearanceAccount();
        }

        if (cleared.CurrencyId != transaction.CurrencyId)
        {
            throw new InvalidClearanceCurrency();
        }

        if (cleared.IsCredited == transaction.Credited)
        {
            throw new InvalidClearanceEntry();
        }

        var transactionBalance = await db.GetBalanceAsync(transaction, ct);
        if (Round4(transactionBalance) < Round4(assignment.Amount))
        {
            throw new InsufficientBalance(transactionCode, assignment.Amount, clearedCode);
        }

        var clearedAmount = await db.GetClearedAmountAsync(assignment.ClearedType, assignment.ClearedId, null, ct);
        if (Round4(cleared.Amount - clearedAmount) < Round4(assignment.Amount))
        {
            throw new OverClearance(clearedCode, assignment.Amount);
        }

        var scale = db.AccountingOptions.ForexScale;
        var ratesMatch = Math.Round(transactionRate, scale, MidpointRounding.AwayFromZero)
                         == Math.Round(clearedRate, scale, MidpointRounding.AwayFromZero);
        if (!ratesMatch && assignment.ForexAccountId is null)
        {
            throw new MissingForexAccount(Label(db.AccountingOptions, AccountType.NonOperatingRevenue));
        }

        if (assignment.ClearedType != ClearableType.Balance
            && await db.Assignments.AnyAsync(a => a.TransactionId == assignment.ClearedId, ct))
        {
            throw new MixedAssignment("Assigned", "Cleared");
        }

        if (await db.Assignments.AnyAsync(a => a.ClearedId == assignment.TransactionId && a.ClearedType == ClearableType.Transaction, ct))
        {
            throw new MixedAssignment("Cleared", "Assigned");
        }

        if (transaction.Compound || cleared.Compound)
        {
            throw new InvalidTransaction();
        }

        if (!ratesMatch)
        {
            var entity = await db.RequireEntityAsync(transaction.EntityId, ct);
            var reportingCurrency = await db.ReportingCurrencyIdAsync(entity, ct);
            LedgerPoster.AddForexRows(db, assignment, transaction, entity, reportingCurrency, transactionRate, clearedRate);
        }
    }

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static async Task<Clearable> LoadClearableAsync(AccountingDbContext db, string type, long id, CancellationToken ct)
    {
        if (type == ClearableType.Balance)
        {
            var balance = await db.Unscoped<Balance>().Include(b => b.ExchangeRate).FirstOrDefaultAsync(b => b.Id == id, ct)
                ?? throw new MissingAccount("Assignment cleared balance");
            var rate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == balance.ExchangeRateId, ct);
            return new Clearable(type, balance.Id, balance.AccountId, balance.CurrencyId, balance.BalanceType == EntryType.Credit, true,
                balance.Amount, rate.Rate, balance.TransactionType, false);
        }

        var transaction = await db.Unscoped<Transaction>().FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new MissingAccount("Assignment cleared transaction");
        var transactionRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == transaction.ExchangeRateId, ct);
        return new Clearable(type, transaction.Id, transaction.AccountId, transaction.CurrencyId, transaction.Credited,
            await db.IsPostedAsync(transaction.Id, ct), await db.GetAmountAsync(transaction, ct), transactionRate.Rate,
            transaction.TransactionType, transaction.Compound);
    }
}
