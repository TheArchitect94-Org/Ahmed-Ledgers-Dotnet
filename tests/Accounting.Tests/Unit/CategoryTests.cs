using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/CategoryTest.php. The upstream relationship test picks a random configured account type; this
/// port uses a receivable, and the labels are checked against the configured account type names.
/// </summary>
public class CategoryTests
{
    private const AccountType Type = AccountType.Receivable;

    /// <summary>An account in the harness's reporting currency, in an optional category.</summary>
    private static async Task<Account> AccountAsync(Harness h, AccountType type, long? categoryId = null)
    {
        var account = new Account
        {
            Name = $"{type} account",
            AccountType = type,
            CategoryId = categoryId,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        h.Db.Accounts.Add(account);
        await h.Db.SaveChangesAsync();
        return account;
    }

    /// <summary>A category of an entity, saved through the context given.</summary>
    private static async Task<Category> CategoryAsync(AccountingDbContext db, long entityId, string name, AccountType type)
    {
        var category = new Category { Name = name, CategoryType = type, EntityId = entityId };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    /// <summary>A balance of the account in the harness's current period, at a rate of 1.</summary>
    private static async Task BalanceAsync(Harness h, Account account, EntryType type, decimal value, DateTime date)
    {
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            BalanceType = type,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            ReportingPeriodId = h.Period.Id,
            CurrencyId = h.Currency.Id,
            TransactionDate = date,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>Another entity with a reporting currency, set up with nobody logged in.</summary>
    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Fact]
    public async Task CategoryRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var category = await CategoryAsync(h.Db, h.Entity.Id, "Clients", Type);
        var account = await AccountAsync(h, Type, category.Id);

        var loaded = await h.Db.Categories.Include(c => c.Accounts).SingleAsync(c => c.Id == category.Id);
        Assert.Equal(account.Name, loaded.Accounts.Single().Name);
        Assert.Equal($"{Labels.AccountType(h.Options, Type)} Category: {category.Name}", Labels.Category(h.Options, loaded, withType: true));
        Assert.Equal(category.Name, Labels.Category(h.Options, loaded));
        Assert.Equal(Labels.AccountType(h.Options, Type), Labels.AccountType(h.Options, loaded.CategoryType));
    }

    [Fact]
    public async Task CategoryEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        await CategoryAsync(otherDb, other.Id, "Clients", Type);

        Assert.Single(await otherDb.Categories.ToListAsync());
        Assert.Empty(await h.Db.Categories.ToListAsync());
    }

    [Fact]
    public async Task CategoryRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var category = await CategoryAsync(db, h.Entity.Id, "Clients", Type);

        db.Remove(category);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(category.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Category).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(category));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(category.DeletedAt);

        // Force delete: the category is destroyed, and cannot be restored
        await db.ForceDeleteAsync(category);
        Assert.Empty(await db.Categories.ToListAsync());
        Assert.Equal(1, await db.Categories.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(category.DeletedAt);
        Assert.NotNull(category.DestroyedAt);

        Assert.False(await db.RestoreAsync(category));
        Assert.NotNull(category.DeletedAt);
        Assert.NotNull(category.DestroyedAt);
    }

    [Fact]
    public async Task CategoryAccountsBalances()
    {
        await using var h = await Harness.CreateAsync();
        var clients = await CategoryAsync(h.Db, h.Entity.Id, "Category One", AccountType.Receivable);
        var revenue = await CategoryAsync(h.Db, h.Entity.Id, "Category Two", AccountType.OperatingRevenue);

        var account1 = await AccountAsync(h, AccountType.Receivable, clients.Id);
        var account2 = await AccountAsync(h, AccountType.OperatingRevenue, revenue.Id);
        var account3 = await AccountAsync(h, AccountType.Receivable, clients.Id);

        var opening = new DateTime(DateTime.Now.Year, 1, 1);
        for (var i = 0; i < 3; i++)
        {
            await BalanceAsync(h, account1, EntryType.Debit, 50m, opening);
        }

        for (var i = 0; i < 2; i++)
        {
            await BalanceAsync(h, account1, EntryType.Credit, 40m, opening);
        }

        // A client invoice of 100 on the revenue account, to the client account 3
        var invoice = new ClientInvoice { AccountId = account3.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        invoice.AddLineItem(Harness.LineItem(account2, 100m));
        await h.Db.PostAsync(invoice);

        var start = h.Entity.PeriodStartFor(DateTime.Now);
        var clientBalances = await h.Db.CategoryBalancesAsync(clients, start);
        var revenueBalances = await h.Db.CategoryBalancesAsync(revenue, start);

        Assert.Equal(new[] { account1.Id, account3.Id }, clientBalances.Accounts.Select(a => a.Account.Id).ToArray());
        Assert.Equal(170m, clientBalances.Total);
        Assert.Equal(account2.Id, revenueBalances.Accounts[0].Account.Id);
        Assert.Equal(-100m, revenueBalances.Total);

        var twoWeeksAgo = await h.Db.CategoryBalancesAsync(revenue, DateTime.Now.AddDays(-14));
        Assert.Equal(-100m, twoWeeksAgo.Total);
    }
}
