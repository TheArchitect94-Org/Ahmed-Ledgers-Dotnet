using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Ahmed.Ledgers.Data.Rules;

internal interface ISaveRule
{
    bool Applies(EntityEntry entry);

    Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct);
}
