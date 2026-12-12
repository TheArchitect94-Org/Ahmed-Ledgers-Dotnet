using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class RecyclingRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State == EntityState.Deleted && entry.Entity is SoftDeletableModel;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        var softDeletable = (SoftDeletableModel)entry.Entity;
        // An entity has no entity of its own, so its recycle record is kept by the entity of the user who deleted it
        var recycledBy = entry.Entity switch
        {
            Entity self => db.CurrentEntityId ?? self.Id,
            SegregatedModel segregated => segregated.EntityId,
            _ => (long?)null,
        };
        // Recycling only functions when a user is signed in
        if (softDeletable.DestroyedAt is null && db.CurrentUserId is not null && recycledBy is { } recyclerEntityId && IsRecyclable(entry.Entity))
        {
            db.Tombstones.Add(new Tombstone
            {
                EntityId = recyclerEntityId,
                UserId = db.CurrentUserId,
                SubjectId = softDeletable.Id,
                SubjectType = entry.Entity.GetType().FullName ?? entry.Entity.GetType().Name,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        return Task.CompletedTask;
    }

    private static bool IsRecyclable(object entity) => entity is not (Posting or Settlement or AppliedTax or Tombstone);
}
