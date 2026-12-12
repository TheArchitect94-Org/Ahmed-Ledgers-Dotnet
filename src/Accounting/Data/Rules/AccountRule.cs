using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class AccountRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Account;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessAccountAsync(db, entry, (Account)entry.Entity, ct);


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
                throw new InvalidCategoryType(Entries.Rules.Label(options, account.AccountType), Entries.Rules.Label(options, category.CategoryType));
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
            throw new InvalidParentAccount("must be of Type " + Entries.Rules.Label(options, parent.AccountType));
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

    private static string UpperFirst(string value) =>
        string.IsNullOrEmpty(value) ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
