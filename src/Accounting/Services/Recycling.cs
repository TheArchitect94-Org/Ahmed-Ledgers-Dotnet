using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>Restoring and force deleting soft deleted records.</summary>
public static class Recycling
{
    /// <summary>Restores a soft deleted record.</summary>
    public static async Task<bool> RestoreAsync(this AccountingDbContext db, SoftDeletableModel model, CancellationToken ct = default)
    {
        if (model.DestroyedAt is not null)
        {
            return false;
        }

        if (db.CurrentUserId is not null)
        {
            var typeName = model.GetType().FullName;
            var recycled = await db.RecycledObjects
                .Where(r => r.RecyclableId == model.Id && r.RecyclableType == typeName)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            if (recycled is not null)
            {
                db.Remove(recycled);
            }
        }

        model.DeletedAt = null;
        model.UpdatedAt = Periods.ToSecond(DateTime.Now);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Force deletes a record: it is marked destroyed, and then soft deleted without being recycled.</summary>
    public static async Task ForceDeleteAsync(this AccountingDbContext db, SoftDeletableModel model, CancellationToken ct = default)
    {
        model.DestroyedAt = Periods.ToSecond(DateTime.Now);
        db.Remove(model);
        await db.SaveChangesAsync(ct);
    }
}
