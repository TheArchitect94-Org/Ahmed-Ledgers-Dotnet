using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Tests.Unit;

public class TaxTests
{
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

    private static async Task<Tax> TaxAsync(Harness h, LedgerDbContext db, long entityId)
    {
        var control = new Account
        {
            Name = "Tax control",
            AccountType = AccountType.Control,
            CurrencyId = h.Currency.Id,
            EntityId = entityId,
        };
        db.Accounts.Add(control);
        await db.SaveChangesAsync();

        var tax = new Tax { Name = "Standard", Code = "S", Rate = 10m, AccountId = control.Id, EntityId = entityId };
        db.Taxes.Add(tax);
        await db.SaveChangesAsync();
        return tax;
    }

    [Fact]
    public async Task TaxEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        var tax = await TaxAsync(h, otherDb, other.Id);

        Assert.Equal("Tax: Standard (S) at 10.00%", Labels.Tax(tax, withType: true));
        Assert.Equal("Standard (S) at 10.00%", Labels.Tax(tax));
        Assert.Single(await otherDb.Taxes.ToListAsync());
        Assert.Empty(await h.Db.Taxes.ToListAsync());
    }

    [Fact]
    public async Task TaxRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var tax = await h.TaxAsync(10m, context: db);

        db.Remove(tax);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(tax.Id, recycled.SubjectId);
        Assert.Equal(typeof(Tax).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(tax));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(tax.DeletedAt);

        // Force delete: the tax code is destroyed, and cannot be restored
        await db.ForceDeleteAsync(tax);
        Assert.Empty(await db.Taxes.ToListAsync());
        Assert.Equal(1, await db.Taxes.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(tax.DeletedAt);
        Assert.NotNull(tax.DestroyedAt);

        Assert.False(await db.RestoreAsync(tax));
        Assert.NotNull(tax.DeletedAt);
        Assert.NotNull(tax.DestroyedAt);
    }

    [Fact]
    public async Task MissingTaxAccount()
    {
        await using var h = await Harness.CreateAsync();
        var tax = new Tax { Name = "Standard", Code = "S", Rate = 10m };
        h.Db.Taxes.Add(tax);

        var error = await Assert.ThrowsAsync<MissingTaxAccount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("10% tax requires a Tax Account", error.Message);
    }

    [Fact]
    public async Task InvalidTaxAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        h.Db.Taxes.Add(new Tax { Name = "Standard", Code = "S", Rate = 10m, AccountId = receivable.Id });

        var error = await Assert.ThrowsAsync<InvalidAccountType>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Tax Account must be of Type Control", error.Message);
    }
}
