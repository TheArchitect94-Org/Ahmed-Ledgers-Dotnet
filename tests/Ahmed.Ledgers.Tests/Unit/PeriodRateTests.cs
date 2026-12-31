using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Tests.Unit;

public class PeriodRateTests
{
    private static async Task<Period> PeriodAsync(Harness h, LedgerDbContext db, int year)
    {
        var period = new Period { CalendarYear = year, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(period);
        await db.SaveChangesAsync();
        return period;
    }

    [Fact]
    public async Task PeriodRateRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var exchangeRate = await h.ExchangeRateAsync(2.5m, currency, context: db);
        var period = await PeriodAsync(h, db, 2025);

        var periodRate = new PeriodRate { ExchangeRateId = exchangeRate.Id, PeriodId = period.Id };
        db.PeriodRates.Add(periodRate);
        await db.SaveChangesAsync();

        var loaded = await db.PeriodRates
            .Include(c => c.ExchangeRate).ThenInclude(e => e!.Currency)
            .Include(c => c.Period)
            .SingleAsync(c => c.Id == periodRate.Id);

        Assert.Equal(exchangeRate.Rate, loaded.ExchangeRate!.Rate);
        Assert.Equal(currency.Id, loaded.ExchangeRate.Currency!.Id);
        Assert.Equal(period.CalendarYear, loaded.Period!.CalendarYear);
    }

    [Fact]
    public async Task PeriodRateEntityScope()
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
        var period = new Period { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = newEntity.Id };
        otherDb.Periods.Add(period);
        await otherDb.SaveChangesAsync();

        otherDb.PeriodRates.Add(new PeriodRate { ExchangeRateId = exchangeRate.Id, PeriodId = period.Id, EntityId = newEntity.Id });
        await otherDb.SaveChangesAsync();

        Assert.Equal(1, await otherDb.PeriodRates.CountAsync());
        Assert.Equal(0, await h.Db.PeriodRates.CountAsync());
    }

    [Fact]
    public async Task PeriodRateRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var exchangeRate = await h.ExchangeRateAsync(1m, context: db);
        var period = await PeriodAsync(h, db, 2025);

        db.PeriodRates.Add(new PeriodRate { ExchangeRateId = exchangeRate.Id, PeriodId = period.Id });
        await db.SaveChangesAsync();

        Assert.Empty(await db.Tombstones.ToListAsync());
    }

    [Fact]
    public async Task PeriodRateDuplicate()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var rate = await h.ExchangeRateAsync(1m, context: db);
        var period = await PeriodAsync(h, db, 2025);

        db.PeriodRates.Add(new PeriodRate { ExchangeRateId = rate.Id, PeriodId = period.Id });
        await db.SaveChangesAsync();

        db.PeriodRates.Add(new PeriodRate { ExchangeRateId = (await h.ExchangeRateAsync(1m, context: db)).Id, PeriodId = period.Id });
        await db.SaveChangesAsync();

        var otherPeriod = await PeriodAsync(h, db, 2024);
        db.PeriodRates.Add(new PeriodRate { ExchangeRateId = rate.Id, PeriodId = otherPeriod.Id });
        await db.SaveChangesAsync();

        db.PeriodRates.Add(new PeriodRate { ExchangeRateId = rate.Id, PeriodId = period.Id });
        var ex = await Assert.ThrowsAsync<DuplicatePeriodRate>(() => db.SaveChangesAsync());

        var currency = await db.Currencies.FirstAsync(c => c.Id == rate.CurrencyId);
        Assert.Contains($"A Period Rate already exists for {currency.CurrencyCode} for {period.CalendarYear}", ex.Message);
    }
}
