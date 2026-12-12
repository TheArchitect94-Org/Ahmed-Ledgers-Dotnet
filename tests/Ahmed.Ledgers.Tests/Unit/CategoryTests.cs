using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class CategoryTests
{
    private const AccountType Type = AccountType.Receivable;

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

    private static async Task<Category> CategoryAsync(LedgerDbContext db, long entityId, string name, AccountType type)
    {
        var category = new Category { Name = name, CategoryType = type, EntityId = entityId };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    private static async Task BalanceAsync(Harness h, Account account, Side type, decimal value, DateTime date)
    {
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            BalanceType = type,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            PeriodId = h.Period.Id,
            CurrencyId = h.Currency.Id,
            EntryDate = date,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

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

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(category.Id, recycled.SubjectId);
        Assert.Equal(typeof(Category).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(category));
        Assert.Empty(await db.Tombstones.ToListAsync());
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
            await BalanceAsync(h, account1, Side.Debit, 50m, opening);
        }

        for (var i = 0; i < 2; i++)
        {
            await BalanceAsync(h, account1, Side.Credit, 40m, opening);
        }

        // A client invoice of 100 on the revenue account, to the client account 3
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account3.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        invoice.AddLine(Harness.Line(account2, 100m));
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
