using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/VatTest.php.</summary>
public class VatTests
{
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

    /// <summary>A VAT code of 10% with a control account, in the context given.</summary>
    private static async Task<Vat> VatAsync(Harness h, AccountingDbContext db, long entityId)
    {
        var control = new Account
        {
            Name = "VAT control",
            AccountType = AccountType.Control,
            CurrencyId = h.Currency.Id,
            EntityId = entityId,
        };
        db.Accounts.Add(control);
        await db.SaveChangesAsync();

        var vat = new Vat { Name = "Standard", Code = "S", Rate = 10m, AccountId = control.Id, EntityId = entityId };
        db.Vats.Add(vat);
        await db.SaveChangesAsync();
        return vat;
    }

    [Fact]
    public async Task VatEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        var vat = await VatAsync(h, otherDb, other.Id);

        Assert.Equal("Vat: Standard (S) at 10.00%", Labels.Vat(vat, withType: true));
        Assert.Equal("Standard (S) at 10.00%", Labels.Vat(vat));
        Assert.Single(await otherDb.Vats.ToListAsync());
        Assert.Empty(await h.Db.Vats.ToListAsync());
    }

    [Fact]
    public async Task VatRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var vat = await h.VatAsync(10m, context: db);

        db.Remove(vat);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(vat.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Vat).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(vat));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(vat.DeletedAt);

        // Force delete: the VAT code is destroyed, and cannot be restored
        await db.ForceDeleteAsync(vat);
        Assert.Empty(await db.Vats.ToListAsync());
        Assert.Equal(1, await db.Vats.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(vat.DeletedAt);
        Assert.NotNull(vat.DestroyedAt);

        Assert.False(await db.RestoreAsync(vat));
        Assert.NotNull(vat.DeletedAt);
        Assert.NotNull(vat.DestroyedAt);
    }

    [Fact]
    public async Task MissingVatAccount()
    {
        await using var h = await Harness.CreateAsync();
        var vat = new Vat { Name = "Standard", Code = "S", Rate = 10m };
        h.Db.Vats.Add(vat);

        var error = await Assert.ThrowsAsync<MissingVatAccount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("10% VAT requires a Vat Account", error.Message);
    }

    [Fact]
    public async Task InvalidVatAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        h.Db.Vats.Add(new Vat { Name = "Standard", Code = "S", Rate = 10m, AccountId = receivable.Id });

        var error = await Assert.ThrowsAsync<InvalidAccountType>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Vat Account must be of Type Control", error.Message);
    }
}
