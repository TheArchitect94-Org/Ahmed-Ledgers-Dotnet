using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class EntityRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Entity;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        ValidateEntity(db, (Entity)entry.Entity);
        return Task.CompletedTask;
    }


    private static void ValidateEntity(LedgerDbContext db, Entity entity)
    {
        var options = db.LedgerOptions;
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
