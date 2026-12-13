using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>An entity of a hierarchy, with its depth below the root and the code of its own currency, if it has one.</summary>
public sealed record EntityHierarchyRow(Entity Entity, int Depth, string? CurrencyCode, int YearStart);

/// <summary>Lists an entity and all of its descendants.</summary>
public static class EntityHierarchy
{
    /// <summary>The root entity and its non-deleted descendants, depth first, with the daughters of each entity in id order.</summary>
    public static async Task<IReadOnlyList<EntityHierarchyRow>> GetAsync(LedgerDbContext db, Entity root, CancellationToken ct = default)
    {
        db.RequireUserEntity(root);
        var rows = new List<EntityHierarchyRow>();
        await VisitAsync(db, root, 0, new HashSet<long>(), rows, ct);
        return rows;
    }

    private static async Task VisitAsync(LedgerDbContext db, Entity entity, int depth, HashSet<long> visited,
        List<EntityHierarchyRow> rows, CancellationToken ct)
    {
        if (!visited.Add(entity.Id))
        {
            throw new EntityCycle(entity.Name);
        }

        var currencyCode = entity.CurrencyId is { } currencyId
            ? await db.Unscoped<Currency>().Where(c => c.Id == currencyId).Select(c => c.CurrencyCode).SingleOrDefaultAsync(ct)
            : null;
        rows.Add(new EntityHierarchyRow(entity, depth, currencyCode, entity.YearStart));

        var daughters = await db.Entities
            .Where(e => e.ParentId == entity.Id && e.DeletedAt == null)
            .OrderBy(e => e.Id)
            .ToListAsync(ct);
        foreach (var daughter in daughters)
        {
            await VisitAsync(db, daughter, depth + 1, visited, rows, ct);
        }
    }
}
