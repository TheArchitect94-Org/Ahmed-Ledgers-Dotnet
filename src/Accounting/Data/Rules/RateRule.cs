using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class RateRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is ExchangeRate;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        var rate = (ExchangeRate)entry.Entity;
        rate.Rate = Math.Abs(rate.Rate);
        return Task.CompletedTask;
    }

}
