using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class StampRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is LedgerModel;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        if (entry.State == EntityState.Added)
        {
            if (entry.Entity is LedgerModel added)
            {
                added.CreatedAt = now;
                added.UpdatedAt = now;
            }

            // A link takes the entity of its entry, which is set when the link is processed.
            if (entry.Entity is SegregatedModel segregated && segregated.EntityId == 0 && entry.Entity is not EntryDocument)
            {
                segregated.EntityId = db.ResolveEntityId(0);
            }
        }
        else if (entry.Entity is LedgerModel modified)
        {
            modified.UpdatedAt = now;
        }

        return Task.CompletedTask;
    }
}
