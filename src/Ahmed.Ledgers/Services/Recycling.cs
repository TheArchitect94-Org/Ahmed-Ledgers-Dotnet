using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>Restoring and force deleting soft deleted records.</summary>
public static class Recycling
{
    /// <summary>Restores a soft deleted record.</summary>
    public static async Task<bool> RestoreAsync(this LedgerDbContext db, SoftDeletableModel model, CancellationToken ct = default)
    {
        if (model.DestroyedAt is not null)
        {
            return false;
        }

        if (db.CurrentUserId is not null)
        {
            var typeName = model.GetType().FullName;
            var legacyTypeName = "Accounting.Models." + model.GetType().Name;
            var recycled = await db.Tombstones
                .Where(r => r.SubjectId == model.Id && (r.SubjectType == typeName || r.SubjectType == legacyTypeName))
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            if (recycled is not null)
            {
                db.Remove(recycled);
            }
        }

        model.DeletedAt = null;
        model.UpdatedAt = PeriodMath.ToSecond(DateTime.Now);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Force deletes a record: it is marked destroyed, and then soft deleted without being recycled.</summary>
    public static async Task ForceDeleteAsync(this LedgerDbContext db, SoftDeletableModel model, CancellationToken ct = default)
    {
        model.DestroyedAt = PeriodMath.ToSecond(DateTime.Now);
        db.Remove(model);
        await db.SaveChangesAsync(ct);
    }
}
