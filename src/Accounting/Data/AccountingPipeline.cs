using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;

namespace Accounting.Data;

/// <summary>The save pipeline.</summary>
public static class AccountingPipeline
{    private static readonly EntryKind[] BalanceTypes = [EntryKind.Invoice, EntryKind.Bill, EntryKind.Journal];

    internal static async Task PrepareAsync(AccountingDbContext db, CancellationToken ct)
    {
        var handled = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var pass = 0; ; pass++)
        {
            db.ChangeTracker.DetectChanges();
            var pending = db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                            || (e.State == EntityState.Unchanged && e.Entity is Entry { StagedLines.Count: > 0 }))
                .Where(e => !handled.Contains(e.Entity))
                .OrderBy(e => Rank(e.Entity))
                .ThenBy(e => TreeDepth(e.Entity))
                .ToList();

            if (pending.Count == 0)
            {
                return;
            }

            foreach (var tracked in pending)
            {
                handled.Add(tracked.Entity);
                await ProcessAsync(db, tracked, ct);
            }

            if (pass > 1000)
            {
                throw new InvalidOperationException("The save pipeline did not settle after 1000 passes.");
            }
        }
    }

    private static int Rank(object entity) => entity switch
    {
        Entity => 0,
        Currency => 1,
        ExchangeRate => 2,
        Category => 3,
        Account => 4,
        CostCentre => 4,
        Tax => 5,
        SourceDocument => 5,
        Period => 6,
        PeriodRate => 7,
        Balance => 8,
        Entry => 9,
        EntryLine => 10,
        AppliedTax => 11,
        EntryDocument => 11,
        Settlement => 12,
        Posting => 13,
        Translation => 14,
        Tombstone => 15,
        _ => 16,
    };

    // A parent sits above its children, so it is processed first and its final Type and Currency are known.
    private static int TreeDepth(object entity)
    {
        switch (entity)
        {
            case Account account:
                return DepthOf(account.ParentAccount, p => p.ParentAccount, account);
            case CostCentre costCentre:
                return DepthOf(costCentre.ParentCostCentre, p => p.ParentCostCentre, costCentre);
            default:
                return 0;
        }
    }

    private static int DepthOf<T>(T? parent, Func<T, T?> up, T self) where T : class
    {
        var depth = 0;
        var visited = new HashSet<T>(ReferenceEqualityComparer.Instance) { self };
        for (var current = parent; current is not null && visited.Add(current); current = up(current))
        {
            depth++;
        }

        return depth;
    }

    private static async Task ProcessAsync(AccountingDbContext db, EntityEntry tracked, CancellationToken ct)
    {
        var now = PeriodMath.ToSecond(DateTime.Now);

        if (tracked.State == EntityState.Deleted)
        {
            if (!await HandleDeleteAsync(db, tracked, now, ct))
            {
                return; // A hard delete (not a soft deletable record).
            }

            // The soft delete is saved as an update. Its checks are done; do not re-validate.
            return;
        }

        if (tracked.State == EntityState.Added)
        {
            if (tracked.Entity is AccountingModel added)
            {
                added.CreatedAt = now;
                added.UpdatedAt = now;
            }

            // A link takes the entity of its entry, which is set when the link is processed.
            if (tracked.Entity is SegregatedModel segregated && segregated.EntityId == 0 && tracked.Entity is not EntryDocument)
            {
                segregated.EntityId = db.ResolveEntityId(0);
            }
        }
        else if (tracked.Entity is AccountingModel modified)
        {
            modified.UpdatedAt = now;
        }

        switch (tracked.Entity)
        {
            case Entity entity:
                ValidateEntity(db, entity);
                break;
            case ExchangeRate rate:
                rate.Rate = Math.Abs(rate.Rate);
                break;
            case Account account:
                await ProcessAccountAsync(db, tracked, account, ct);
                break;
            case CostCentre costCentre:
                await ProcessCostCentreAsync(db, costCentre, ct);
                break;
            case Tax tax:
                await ProcessTaxAsync(db, tax, ct);
                break;
            case EntryLine entryLine:
                await ProcessLineAsync(db, tracked, entryLine, ct);
                break;
            case Entry entry:
                await ProcessEntryAsync(db, tracked, entry, ct);
                break;
            case Balance balance:
                await ProcessBalanceAsync(db, tracked, balance, ct);
                break;
            case PeriodRate periodRate:
                await ProcessPeriodRateAsync(db, periodRate, ct);
                break;
            case Settlement settlement:
                await ProcessSettlementAsync(db, tracked, settlement, ct);
                break;
            case SourceDocument document:
                ProcessSourceDocument(document);
                break;
            case EntryDocument link:
                await ProcessEntryDocumentAsync(db, tracked, link, now, ct);
                break;
        }
    }

    // ---- Soft deletes and recycling -------------------------------------------------------------

    private static async Task<bool> HandleDeleteAsync(AccountingDbContext db, EntityEntry tracked, DateTime now, CancellationToken ct)
    {
        if (tracked.Entity is not SoftDeletableModel softDeletable)
        {
            return false;
        }

        switch (tracked.Entity)
        {
            case Entry entry:
                await CheckEntryDeleteAsync(db, entry, now, ct);
                break;
            case CostCentre costCentre:
                if (await HasChildCostCentresAsync(db, costCentre.Id, ct))
                {
                    throw new HangingChildCostCentres();
                }

                if (await db.Unscoped<Posting>().IgnoreQueryFilters().AnyAsync(p => p.CostCentreId == costCentre.Id, ct))
                {
                    throw new CostCentreInUse(Labels.CostCentre(costCentre));
                }

                break;
            case EntryDocument link:
                if (await db.IsPostedAsync(link.EntryId, ct))
                {
                    throw new PostedEntry("remove documents from");
                }

                break;
            case SourceDocument document:
                if (await IsLinkedAsync(db, document, ct))
                {
                    throw new DocumentInUse(Labels.SourceDocument(document));
                }

                break;
            case Account account:
                if (await HasChildrenAsync(db, account.Id, ct))
                {
                    throw new HangingChildAccounts();
                }

                var closing = await AccountBalances.ClosingBalanceAsync(db, account, null, null, ct);
                var entityCurrency = (await db.RequireEntityAsync(account.EntityId, ct)).CurrencyId ?? 0;
                if (closing.GetValueOrDefault(entityCurrency) != 0)
                {
                    throw new HangingEntries();
                }

                break;
        }

        softDeletable.DeletedAt = now;
        softDeletable.UpdatedAt = now;
        tracked.State = EntityState.Modified;

        // An entity has no entity of its own, so its recycle record is kept by the entity of the user who deleted it
        var recycledBy = tracked.Entity switch
        {
            Entity self => db.CurrentEntityId ?? self.Id,
            SegregatedModel segregated => segregated.EntityId,
            _ => (long?)null,
        };
        // Recycling only functions when a user is signed in
        if (softDeletable.DestroyedAt is null && db.CurrentUserId is not null && recycledBy is { } recyclerEntityId && IsRecyclable(tracked.Entity))
        {
            db.Tombstones.Add(new Tombstone
            {
                EntityId = recyclerEntityId,
                UserId = db.CurrentUserId,
                SubjectId = softDeletable.Id,
                SubjectType = tracked.Entity.GetType().FullName ?? tracked.Entity.GetType().Name,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        return true;
    }

    private static async Task CheckEntryDeleteAsync(AccountingDbContext db, Entry entry, DateTime now, CancellationToken ct)
    {
        if (await db.Settlements.AnyAsync(a => a.EntryId == entry.Id, ct))
        {
            throw new HangingClearances();
        }

        if (await db.IsPostedAsync(entry.Id, ct))
        {
            throw new PostedEntry("delete");
        }

        await db.Unscoped<Settlement>()
            .Where(a => a.TargetId == entry.Id && a.TargetType == SettlementTarget.Entry && a.DeletedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeletedAt, now), ct);
    }

    private static bool IsRecyclable(object entity) => entity is not (Posting or Settlement or AppliedTax or Tombstone);

    // ---- Source documents ---------------------------------------------------------------------------

    private static void ProcessSourceDocument(SourceDocument document)
    {
        if (!Enum.IsDefined(document.Kind))
        {
            throw new MissingDocumentKind();
        }

        document.Location = document.Location.Trim();
        if (document.Location.Length == 0)
        {
            throw new InvalidSourceDocument("location is required");
        }

        if (document.Location.Length > SourceDocument.MaxLocationLength)
        {
            throw new InvalidSourceDocument($"location is longer than {SourceDocument.MaxLocationLength} characters");
        }

        if (document.ContentHash is { } hash)
        {
            var normalised = hash.ToLowerInvariant();
            if (normalised.Length != 64 || !normalised.All(char.IsAsciiHexDigit))
            {
                throw new InvalidContentHash();
            }

            document.ContentHash = normalised;
        }

        document.DocumentDate = PeriodMath.ToSecond(document.DocumentDate);
    }

    private static async Task ProcessEntryDocumentAsync(AccountingDbContext db, EntityEntry tracked, EntryDocument link, DateTime now,
        CancellationToken ct)
    {
        var restored = tracked.State == EntityState.Modified && link.DeletedAt is null
            && tracked.OriginalValues.GetValue<DateTime?>(nameof(EntryDocument.DeletedAt)) is not null;
        if (tracked.State == EntityState.Modified && !restored)
        {
            if (tracked.Property(nameof(EntryDocument.EntryId)).IsModified || tracked.Property(nameof(EntryDocument.SourceDocumentId)).IsModified)
            {
                throw new InvalidSourceDocument("link cannot be moved to another Entry or document");
            }

            return;
        }

        var entry = link.Entry ?? (link.EntryId == 0 ? null : await db.Unscoped<Entry>().FirstOrDefaultAsync(e => e.Id == link.EntryId, ct))
            ?? throw new InvalidSourceDocument("requires an Entry");
        var document = link.SourceDocument ?? (link.SourceDocumentId == 0 ? null
            : await db.Unscoped<SourceDocument>().FirstOrDefaultAsync(d => d.Id == link.SourceDocumentId, ct))
            ?? throw new InvalidSourceDocument("requires a SourceDocument");

        if (link.EntryId == 0)
        {
            link.EntryId = entry.Id;
        }

        if (link.SourceDocumentId == 0)
        {
            link.SourceDocumentId = document.Id;
        }

        if (link.EntityId == 0)
        {
            link.EntityId = entry.EntityId;
        }

        if (link.EntityId != entry.EntityId || document.EntityId != entry.EntityId)
        {
            throw new InvalidSourceDocument("must belong to the same Entity as its Entry");
        }

        if (document.DeletedAt is not null)
        {
            throw new InvalidSourceDocument("is deleted");
        }

        await EnsureNotLinkedTwiceAsync(db, link, entry, document, ct);

        if (tracked.State == EntityState.Added)
        {
            link.AttachedAt = now;
        }
    }

    private static async Task EnsureNotLinkedTwiceAsync(AccountingDbContext db, EntryDocument link, Entry entry, SourceDocument document,
        CancellationToken ct)
    {
        var links = db.ChangeTracker.Entries<EntryDocument>()
            .Where(e => e.State is not (EntityState.Deleted or EntityState.Detached) && !ReferenceEquals(e.Entity, link))
            .Select(e => e.Entity)
            .Where(e => e.DeletedAt is null)
            .ToList();
        var sameEntry = links.Any(o => (ReferenceEquals(o.Entry, entry) || (entry.Id != 0 && o.EntryId == entry.Id))
            && (ReferenceEquals(o.SourceDocument, document) || (document.Id != 0 && o.SourceDocumentId == document.Id)));
        if (sameEntry)
        {
            throw new DuplicateDocumentLink(Labels.SourceDocument(document));
        }

        if (entry.Id == 0 || document.Id == 0)
        {
            return;
        }

        // Stored rows that are tracked are judged by their tracked copy above, so a link removed in this save does not count.
        var trackedIds = db.ChangeTracker.Entries<EntryDocument>().Select(e => e.Entity.Id).ToHashSet();
        var storedIds = await db.Unscoped<EntryDocument>()
            .Where(l => l.EntryId == entry.Id && l.SourceDocumentId == document.Id && l.DeletedAt == null)
            .Select(l => l.Id)
            .ToListAsync(ct);
        if (storedIds.Any(id => !trackedIds.Contains(id)))
        {
            throw new DuplicateDocumentLink(Labels.SourceDocument(document));
        }
    }

    private static async Task<bool> IsLinkedAsync(AccountingDbContext db, SourceDocument document, CancellationToken ct)
    {
        var entries = db.ChangeTracker.Entries<EntryDocument>().Where(e => e.State != EntityState.Detached).ToList();
        if (entries.Any(e => e.State != EntityState.Deleted && e.Entity.DeletedAt is null
                             && (e.Entity.SourceDocumentId == document.Id || ReferenceEquals(e.Entity.SourceDocument, document))))
        {
            return true;
        }

        var trackedIds = entries.Select(e => e.Entity.Id).ToHashSet();
        var storedIds = await db.Unscoped<EntryDocument>()
            .Where(l => l.SourceDocumentId == document.Id && l.DeletedAt == null)
            .Select(l => l.Id)
            .ToListAsync(ct);
        return storedIds.Any(id => !trackedIds.Contains(id));
    }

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

    private static async Task ProcessAccountAsync(AccountingDbContext db, EntityEntry tracked, Account account, CancellationToken ct)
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

        var typeChanged = tracked.State == EntityState.Modified
            && tracked.OriginalValues.GetValue<AccountType>(nameof(Account.AccountType)) != account.AccountType;
        if (tracked.State == EntityState.Modified && (typeChanged || tracked.OriginalValues.GetValue<long>(nameof(Account.CurrencyId)) != account.CurrencyId)
            && await HasChildrenAsync(db, account.Id, ct))
        {
            throw new InvalidParentAccount("has child Accounts, so its Type and Currency cannot change");
        }

        var navigatedParent = account.ParentAccount;
        if (navigatedParent is { Id: not 0 })
        {
            account.ParentAccountId = navigatedParent.Id;
        }

        if (navigatedParent is { Id: 0 })
        {
            await ValidateNewParentAsync(db, account, navigatedParent, ct);
        }
        else if (account.ParentAccountId is { } parentId)
        {
            await ValidateParentAsync(db, tracked, account, parentId, ct);
        }

        if (account.Code == 0 || typeChanged)
        {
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

    private static async Task ValidateParentAsync(AccountingDbContext db, EntityEntry tracked, Account account, long parentId, CancellationToken ct)
    {
        if (parentId == account.Id)
        {
            throw new InvalidParentAccount("cannot be the Account itself");
        }

        var parent = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == parentId && a.DeletedAt == null, ct)
            ?? throw new InvalidParentAccount("does not exist");
        ValidateParentFields(db.AccountingOptions, account, parent);
        await EnsureNoCycleAsync(db, account, parent, ct);

        var gainsChild = tracked.State == EntityState.Added
            || tracked.OriginalValues.GetValue<long?>(nameof(Account.ParentAccountId)) != parentId;
        if (gainsChild && await HasEntriesAsync(db, parentId, ct))
        {
            throw new InvalidParentAccount("already has postings, balances or entries, so it cannot gain a child Account");
        }
    }

    // A parent saved in the same pass has no id yet and no postings, so only its own fields and ancestry are checked.
    private static async Task ValidateNewParentAsync(AccountingDbContext db, Account account, Account parent, CancellationToken ct)
    {
        if (ReferenceEquals(parent, account))
        {
            throw new InvalidParentAccount("cannot be the Account itself");
        }

        ValidateParentFields(db.AccountingOptions, account, parent);
        await EnsureNoCycleAsync(db, account, parent, ct);
    }

    private static void ValidateParentFields(AccountingOptions options, Account account, Account parent)
    {
        if (parent.EntityId != account.EntityId)
        {
            throw new InvalidParentAccount("must belong to the same Entity");
        }

        if (parent.AccountType != account.AccountType)
        {
            throw new InvalidParentAccount("must be of Type " + Label(options, parent.AccountType));
        }

        if (parent.CurrencyId != account.CurrencyId)
        {
            throw new InvalidParentAccount("must have the same Currency");
        }
    }

    private static async Task EnsureNoCycleAsync(AccountingDbContext db, Account account, Account parent, CancellationToken ct)
    {
        var visited = new HashSet<Account>(ReferenceEqualityComparer.Instance) { parent };
        var ancestor = parent;
        while (await ParentOfAsync(db, ancestor, ct) is { } up)
        {
            if (ReferenceEquals(up, account) || (account.Id != 0 && up.Id == account.Id))
            {
                throw new AccountCycle(Labels.Account(db.AccountingOptions, account, true));
            }

            if (!visited.Add(up))
            {
                break;
            }

            ancestor = up;
        }
    }

    private static async Task<Account?> ParentOfAsync(AccountingDbContext db, Account account, CancellationToken ct)
    {
        if (account.ParentAccount is { } navigated)
        {
            return navigated;
        }

        return account.ParentAccountId is { } id
            ? await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == id, ct)
            : null;
    }

    internal static async Task<bool> HasChildrenAsync(AccountingDbContext db, long accountId, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<Account>().Where(e => e.State != EntityState.Detached).ToList();
        if (tracked.Any(e => e.Entity.ParentAccountId == accountId && e.Entity.DeletedAt == null && e.State != EntityState.Deleted))
        {
            return true;
        }

        var trackedIds = tracked.Select(e => e.Entity.Id).ToHashSet();
        return await db.Unscoped<Account>()
            .AnyAsync(a => a.ParentAccountId == accountId && a.DeletedAt == null && !trackedIds.Contains(a.Id), ct);
    }

    private static async Task<bool> HasEntriesAsync(AccountingDbContext db, long accountId, CancellationToken ct) =>
        await db.Postings.IgnoreQueryFilters().AnyAsync(p => p.PostAccountId == accountId || p.CounterAccountId == accountId, ct)
        || await db.Balances.IgnoreQueryFilters().AnyAsync(b => b.AccountId == accountId, ct)
        || await db.Entries.IgnoreQueryFilters().AnyAsync(e => e.AccountId == accountId, ct)
        || await db.Lines.IgnoreQueryFilters().AnyAsync(l => l.AccountId == accountId, ct);

    // ---- Cost centres -----------------------------------------------------------------------------

    private static async Task ProcessCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(costCentre.Code))
        {
            throw new InvalidCostCentre("code is required");
        }

        if (costCentre.ParentCostCentre is { Id: not 0 } navigatedParent)
        {
            costCentre.ParentCostCentreId = navigatedParent.Id;
        }

        if (costCentre.ParentCostCentre is { Id: 0 } newParent)
        {
            await ValidateParentCostCentreAsync(db, costCentre, newParent, ct);
        }
        else if (costCentre.ParentCostCentreId is { } parentId)
        {
            var parent = await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == parentId && c.DeletedAt == null, ct)
                ?? throw new InvalidParentCostCentre("does not exist");
            await ValidateParentCostCentreAsync(db, costCentre, parent, ct);
        }

        await EnsureUniqueCostCentreCodeAsync(db, costCentre, ct);
    }

    private static async Task ValidateParentCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CostCentre parent, CancellationToken ct)
    {
        if (ReferenceEquals(parent, costCentre) || (costCentre.Id != 0 && parent.Id == costCentre.Id))
        {
            throw new InvalidParentCostCentre("cannot be the Cost Centre itself");
        }

        if (parent.EntityId != costCentre.EntityId)
        {
            throw new InvalidParentCostCentre("must belong to the same Entity");
        }

        var visited = new HashSet<CostCentre>(ReferenceEqualityComparer.Instance) { parent };
        var ancestor = parent;
        while (await ParentOfCostCentreAsync(db, ancestor, ct) is { } up)
        {
            if (ReferenceEquals(up, costCentre) || (costCentre.Id != 0 && up.Id == costCentre.Id))
            {
                throw new CostCentreCycle(Labels.CostCentre(costCentre));
            }

            if (!visited.Add(up))
            {
                break;
            }

            ancestor = up;
        }
    }

    private static async Task<CostCentre?> ParentOfCostCentreAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        if (costCentre.ParentCostCentre is { } navigated)
        {
            return navigated;
        }

        return costCentre.ParentCostCentreId is { } id
            ? await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct)
            : null;
    }

    private static async Task EnsureUniqueCostCentreCodeAsync(AccountingDbContext db, CostCentre costCentre, CancellationToken ct)
    {
        var live = db.ChangeTracker.Entries<CostCentre>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Unchanged)
            .Select(e => e.Entity)
            .Where(c => !ReferenceEquals(c, costCentre) && c.EntityId == costCentre.EntityId && c.DeletedAt == null)
            .ToList();
        if (live.Any(c => string.Equals(c.Code, costCentre.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateCostCentreCode(costCentre.Code);
        }

        // Stored rows are compared in memory, so that the case rule matches the one used for tracked rows.
        var trackedIds = db.ChangeTracker.Entries<CostCentre>().Select(e => e.Entity.Id).ToHashSet();
        var stored = await db.Unscoped<CostCentre>()
            .Where(c => c.EntityId == costCentre.EntityId && c.Id != costCentre.Id)
            .Select(c => new { c.Id, c.Code })
            .ToListAsync(ct);
        if (stored.Any(c => !trackedIds.Contains(c.Id) && string.Equals(c.Code, costCentre.Code, StringComparison.OrdinalIgnoreCase)))
        {
            throw new DuplicateCostCentreCode(costCentre.Code);
        }
    }

    private static async Task<bool> HasChildCostCentresAsync(AccountingDbContext db, long costCentreId, CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<CostCentre>().Where(e => e.State != EntityState.Detached).ToList();
        if (tracked.Any(e => e.Entity.ParentCostCentreId == costCentreId && e.Entity.DeletedAt == null && e.State != EntityState.Deleted))
        {
            return true;
        }

        var trackedIds = tracked.Select(e => e.Entity.Id).ToHashSet();
        return await db.Unscoped<CostCentre>()
            .AnyAsync(c => c.ParentCostCentreId == costCentreId && c.DeletedAt == null && !trackedIds.Contains(c.Id), ct);
    }

    /// <summary>Checks the cost centre of an entry's main account or a line's account. Returns the cost centre in use, if any.</summary>
    private static async Task<CostCentre?> CheckCostCentreUseAsync(AccountingDbContext db, Account account, long entityId, long? costCentreId,
        CostCentre? navigated, bool checkUse, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var costCentre = navigated is { Id: 0 }
            ? navigated
            : costCentreId is { } id
                ? await db.CostCentres.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct)
                  ?? throw new InvalidCostCentre("does not exist")
                : null;

        if (costCentre is null)
        {
            if (checkUse && options.CostCentreRequiredFor.Contains(account.AccountType))
            {
                throw new CostCentreRequired(Labels.Account(options, account, true));
            }

            return null;
        }

        // Inactive cost centres stay valid on rows already saved, so only new or re-pointed rows are checked.
        if (checkUse)
        {
            var label = Labels.CostCentre(costCentre);
            if (costCentre.EntityId != entityId)
            {
                throw new InvalidCostCentre(label + " must belong to the same Entity");
            }

            if (costCentre.DeletedAt is not null)
            {
                throw new InvalidCostCentre(label + " is deleted");
            }

            if (!costCentre.IsActive)
            {
                throw new InvalidCostCentre(label + " is inactive");
            }
        }

        return costCentre;
    }

    private static async Task ProcessTaxAsync(AccountingDbContext db, Tax tax, CancellationToken ct)
    {
        tax.Rate = Math.Abs(tax.Rate);
        if (tax.Rate == 0)
        {
            tax.AccountId = null;
            tax.Account = null;
            return;
        }

        if (tax.AccountId is null)
        {
            throw new MissingTaxAccount(tax.Rate);
        }

        var account = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == tax.AccountId, ct)
            ?? throw new MissingAccount("Tax");
        if (account.AccountType != AccountType.Control)
        {
            throw new InvalidAccountType("Tax", Label(db.AccountingOptions, AccountType.Control));
        }
    }

    private static string UpperFirst(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    // ---- Lines and tax ---------------------------------------------------------------------

    private static async Task ProcessLineAsync(AccountingDbContext db, EntityEntry tracked, EntryLine entryLine, CancellationToken ct)
    {
        if (entryLine.Amount < 0)
        {
            throw new NegativeAmount("EntryLine");
        }

        if (entryLine.Quantity < 0)
        {
            throw new NegativeQuantity();
        }

        if (tracked.State == EntityState.Modified && entryLine.EntryId is { } entryId
            && HasChangedValues(tracked) && await db.IsPostedAsync(entryId, ct))
        {
            throw new PostedEntry("change an EntryLine of");
        }

        if (entryLine.HasStagedTaxChanges && entryLine.Id != 0 && await db.Postings.AnyAsync(l => l.LineId == entryLine.Id, ct))
        {
            throw new PostedEntry(entryLine.StagedAdditions.Count > 0 ? "add Tax to" : "remove Tax from");
        }

        var checkCostCentre = tracked.State == EntityState.Added
            || tracked.Property(nameof(EntryLine.AccountId)).IsModified
            || tracked.Property(nameof(EntryLine.CostCentreId)).IsModified;
        if (checkCostCentre)
        {
            var lineAccount = entryLine.Account is { } loaded && loaded.Id == entryLine.AccountId
                ? loaded
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entryLine.AccountId, ct)
                  ?? throw new MissingAccount(Rules.TypeLabel(db.AccountingOptions, EntryKind.Journal) + " Line");
            if (entryLine.CostCentre is { Id: not 0 } navigatedCostCentre)
            {
                entryLine.CostCentreId = navigatedCostCentre.Id;
            }

            entryLine.CostCentre = await CheckCostCentreUseAsync(db, lineAccount, entryLine.EntityId, entryLine.CostCentreId,
                entryLine.CostCentre, true, ct);
        }

        await SyncTaxesAsync(db, entryLine, ct);
    }

    private static bool HasChangedValues(EntityEntry tracked) =>
        tracked.Properties.Any(p => p.IsModified && p.Metadata.Name is not ("UpdatedAt" or "CreatedAt"));

    internal static async Task SyncTaxesAsync(AccountingDbContext db, EntryLine entryLine, CancellationToken ct)
    {
        if (entryLine.Id != 0 && db.Entry(entryLine).State != EntityState.Detached
            && !db.Entry(entryLine).Collection(l => l.AppliedTaxes).IsLoaded)
        {
            await db.AppliedTaxes.Include(a => a.Tax).Where(a => a.LineId == entryLine.Id).ToListAsync(ct);
        }

        var existing = entryLine.AppliedTaxes.ToList();
        foreach (var applied in existing.Where(a => a.Tax is null))
        {
            applied.Tax = await db.Unscoped<Tax>().FirstAsync(v => v.Id == applied.TaxId, ct);
        }

        var removed = entryLine.StagedRemovals;
        foreach (var applied in existing.Where(a => removed.Contains(a.TaxId)))
        {
            entryLine.AppliedTaxes.Remove(applied);
            db.AppliedTaxes.Remove(applied);
        }

        var taxes = existing
            .Where(a => a.Tax is not null && !removed.Contains(a.TaxId))
            .OrderBy(a => a.Id)
            .Select(a => a.Tax!)
            .ToList();
        foreach (var added in entryLine.StagedAdditions)
        {
            if (taxes.All(v => v.Id != added.Id))
            {
                taxes.Add(added);
            }
        }

        foreach (var (tax, amount) in TaxCalculator.Compute(entryLine, taxes))
        {
            var row = entryLine.AppliedTaxes.FirstOrDefault(a => a.TaxId == tax.Id);
            if (row is null)
            {
                entryLine.AppliedTaxes.Add(new AppliedTax { TaxId = tax.Id, Tax = tax, Amount = amount });
            }
            else
            {
                row.Amount = amount;
            }
        }

        entryLine.ClearStagedTaxes();
    }

    // ---- Entries ----------------------------------------------------------------------------

    private static async Task ProcessEntryAsync(AccountingDbContext db, EntityEntry tracked, Entry entry, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(entry.EntityId, ct);

        var account = entry.AccountId == 0
            ? null
            : entry.Account is { } loadedAccount && loadedAccount.Id == entry.AccountId
                ? loadedAccount
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entry.AccountId, ct);
        entry.ValidateMainAccount(account!, options);
        if (account is null)
        {
            throw new MissingAccount(Rules.TypeLabel(db.AccountingOptions, entry.EntryKind));
        }

        if (await HasChildrenAsync(db, account.Id, ct))
        {
            throw new GroupAccount(Labels.Account(options, account, true));
        }

        entry.Account = account;

        if (entry.CostCentre is { Id: not 0 } navigatedCostCentre)
        {
            entry.CostCentreId = navigatedCostCentre.Id;
        }

        var checkCostCentre = tracked.State == EntityState.Added
            || tracked.Property(nameof(Entry.AccountId)).IsModified
            || tracked.Property(nameof(Entry.CostCentreId)).IsModified;
        entry.CostCentre = await CheckCostCentreUseAsync(db, account, entry.EntityId, entry.CostCentreId, entry.CostCentre,
            checkCostCentre, ct);

        // Exchange rate and currency.
        if (entry.ExchangeRateId == 0 && entry.ExchangeRate is null)
        {
            entry.ExchangeRate = await db.FindOrAddDefaultRateAsync(entity, ct);
        }
        else if (entry.ExchangeRate is null)
        {
            entry.ExchangeRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct);
        }

        if (entry.CurrencyId == 0)
        {
            entry.CurrencyId = entry.ExchangeRate!.CurrencyId;
        }

        // Date and period.
        entry.EntryDate = PeriodMath.ToSecond(entry.EntryDate);
        var period = await db.GetPeriodAsync(entry.EntryDate, entity, ct);
        if (entity.PeriodStartFor(entry.EntryDate) == entry.EntryDate)
        {
            throw new InvalidEntryDate();
        }

        if (period.Status == PeriodStatus.Closed)
        {
            throw new ClosedPeriod(period.CalendarYear);
        }

        if (period.Status == PeriodStatus.Adjusting && entry.EntryKind != EntryKind.Journal)
        {
            throw new AdjustingPeriod(Rules.TypeLabel(db.AccountingOptions, EntryKind.Journal));
        }

        var reportingCurrency = entity.CurrencyId ?? 0;
        if (options.SingleCurrency.Contains(account.AccountType)
            && account.CurrencyId != entry.CurrencyId
            && entry.CurrencyId != reportingCurrency)
        {
            throw new InvalidCurrency("Entry", Labels.Account(options, account, true));
        }

        if (entry.CurrencyId == 0)
        {
            entry.CurrencyId = account.CurrencyId;
        }

        if (string.IsNullOrEmpty(entry.Number))
        {
            entry.Number = await NextEntryNumberAsync(db, entry.EntryKind, entry.EntryDate, period, entity, ct);
        }

        entry.ValidateBeforeSave(options);

        await FlushLinesAsync(db, entry, ct);
    }

    public static async Task<string> EntryNumberAsync(AccountingDbContext db, EntryKind type, DateTime date,
        Entity? entity = null, CancellationToken ct = default)
    {
        var owner = await db.RequireEntityAsync(db.ResolveEntityId(entity?.Id ?? 0), ct);
        var period = await db.GetPeriodAsync(date, owner, ct);
        return await NextEntryNumberAsync(db, type, date, period, owner, ct);
    }

    internal static async Task<string> NextEntryNumberAsync(AccountingDbContext db, EntryKind type, DateTime date,
        Period period, Entity entity, CancellationToken ct)
    {
        var code = EntryKinds.Code(type);
        var start = entity.PeriodStartFor(date);
        var end = PeriodMath.EndOfDay(entity.PeriodEndFor(date));
        var count = await db.Entries.IgnoreQueryFilters()
            .Where(t => t.EntityId == entity.Id
                        && EF.Property<string>(t, "entry_kind") == code
                        && t.EntryDate >= start
                        && t.EntryDate <= end)
            .CountAsync(ct);
        return $"{code}{period.PeriodCount:00}/{count + 1:0000}";
    }

    private static async Task FlushLinesAsync(AccountingDbContext db, Entry entry, CancellationToken ct)
    {
        if (entry.StagedLines.Count == 0)
        {
            return;
        }

        var options = db.AccountingOptions;
        var posted = entry.Id != 0 && await db.IsPostedAsync(entry.Id, ct);

        foreach (var item in entry.StagedLines.ToList())
        {
            var lineAccount = item.Account is { } loaded && loaded.Id == item.AccountId
                ? loaded
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == item.AccountId, ct)
                  ?? throw new MissingAccount(Rules.TypeLabel(db.AccountingOptions, entry.EntryKind) + " Line");

            if (await HasChildrenAsync(db, lineAccount.Id, ct))
            {
                throw new GroupAccount(Labels.Account(options, lineAccount, true));
            }

            if (options.SingleCurrency.Contains(lineAccount.AccountType) && lineAccount.CurrencyId != entry.CurrencyId)
            {
                throw new InvalidCurrency("Entry", Labels.Account(db.AccountingOptions, lineAccount, true));
            }

            if (posted)
            {
                throw new PostedEntry("add EntryLine to");
            }

            if (item.AccountId == entry.AccountId)
            {
                throw new RedundantEntry();
            }

            entry.ValidateLineAccount(lineAccount, options);
            item.Account = lineAccount;
            item.AccountId = lineAccount.Id;

            // A line belongs to its entry's entity, as the entry does
            if (item.EntityId == 0)
            {
                item.EntityId = entry.EntityId != 0 ? entry.EntityId : db.ResolveEntityId(0);
            }

            await SyncTaxesAsync(db, item, ct);
            entry.ValidateLine(item, options);

            if (db.Entry(item).State == EntityState.Detached)
            {
                if (item.Id == 0)
                {
                    db.Lines.Add(item);
                }
                else
                {
                    db.Lines.Update(item);
                }
            }
        }

        entry.MoveStagedLinesToNavigation();
    }

    // ---- Balances --------------------------------------------------------------------------------

    private static async Task ProcessBalanceAsync(AccountingDbContext db, EntityEntry tracked, Balance balance, CancellationToken ct)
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

        if (balance.PeriodId == 0 && balance.Period is null)
        {
            balance.Period = await db.FindOrAddPeriodAsync(DateTime.Now, entity, ct);
        }

        if (balance.BalanceValue < 0)
        {
            throw new NegativeAmount("Balance");
        }

        if (!BalanceTypes.Contains(balance.EntryKind))
        {
            throw new InvalidBalanceEntry(string.Join(", ", BalanceTypes.Select(t => db.AccountingOptions.EntryNames[t])));
        }

        if (!Enum.IsDefined(balance.BalanceType))
        {
            throw new InvalidBalanceType(string.Join(", ", db.AccountingOptions.BalanceNames.Values));
        }

        var account = balance.Account is { } loaded && loaded.Id == balance.AccountId
            ? loaded
            : await db.Unscoped<Account>().FirstAsync(a => a.Id == balance.AccountId, ct);
        if (await HasChildrenAsync(db, account.Id, ct))
        {
            throw new GroupAccount(Labels.Account(options, account, true));
        }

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

        balance.EntryDate = PeriodMath.ToSecond(balance.EntryDate);
        var period = balance.Period ?? await db.Unscoped<Period>().FirstAsync(p => p.Id == balance.PeriodId, ct);

        var dateChanged = tracked.State == EntityState.Added
            || tracked.Property(nameof(Balance.EntryDate)).IsModified
            || tracked.Property(nameof(Balance.PeriodId)).IsModified;
        if (dateChanged && PeriodMath.YearStart(period.CalendarYear, entity.YearStart) < balance.EntryDate && !entity.MidYearBalances)
        {
            throw new InvalidBalanceDate();
        }

        var valueChanged = tracked.State == EntityState.Added || tracked.Property(nameof(Balance.BalanceValue)).IsModified;
        if (period.Status == PeriodStatus.Closed
            && (tracked.State == EntityState.Added || valueChanged || tracked.Property(nameof(Balance.PeriodId)).IsModified))
        {
            throw new ClosedPeriod(period.CalendarYear);
        }

        if (string.IsNullOrEmpty(balance.Number))
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == balance.CurrencyId, ct);
            balance.Number = $"{balance.AccountId}{currency.CurrencyCode}{period.CalendarYear}";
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

    // ---- Period rates -----------------------------------------------------------------------------

    private static async Task ProcessPeriodRateAsync(AccountingDbContext db, PeriodRate periodRate, CancellationToken ct)
    {
        var rate = periodRate.ExchangeRate ?? await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == periodRate.ExchangeRateId, ct);
        var period = periodRate.Period ?? await db.Unscoped<Period>().FirstAsync(p => p.Id == periodRate.PeriodId, ct);

        var duplicate = await db.Unscoped<PeriodRate>().AnyAsync(c =>
            c.PeriodId == period.Id && c.Id != periodRate.Id && c.ExchangeRate!.CurrencyId == rate.CurrencyId, ct);
        if (duplicate)
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == rate.CurrencyId, ct);
            throw new DuplicatePeriodRate(currency.CurrencyCode, period.CalendarYear);
        }
    }

    // ---- Settlements ---------------------------------------------------------------------------------

    private sealed record Clearable(string Type, long Id, long AccountId, long CurrencyId, bool IsCredited, bool IsPosted,
        decimal Amount, decimal Rate, EntryKind EntryKind, bool Compound);

    private static async Task ProcessSettlementAsync(AccountingDbContext db, EntityEntry tracked, Settlement settlement, CancellationToken ct)
    {
        if (tracked.State != EntityState.Added)
        {
            return;
        }

        if (settlement.SettlementDate == default)
        {
            settlement.SettlementDate = PeriodMath.ToSecond(DateTime.Now);
        }

        var entry = settlement.Entry is { } loaded && loaded.Id == settlement.EntryId
            ? loaded
            : await db.Unscoped<Entry>().FirstAsync(t => t.Id == settlement.EntryId, ct);
        var entryRate = (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct)).Rate;
        var entryKind = entry.EntryKind;

        var cleared = await LoadClearableAsync(db, settlement.TargetType, settlement.TargetId, ct);
        var clearedRate = cleared.Rate;
        var clearedType = cleared.EntryKind;

        var entryCode = Rules.TypeLabel(db.AccountingOptions, entryKind);
        var clearedCode = Rules.TypeLabel(db.AccountingOptions, clearedType);

        if (!Settlement.Assignables.Contains(entryKind))
        {
            throw new UnassignableEntry(entryCode, string.Join(", ", Settlement.Assignables.Select(t => Rules.TypeLabel(db.AccountingOptions, t))));
        }

        if (!Settlement.Clearables.Contains(clearedType))
        {
            throw new UnclearableEntry(clearedCode, string.Join(", ", Settlement.Clearables.Select(t => Rules.TypeLabel(db.AccountingOptions, t))));
        }

        if (settlement.Amount < 0)
        {
            throw new NegativeAmount("Settlement");
        }

        if (settlement.TargetId == settlement.EntryId && settlement.TargetType == SettlementTarget.Entry)
        {
            throw new SelfClearance();
        }

        var entryPosted = await db.IsPostedAsync(entry.Id, ct);
        if (!entryPosted || !cleared.IsPosted)
        {
            throw new UnpostedSettlement();
        }

        if (cleared.AccountId != entry.AccountId)
        {
            throw new InvalidClearanceAccount();
        }

        if (cleared.CurrencyId != entry.CurrencyId)
        {
            throw new InvalidClearanceCurrency();
        }

        if (cleared.IsCredited == entry.Credited)
        {
            throw new InvalidClearanceEntry();
        }

        var entryBalance = await db.GetBalanceAsync(entry, ct);
        if (Round4(entryBalance) < Round4(settlement.Amount))
        {
            throw new InsufficientBalance(entryCode, settlement.Amount, clearedCode);
        }

        var clearedAmount = await db.GetClearedAmountAsync(settlement.TargetType, settlement.TargetId, null, ct);
        if (Round4(cleared.Amount - clearedAmount) < Round4(settlement.Amount))
        {
            throw new OverClearance(clearedCode, settlement.Amount);
        }

        var scale = db.AccountingOptions.ForexScale;
        var ratesMatch = Math.Round(entryRate, scale, MidpointRounding.AwayFromZero)
                         == Math.Round(clearedRate, scale, MidpointRounding.AwayFromZero);
        if (!ratesMatch && settlement.ForexAccountId is null)
        {
            throw new MissingForexAccount(Label(db.AccountingOptions, AccountType.NonOperatingRevenue));
        }

        if (settlement.TargetType != SettlementTarget.Balance
            && await db.Settlements.AnyAsync(a => a.EntryId == settlement.TargetId, ct))
        {
            throw new MixedSettlement("Settled", "Cleared");
        }

        if (await db.Settlements.AnyAsync(a => a.TargetId == settlement.EntryId && a.TargetType == SettlementTarget.Entry, ct))
        {
            throw new MixedSettlement("Cleared", "Settled");
        }

        if (entry.Compound || cleared.Compound)
        {
            throw new InvalidEntry();
        }

        if (!ratesMatch)
        {
            var entity = await db.RequireEntityAsync(entry.EntityId, ct);
            var reportingCurrency = await db.ReportingCurrencyIdAsync(entity, ct);
            Poster.AddForexRows(db, settlement, entry, entity, reportingCurrency, entryRate, clearedRate);
        }
    }

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static async Task<Clearable> LoadClearableAsync(AccountingDbContext db, string type, long id, CancellationToken ct)
    {
        if (type == SettlementTarget.Balance)
        {
            var balance = await db.Unscoped<Balance>().Include(b => b.ExchangeRate).FirstOrDefaultAsync(b => b.Id == id, ct)
                ?? throw new MissingAccount("Settlement cleared balance");
            var rate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == balance.ExchangeRateId, ct);
            return new Clearable(type, balance.Id, balance.AccountId, balance.CurrencyId, balance.BalanceType == Side.Credit, true,
                balance.Amount, rate.Rate, balance.EntryKind, false);
        }

        var entry = await db.Unscoped<Entry>().FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new MissingAccount("Settlement cleared entry");
        var entryRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct);
        return new Clearable(type, entry.Id, entry.AccountId, entry.CurrencyId, entry.Credited,
            await db.IsPostedAsync(entry.Id, ct), await db.GetAmountAsync(entry, ct), entryRate.Rate,
            entry.EntryKind, entry.Compound);
    }
}
