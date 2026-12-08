using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>
/// Restoring and force deleting soft deleted records. A soft delete by a signed in user records a <see cref="RecycledObject"/>,
/// so that the last recycler can restore the record. A destroyed (force deleted) record cannot be restored, and force deleting
/// records nothing. These are the Recycling trait's <c>restore</c> and <c>forceDelete</c> of the Laravel package.
/// </summary>
public static class Recycling
{
    /// <summary>
    /// Restores a soft deleted record. When a user is signed in, the last recycled object of the record is removed. A destroyed
    /// record is not restored.
    /// </summary>
    /// <returns>False when the record is destroyed, and so was not restored.</returns>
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

    /// <summary>
    /// Force deletes a record: it is marked destroyed, and then soft deleted without being recycled. A destroyed record cannot be restored.
    /// </summary>
    public static async Task ForceDeleteAsync(this AccountingDbContext db, SoftDeletableModel model, CancellationToken ct = default)
    {
        model.DestroyedAt = Periods.ToSecond(DateTime.Now);
        db.Remove(model);
        await db.SaveChangesAsync(ct);
    }
}
