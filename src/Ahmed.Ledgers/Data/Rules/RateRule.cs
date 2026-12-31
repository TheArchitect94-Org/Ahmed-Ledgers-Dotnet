using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class RateRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is ExchangeRate;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        var rate = (ExchangeRate)entry.Entity;
        rate.Rate = Math.Abs(rate.Rate);
        return Task.CompletedTask;
    }

}
