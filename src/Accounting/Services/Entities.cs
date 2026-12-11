using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

public static class Entities
{
    /// <summary>A query over <typeparamref name="T"/> that is not limited to the current entity.</summary>
    public static IQueryable<T> Unscoped<T>(this AccountingDbContext db) where T : class =>
        db.Set<T>().IgnoreQueryFilters([AccountingDbContext.EntityFilter]);

    /// <summary>Loads an entity by id.</summary>
    public static async Task<Entity> RequireEntityAsync(this AccountingDbContext db, long entityId, CancellationToken ct = default)
    {
        return await db.Entities.FirstOrDefaultAsync(e => e.Id == entityId, ct)
            ?? throw new MissingEntity($"Entity {entityId} does not exist or is deleted.");
    }

    /// <summary>The entity for a record that sets no entity: the current user's entity.</summary>
    public static long ResolveEntityId(this AccountingDbContext db, long entityId)
    {
        if (entityId != 0)
        {
            return entityId;
        }

        return db.CurrentEntityId ?? throw new MissingEntity();
    }

    /// <summary>The entity's reporting currency: its parent's currency when it has a parent, otherwise its own.</summary>
    public static async Task<long> ReportingCurrencyIdAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        if (entity.ParentId is { } parentId)
        {
            var parent = await db.RequireEntityAsync(parentId, ct);
            return parent.CurrencyId ?? throw new MissingReportingCurrency(parent.Name);
        }

        return entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
    }

    /// <summary>The entity's current exchange rate for its own currency, created at 1 if there is none.</summary>
    public static async Task<ExchangeRate> FindOrAddDefaultRateAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        var now = DateTime.Now;
        var existing = await db.Unscoped<ExchangeRate>()
            .Where(r => r.EntityId == entity.Id && r.CurrencyId == entity.CurrencyId && r.ValidFrom <= now)
            .OrderByDescending(r => r.ValidFrom)
            .FirstOrDefaultAsync(ct);
        if (existing is not null)
        {
            return existing;
        }

        var rate = new ExchangeRate
        {
            ValidFrom = Periods.ToSecond(now),
            CurrencyId = await db.ReportingCurrencyIdAsync(entity, ct),
            Rate = 1m,
            EntityId = entity.Id,
        };
        db.ExchangeRates.Add(rate);
        return rate;
    }

    public static async Task<ExchangeRate> GetDefaultRateAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        var rate = await db.FindOrAddDefaultRateAsync(entity, ct);
        if (db.Entry(rate).State == Microsoft.EntityFrameworkCore.EntityState.Added)
        {
            await db.SaveChangesAsync(ct);
        }

        return rate;
    }

    /// <summary>Throws <see cref="EntityMismatch"/> when a user is signed in to an entity other than the given one.</summary>
    public static void RequireUserEntity(this AccountingDbContext db, Entity entity)
    {
        if (db.CurrentEntityId is { } userEntityId && userEntityId != entity.Id)
        {
            throw new EntityMismatch(entity.Name);
        }
    }

    /// <summary>The reporting period that contains <paramref name="date"/>.</summary>
    public static async Task<ReportingPeriod> GetPeriodAsync(this AccountingDbContext db, DateTime date, Entity entity, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var year = Periods.Year(date, entity.YearStart);
        return await db.Unscoped<ReportingPeriod>()
                   .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == year, ct)
               ?? throw new MissingReportingPeriod(entity.Name, year);
    }

    /// <summary>The reporting period of the year containing <paramref name="date"/>.</summary>
    public static async Task<ReportingPeriod> FindOrAddPeriodAsync(this AccountingDbContext db, DateTime date, Entity entity, CancellationToken ct = default)
    {
        var year = Periods.Year(date, entity.YearStart);
        var existing = await db.Unscoped<ReportingPeriod>()
            .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == year, ct);
        if (existing is not null)
        {
            return existing;
        }

        var count = await db.Unscoped<ReportingPeriod>().IgnoreQueryFilters()
            .CountAsync(p => p.EntityId == entity.Id, ct);
        var period = new ReportingPeriod
        {
            CalendarYear = year,
            PeriodCount = count + 1,
            EntityId = entity.Id,
        };
        db.ReportingPeriods.Add(period);
        return period;
    }

    public static async Task<ReportingPeriod> GetCurrentReportingPeriodAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        var period = await db.FindOrAddPeriodAsync(DateTime.Now, entity, ct);
        if (db.Entry(period).State == Microsoft.EntityFrameworkCore.EntityState.Added)
        {
            await db.SaveChangesAsync(ct);
        }

        return period;
    }

    /// <summary>The amount formatted for the entity's locale, or the given one, with the symbol of the currency.</summary>
    public static async Task<string> LocalizeAmountAsync(this AccountingDbContext db, Entity entity, decimal amount, string? currencyCode = null,
        string? locale = null, CancellationToken ct = default)
    {
        var code = currencyCode;
        if (code is null)
        {
            var currencyId = await db.ReportingCurrencyIdAsync(entity, ct);
            code = await db.Unscoped<Currency>().Where(c => c.Id == currencyId).Select(c => c.CurrencyCode).SingleAsync(ct);
        }

        var culture = CultureInfo.GetCultureInfo((locale ?? entity.Locale).Replace('_', '-'));
        var numberFormat = culture.NumberFormat;
        var symbol = CurrencySymbol(code, culture);
        var sign = amount < 0 ? numberFormat.NegativeSign : "";
        var number = Math.Abs(amount).ToString("N2", culture);

        return numberFormat.CurrencyPositivePattern switch
        {
            0 => sign + symbol + number,
            1 => sign + number + symbol,
            2 => sign + symbol + " " + number,
            _ => sign + number + " " + symbol,
        };
    }

    private static string CurrencySymbol(string currencyCode, CultureInfo culture)
    {
        var own = new RegionInfo(culture.Name);
        if (own.ISOCurrencySymbol == currencyCode)
        {
            return own.CurrencySymbol;
        }

        var region = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(c => new RegionInfo(c.Name))
            .FirstOrDefault(r => r.ISOCurrencySymbol == currencyCode);
        return region?.CurrencySymbol ?? currencyCode;
    }

    /// <summary>The first day of the entity's reporting period containing <paramref name="date"/>.</summary>
    public static DateTime PeriodStartFor(this Entity entity, DateTime date) => Periods.PeriodStart(date, entity.YearStart);

    /// <summary>The last day of the entity's reporting period containing <paramref name="date"/>.</summary>
    public static DateTime PeriodEndFor(this Entity entity, DateTime date) => Periods.PeriodEnd(date, entity.YearStart);
}
