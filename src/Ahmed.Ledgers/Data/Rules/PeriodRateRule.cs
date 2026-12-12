using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class PeriodRateRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is PeriodRate;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessPeriodRateAsync(db, (PeriodRate)entry.Entity, ct);


    private static async Task ProcessPeriodRateAsync(LedgerDbContext db, PeriodRate periodRate, CancellationToken ct)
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
