using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/ExchangeRateTest.php.</summary>
public class ExchangeRateTests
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

    /// <summary>A rate of 10 valid from now to a month on, for a currency.</summary>
    private static ExchangeRate NewRate(Currency currency, long entityId) => new()
    {
        ValidFrom = DateTime.Now,
        ValidTo = DateTime.Now.AddMonths(1),
        CurrencyId = currency.Id,
        Rate = 10m,
        EntityId = entityId,
    };

    [Fact]
    public async Task ExchangeRateRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync("EUR");
        var rate = NewRate(currency, h.Entity.Id);
        h.Db.ExchangeRates.Add(rate);
        await h.Db.SaveChangesAsync();

        var loaded = await h.Db.ExchangeRates.Include(r => r.Currency).SingleAsync(r => r.Id == rate.Id);
        Assert.Equal(currency.Name, loaded.Currency!.Name);
        Assert.Equal($"ExchangeRate: 10.00 for {Labels.Currency(currency)} from {rate.ValidFrom:yyyy-MM-dd}", Labels.ExchangeRate(loaded, currency, withType: true));
        Assert.Equal($"10.00 for {Labels.Currency(currency)} from {rate.ValidFrom:yyyy-MM-dd}", Labels.ExchangeRate(loaded, currency));
    }

    [Fact]
    public async Task ExchangeRateEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        var currency = await h.CurrencyAsync(context: otherDb);
        otherDb.ExchangeRates.Add(NewRate(currency, other.Id));
        await otherDb.SaveChangesAsync();

        Assert.Single(await otherDb.ExchangeRates.ToListAsync());
        Assert.Empty(await h.Db.ExchangeRates.ToListAsync());
    }

    [Fact]
    public async Task ExchangeRateRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var rate = NewRate(await h.CurrencyAsync(context: db), h.Entity.Id);
        db.ExchangeRates.Add(rate);
        await db.SaveChangesAsync();

        db.Remove(rate);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(rate.Id, recycled.RecyclableId);
        Assert.Equal(typeof(ExchangeRate).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(rate));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(rate.DeletedAt);

        // Force delete: the rate is destroyed, and cannot be restored
        await db.ForceDeleteAsync(rate);
        Assert.Empty(await db.ExchangeRates.ToListAsync());
        Assert.Equal(1, await db.ExchangeRates.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(rate.DeletedAt);
        Assert.NotNull(rate.DestroyedAt);

        Assert.False(await db.RestoreAsync(rate));
        Assert.NotNull(rate.DeletedAt);
        Assert.NotNull(rate.DestroyedAt);
    }
}
