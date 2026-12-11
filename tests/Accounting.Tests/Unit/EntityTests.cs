using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/EntityTest.php. The upstream "daughters" and "currencies" relationships are queries here,
/// since the entity has no collections of them. A missing entity is raised before the database is reached, so the upstream
/// QueryException on <c>entity_id</c> is a <see cref="MissingEntity"/>.
/// </summary>
public class EntityTests
{
    [Fact]
    public async Task EntityRelationships()
    {
        await using var h = await Harness.CreateAsync();

        // Nobody is logged in: the relationships span the entities of the test, and each record names its entity
        await using var db = h.AnonymousDb();

        var entity = new Entity { Name = "Parent entity" };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        // The reporting currency is set explicitly, as the upstream test does
        var currency = new Currency { Name = "Test Currency", CurrencyCode = "TST", EntityId = entity.Id };
        db.Currencies.Add(currency);
        await db.SaveChangesAsync();
        entity.CurrencyId = currency.Id;
        await db.SaveChangesAsync();

        var period = new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = entity.Id };
        db.ReportingPeriods.Add(period);

        var currency2 = new Currency { Name = "Test Currency 2", CurrencyCode = "TS2", EntityId = entity.Id };
        db.Currencies.Add(currency2);
        await db.SaveChangesAsync();

        var daughter = new Entity { Name = "Daughter entity", CurrencyId = currency2.Id, ParentId = entity.Id };
        var granddaughter = new Entity { Name = "Second daughter entity", CurrencyId = currency2.Id, ParentId = entity.Id };
        db.Entities.AddRange(daughter, granddaughter);
        await db.SaveChangesAsync();

        Assert.Equal(new[] { currency.Id, currency2.Id }, await db.Unscoped<Currency>().Where(c => c.EntityId == entity.Id).OrderBy(c => c.Id).Select(c => c.Id).ToArrayAsync());
        Assert.Equal(currency.Name, (await db.Entities.Include(e => e.Currency).SingleAsync(e => e.Id == entity.Id)).Currency!.Name);
        Assert.Equal(entity.Name, (await db.Currencies.Include(c => c.Entity).SingleAsync(c => c.Id == currency.Id)).Entity!.Name);

        var current = await db.GetCurrentReportingPeriodAsync(entity);
        Assert.Equal(period.CalendarYear, current.CalendarYear);
        Assert.Equal(1m, (await db.GetDefaultRateAsync(entity)).Rate);
        Assert.Equal($"Entity: {entity.Name}", Labels.Entity(entity, withType: true));
        Assert.Equal(entity.Name, Labels.Entity(entity));

        // The parent of the entity
        Assert.Null(entity.ParentId);
        Assert.Equal(entity.Name, (await db.Entities.Include(e => e.Parent).SingleAsync(e => e.Id == daughter.Id)).Parent!.Name);
        Assert.Equal(currency.Id, await db.ReportingCurrencyIdAsync(daughter));

        // The daughters of the entity, in the order they were added
        var daughters = await db.Entities.Where(e => e.ParentId == entity.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(new[] { daughter.Name, granddaughter.Name }, daughters.Select(e => e.Name).ToArray());
        Assert.Equal(currency.Id, await db.ReportingCurrencyIdAsync(granddaughter));
    }

    [Fact]
    public async Task EntityRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entity = new Entity { Name = "Recycled entity", CurrencyId = (await h.CurrencyAsync(context: db)).Id };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        db.Remove(entity);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(entity.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Entity).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(entity));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(entity.DeletedAt);

        // Force delete: the entity is destroyed, and cannot be restored
        await db.ForceDeleteAsync(entity);
        Assert.Equal(1, await db.Entities.CountAsync());
        Assert.Equal(2, await db.Entities.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(entity.DeletedAt);
        Assert.NotNull(entity.DestroyedAt);

        Assert.False(await db.RestoreAsync(entity));
        Assert.NotNull(entity.DeletedAt);
        Assert.NotNull(entity.DestroyedAt);
    }

    [Fact]
    public async Task UnauthenticatedUserEntity()
    {
        await using var h = await Harness.CreateAsync();
        await using var anonymous = h.AnonymousDb();

        // Nobody is logged in, and the account names no entity
        anonymous.Accounts.Add(new Account { Name = "Bank", AccountType = AccountType.Bank, CurrencyId = h.Currency.Id });

        await Assert.ThrowsAsync<MissingEntity>(() => anonymous.SaveChangesAsync());
    }

    [Fact]
    public async Task EntityLocale()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        var entity = new Entity { Name = "Default locale entity" };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();
        Assert.Equal("en_GB", entity.Locale);

        var arabic = new Entity { Name = "Arabic entity", Locale = "ar_BH" };
        db.Entities.Add(arabic);
        await db.SaveChangesAsync();
        Assert.Equal("ar_BH", arabic.Locale);
    }

    [Fact]
    public async Task EntityLocaleDefaultsToTheFirstConfiguredLocale()
    {
        await using var h = await Harness.CreateAsync(options => options.Locales = ["ar_BH", "en_GB"]);

        var entity = new Entity { Name = "Default locale entity" };
        h.Db.Entities.Add(entity);
        await h.Db.SaveChangesAsync();

        Assert.Equal("ar_BH", entity.Locale);
    }

    [Fact]
    public async Task EntityLocaleException()
    {
        await using var h = await Harness.CreateAsync();
        h.Db.Entities.Add(new Entity { Name = "Unconfigured entity", Locale = "en_US" });

        var error = await Assert.ThrowsAsync<UnconfiguredLocale>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Locale en_US is not configured", error.Message);
    }

    [Fact]
    public async Task EntityAmountLocalization()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        // The entity's reporting currency is euros, and the entity is in its default locale
        var euros = await h.CurrencyAsync("EUR", context: db);
        var entity = await db.Entities.SingleAsync(e => e.Id == h.Entity.Id);
        entity.CurrencyId = euros.Id;
        await db.SaveChangesAsync();

        Assert.Equal("€1,234,567.89", await db.LocalizeAmountAsync(entity, 1234567.891m));
        Assert.Equal("1.234.567,89 €", await db.LocalizeAmountAsync(entity, 1234567.891m, "EUR", "de_DE"));
    }

    [Fact]
    public async Task EntityReportingCurrencyException()
    {
        await using var h = await Harness.CreateAsync();
        var entity = new Entity { Name = "No currency entity" };
        h.Db.Entities.Add(entity);
        await h.Db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<MissingReportingCurrency>(() => h.Db.ReportingCurrencyIdAsync(entity));
        Assert.Equal("Entity 'No currency entity' has no Reporting Currency defined", error.Message);
    }
}
