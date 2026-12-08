using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>Entity lookups, and the defaults that the Laravel package creates on first use (default exchange rate, current reporting period).</summary>
public static class Entities
{
    /// <summary>A query over <typeparamref name="T"/> that is not limited to the current entity. Soft deletes still apply.</summary>
    public static IQueryable<T> Unscoped<T>(this AccountingDbContext db) where T : class =>
        db.Set<T>().IgnoreQueryFilters([AccountingDbContext.EntityFilter]);

    /// <summary>Loads an entity by id.</summary>
    public static async Task<Entity> RequireEntityAsync(this AccountingDbContext db, long entityId, CancellationToken ct = default)
    {
        return await db.Entities.FirstOrDefaultAsync(e => e.Id == entityId, ct)
            ?? throw new MissingEntity($"Entity {entityId} does not exist or is deleted.");
    }

    /// <summary>
    /// The entity for a record that sets no entity: the current user's entity.
    /// </summary>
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

    /// <summary>
    /// The entity's current exchange rate for its own currency, created at 1 if there is none. The rate is added to the
    /// context and saved with the next save. The pipeline uses this form.
    /// </summary>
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

    /// <summary>The entity's default exchange rate, creating and saving it if there is none (the Laravel package's default_rate).</summary>
    public static async Task<ExchangeRate> GetDefaultRateAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        var rate = await db.FindOrAddDefaultRateAsync(entity, ct);
        if (db.Entry(rate).State == Microsoft.EntityFrameworkCore.EntityState.Added)
        {
            await db.SaveChangesAsync(ct);
        }

        return rate;
    }

    /// <summary>
    /// Throws <see cref="EntityMismatch"/> when a user is signed in to an entity other than the given one. Without a signed in
    /// user, or for the user's own entity, any entity may be asked for.
    /// </summary>
    public static void RequireUserEntity(this AccountingDbContext db, Entity entity)
    {
        if (db.CurrentEntityId is { } userEntityId && userEntityId != entity.Id)
        {
            throw new EntityMismatch(entity.Name);
        }
    }

    /// <summary>The reporting period that contains <paramref name="date"/>. Throws if the entity has none for that year.</summary>
    public static async Task<ReportingPeriod> GetPeriodAsync(this AccountingDbContext db, DateTime date, Entity entity, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var year = Periods.Year(date, entity.YearStart);
        return await db.Unscoped<ReportingPeriod>()
                   .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == year, ct)
               ?? throw new MissingReportingPeriod(entity.Name, year);
    }

    /// <summary>
    /// The reporting period of the year containing <paramref name="date"/>, or a new one that is added to the context.
    /// </summary>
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

    /// <summary>
    /// The entity's reporting period for the current year, created (and saved) if there is none, as the Laravel package does on first use.
    /// </summary>
    public static async Task<ReportingPeriod> GetCurrentReportingPeriodAsync(this AccountingDbContext db, Entity entity, CancellationToken ct = default)
    {
        var period = await db.FindOrAddPeriodAsync(DateTime.Now, entity, ct);
        if (db.Entry(period).State == Microsoft.EntityFrameworkCore.EntityState.Added)
        {
            await db.SaveChangesAsync(ct);
        }

        return period;
    }

    /// <summary>
    /// The amount formatted for the entity's locale, or the given one, with the symbol of the currency: the entity's reporting
    /// currency unless a currency code is given. This is the Laravel package's <c>localizeAmount</c>.
    /// </summary>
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

        // The .NET pattern codes place the symbol before (0, 2) or after (1, 3) the number, with a space when it has one. A
        // space is a no-break space, as the ICU formats of PHP's number formatter give it.
        return numberFormat.CurrencyPositivePattern switch
        {
            0 => sign + symbol + number,
            1 => sign + number + symbol,
            2 => sign + symbol + " " + number,
            _ => sign + number + " " + symbol,
        };
    }

    /// <summary>The symbol of a currency in a culture: the culture's own when its region uses the currency, else any region's.</summary>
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
