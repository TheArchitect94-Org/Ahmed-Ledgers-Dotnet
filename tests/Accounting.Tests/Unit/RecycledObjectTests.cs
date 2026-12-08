using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/RecycledObjectTest.php. The recycled user is the harness user's id, and the upstream
/// relationship assertions are checked through the ids and types the recycled object holds.
/// </summary>
public class RecycledObjectTests
{
    [Fact]
    public async Task RecycledObjectRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);

        db.Remove(currency);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(currency.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Currency).FullName, recycled.RecyclableType);
        Assert.Equal("test-user", recycled.UserId);

        // The recyclable is soft deleted, so only a query that ignores the soft delete filter finds it
        var recyclable = await db.Currencies.IgnoreQueryFilters().SingleAsync(c => c.Id == recycled.RecyclableId);
        Assert.Equal(currency.Id, recyclable.Id);
    }

    [Fact]
    public async Task RecycledObjectEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = new Entity { Name = "Other entity" };

        await using (var anonymous = h.AnonymousDb())
        {
            anonymous.Entities.Add(other);
            await anonymous.SaveChangesAsync();

            for (var i = 1; i <= 3; i++)
            {
                anonymous.RecycledObjects.Add(new RecycledObject
                {
                    EntityId = other.Id,
                    RecyclableId = i,
                    RecyclableType = typeof(Account).FullName ?? "",
                });
            }

            await anonymous.SaveChangesAsync();
        }

        Assert.Equal(0, await h.Db.RecycledObjects.CountAsync());

        await using var otherDb = h.ContextFor(other.Id);
        Assert.Equal(3, await otherDb.RecycledObjects.CountAsync());
    }

    [Fact]
    public async Task ObjectRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        // Soft delete
        db.Remove(account);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(account.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Account).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(account.DeletedAt);

        // Force delete: the record is destroyed, and is not recycled
        await db.ForceDeleteAsync(account);

        Assert.Equal(0, await db.Accounts.CountAsync());
        Assert.Equal(1, await db.Accounts.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
        Assert.Empty(await db.RecycledObjects.ToListAsync());

        // A destroyed record cannot be restored
        Assert.False(await db.RestoreAsync(account));
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
    }
}
