using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/CurrencyTest.php.</summary>
public class CurrencyTests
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

    [Fact]
    public async Task CurrencyRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(7m, currency);

        var loaded = await h.Db.Currencies
            .Include(c => c.ExchangeRates)
            .Include(c => c.Entity)
            .SingleAsync(c => c.Id == currency.Id);
        Assert.Equal(rate.Rate, loaded.ExchangeRates.Single().Rate);
        Assert.Equal(h.Entity.Name, loaded.Entity!.Name);
        Assert.Equal($"Currency: {currency.Name} (USD)", Labels.Currency(loaded, withType: true));
        Assert.Equal($"{currency.Name} (USD)", Labels.Currency(loaded));
    }

    [Fact]
    public async Task CurrencyEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        for (var i = 0; i < 3; i++)
        {
            otherDb.Currencies.Add(new Currency { Name = $"Currency {i}", CurrencyCode = $"C{i}", EntityId = other.Id });
        }

        await otherDb.SaveChangesAsync();

        // The three created here, and the reporting currency the other entity was set up with
        Assert.Equal(4, await otherDb.Currencies.CountAsync());

        // The harness entity sees only its reporting currency
        Assert.Equal(1, await h.Db.Currencies.CountAsync());
    }

    [Fact]
    public async Task CurrencyRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);

        db.Remove(currency);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(currency.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Currency).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(currency));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(currency.DeletedAt);

        // Force delete: the currency is destroyed, and cannot be restored. The reporting currency remains.
        await db.ForceDeleteAsync(currency);
        Assert.Equal(1, await db.Currencies.CountAsync());
        Assert.Equal(2, await db.Currencies.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(currency.DeletedAt);
        Assert.NotNull(currency.DestroyedAt);

        Assert.False(await db.RestoreAsync(currency));
        Assert.NotNull(currency.DeletedAt);
        Assert.NotNull(currency.DestroyedAt);
    }
}
