using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Accounting.Data.Rules;

internal interface ISaveRule
{
    bool Applies(EntityEntry entry);

    Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct);
}
