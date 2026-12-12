using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class PeriodRateRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is PeriodRate;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessPeriodRateAsync(db, (PeriodRate)entry.Entity, ct);


    private static async Task ProcessPeriodRateAsync(AccountingDbContext db, PeriodRate periodRate, CancellationToken ct)
    {
        var rate = periodRate.ExchangeRate ?? await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == periodRate.ExchangeRateId, ct);
        var period = periodRate.Period ?? await db.Unscoped<Period>().FirstAsync(p => p.Id == periodRate.PeriodId, ct);

        var duplicate = await db.Unscoped<PeriodRate>().AnyAsync(c =>
            c.PeriodId == period.Id && c.Id != periodRate.Id && c.ExchangeRate!.CurrencyId == rate.CurrencyId, ct);
        if (duplicate)
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == rate.CurrencyId, ct);
            throw new DuplicatePeriodRate(currency.CurrencyCode, period.CalendarYear);
        }
    }
}
