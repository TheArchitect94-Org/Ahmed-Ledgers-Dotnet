using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class EntityRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Entity;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        ValidateEntity(db, (Entity)entry.Entity);
        return Task.CompletedTask;
    }


    private static void ValidateEntity(AccountingDbContext db, Entity entity)
    {
        var options = db.AccountingOptions;
        if (string.IsNullOrEmpty(entity.Locale))
        {
            entity.Locale = options.Locales[0];
        }
        else if (!options.Locales.Contains(entity.Locale))
        {
            throw new UnconfiguredLocale(entity.Locale);
        }
    }
}
