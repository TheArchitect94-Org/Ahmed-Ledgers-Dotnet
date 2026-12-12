using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Data.Rules;

internal sealed class StampRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is AccountingModel;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        if (entry.State == EntityState.Added)
        {
            if (entry.Entity is AccountingModel added)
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
        else if (entry.Entity is AccountingModel modified)
        {
            modified.UpdatedAt = now;
        }

        return Task.CompletedTask;
    }
}
