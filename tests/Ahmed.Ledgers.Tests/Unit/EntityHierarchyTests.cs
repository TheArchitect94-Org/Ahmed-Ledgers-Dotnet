using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntityHierarchyTests
{
    private static async Task<Entity> EntityAsync(LedgerDbContext db, string name, string? currencyCode = null, Entity? parent = null,
        int yearStart = 1, bool deleted = false)
    {
        var entity = new Entity { Name = name, ParentId = parent?.Id, YearStart = yearStart, DeletedAt = deleted ? DateTime.UtcNow : null };
        db.Entities.Add(entity);
        await db.SaveChangesAsync();

        if (currencyCode is not null)
        {
            var currency = new Currency { Name = name + " currency", CurrencyCode = currencyCode, EntityId = entity.Id };
            db.Currencies.Add(currency);
            await db.SaveChangesAsync();
            entity.CurrencyId = currency.Id;
            await db.SaveChangesAsync();
        }

        return entity;
    }

    [Fact]
    public async Task ListsTheRootAndItsNonDeletedDescendantsDepthFirst()
    {
        await using var h = await Harness.CreateAsync();
        await using var db = h.AnonymousDb();

        var root = await EntityAsync(db, "Root", "GBP");
        var north = await EntityAsync(db, "North", "USD", root, yearStart: 4);
        await EntityAsync(db, "North Shop", null, north);
        var south = await EntityAsync(db, "South", "EUR", root);
        var closed = await EntityAsync(db, "Closed", "JPY", root, deleted: true);
        await EntityAsync(db, "Closed Shop", "JPY", closed);

        var rows = await EntityHierarchy.GetAsync(db, root);

        Assert.Equal(
            new (string Name, int Depth, string? CurrencyCode, int YearStart)[]
            {
                ("Root", 0, "GBP", 1),
                ("North", 1, "USD", 4),
                ("North Shop", 2, null, 1),
                ("South", 1, "EUR", 1),
            },
            rows.Select(r => (r.Entity.Name, r.Depth, r.CurrencyCode, r.YearStart)).ToArray());
        Assert.Same(root, rows[0].Entity);
        Assert.Equal(south.Id, rows[3].Entity.Id);
    }

    [Fact]
    public async Task ReturnsOnlyTheRootWhenItHasNoDaughters()
    {
        await using var h = await Harness.CreateAsync();
        await using var db = h.AnonymousDb();

        var alone = await EntityAsync(db, "Alone", "CHF");

        var rows = await EntityHierarchy.GetAsync(db, alone);

        Assert.Equal(
            new (string Name, int Depth, string? CurrencyCode)[] { ("Alone", 0, "CHF") },
            rows.Select(r => (r.Entity.Name, r.Depth, r.CurrencyCode)).ToArray());
    }

    [Fact]
    public async Task RefusesACycleInTheParentChain()
    {
        await using var h = await Harness.CreateAsync();
        await using var db = h.AnonymousDb();

        var first = await EntityAsync(db, "Loop A");
        var second = await EntityAsync(db, "Loop B", parent: first);
        first.ParentId = second.Id;
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<EntityCycle>(() => EntityHierarchy.GetAsync(db, first));
    }

    [Fact]
    public async Task RequiresTheSignedInEntityToBeTheRoot()
    {
        await using var h = await Harness.CreateAsync();
        Entity other;
        await using (var anonymous = h.AnonymousDb())
        {
            other = await EntityAsync(anonymous, "Other entity", "CAD");
        }

        await Assert.ThrowsAsync<EntityMismatch>(() => EntityHierarchy.GetAsync(h.Db, other));
    }
}
