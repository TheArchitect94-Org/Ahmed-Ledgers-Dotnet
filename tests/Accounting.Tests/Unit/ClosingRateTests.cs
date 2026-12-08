using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/ClosingRateTest.php. The upstream toString assertions are not ported, as the C# models have
/// no such members. Upstream's recycling test never deletes its closing rate, so its port checks that nothing was recycled.
/// </summary>
public class ClosingRateTests
{
    /// <summary>A reporting period of the entity in a calendar year other than the harness's current one.</summary>
    private static async Task<ReportingPeriod> PeriodAsync(Harness h, AccountingDbContext db, int year)
    {
        var period = new ReportingPeriod { CalendarYear = year, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(period);
        await db.SaveChangesAsync();
        return period;
    }

    [Fact]
    public async Task ClosingRateRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var exchangeRate = await h.ExchangeRateAsync(2.5m, currency, context: db);
        var period = await PeriodAsync(h, db, 2025);

        var closingRate = new ClosingRate { ExchangeRateId = exchangeRate.Id, ReportingPeriodId = period.Id };
        db.ClosingRates.Add(closingRate);
        await db.SaveChangesAsync();

        var loaded = await db.ClosingRates
            .Include(c => c.ExchangeRate).ThenInclude(e => e!.Currency)
            .Include(c => c.ReportingPeriod)
            .SingleAsync(c => c.Id == closingRate.Id);

        Assert.Equal(exchangeRate.Rate, loaded.ExchangeRate!.Rate);
        Assert.Equal(currency.Id, loaded.ExchangeRate.Currency!.Id);
        Assert.Equal(period.CalendarYear, loaded.ReportingPeriod!.CalendarYear);
    }

    [Fact]
    public async Task ClosingRateEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var newEntity = new Entity { Name = "Other entity" };
        h.Db.Entities.Add(newEntity);
        await h.Db.SaveChangesAsync();

        await using var otherDb = h.ContextFor(newEntity.Id);
        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = newEntity.Id };
        otherDb.Currencies.Add(currency);
        await otherDb.SaveChangesAsync();
        var exchangeRate = new ExchangeRate { CurrencyId = currency.Id, ValidFrom = DateTime.Now.AddDays(-1), Rate = 1m, EntityId = newEntity.Id };
        otherDb.ExchangeRates.Add(exchangeRate);
        var period = new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = newEntity.Id };
        otherDb.ReportingPeriods.Add(period);
        await otherDb.SaveChangesAsync();

        otherDb.ClosingRates.Add(new ClosingRate { ExchangeRateId = exchangeRate.Id, ReportingPeriodId = period.Id, EntityId = newEntity.Id });
        await otherDb.SaveChangesAsync();

        Assert.Equal(1, await otherDb.ClosingRates.CountAsync());
        Assert.Equal(0, await h.Db.ClosingRates.CountAsync());
    }

    [Fact]
    public async Task ClosingRateRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var exchangeRate = await h.ExchangeRateAsync(1m, context: db);
        var period = await PeriodAsync(h, db, 2025);

        db.ClosingRates.Add(new ClosingRate { ExchangeRateId = exchangeRate.Id, ReportingPeriodId = period.Id });
        await db.SaveChangesAsync();

        Assert.Empty(await db.RecycledObjects.ToListAsync());
    }

    [Fact]
    public async Task ClosingRateDuplicate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var rate = await h.ExchangeRateAsync(1m, context: db);
        var period = await PeriodAsync(h, db, 2025);

        db.ClosingRates.Add(new ClosingRate { ExchangeRateId = rate.Id, ReportingPeriodId = period.Id });
        await db.SaveChangesAsync();

        db.ClosingRates.Add(new ClosingRate { ExchangeRateId = (await h.ExchangeRateAsync(1m, context: db)).Id, ReportingPeriodId = period.Id });
        await db.SaveChangesAsync();

        var otherPeriod = await PeriodAsync(h, db, 2024);
        db.ClosingRates.Add(new ClosingRate { ExchangeRateId = rate.Id, ReportingPeriodId = otherPeriod.Id });
        await db.SaveChangesAsync();

        db.ClosingRates.Add(new ClosingRate { ExchangeRateId = rate.Id, ReportingPeriodId = period.Id });
        var ex = await Assert.ThrowsAsync<DuplicateClosingRate>(() => db.SaveChangesAsync());

        var currency = await db.Currencies.FirstAsync(c => c.Id == rate.CurrencyId);
        Assert.Contains($"A Closing Rate already exists for {currency.CurrencyCode} for {period.CalendarYear}", ex.Message);
    }
}
