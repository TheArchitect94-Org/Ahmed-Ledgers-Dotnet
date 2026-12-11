using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Tests.Unit;

public class TombstoneTests
{
    [Fact]
    public async Task TombstoneRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);

        db.Remove(currency);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(currency.Id, recycled.SubjectId);
        Assert.Equal(typeof(Currency).FullName, recycled.SubjectType);
        Assert.Equal("test-user", recycled.UserId);

        // The recyclable is soft deleted, so only a query that ignores the soft delete filter finds it
        var recyclable = await db.Currencies.IgnoreQueryFilters().SingleAsync(c => c.Id == recycled.SubjectId);
        Assert.Equal(currency.Id, recyclable.Id);
    }

    [Fact]
    public async Task TombstoneEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = new Entity { Name = "Other entity" };

        await using (var anonymous = h.AnonymousDb())
        {
            anonymous.Entities.Add(other);
            await anonymous.SaveChangesAsync();

            for (var i = 1; i <= 3; i++)
            {
                anonymous.Tombstones.Add(new Tombstone
                {
                    EntityId = other.Id,
                    SubjectId = i,
                    SubjectType = typeof(Account).FullName ?? "",
                });
            }

            await anonymous.SaveChangesAsync();
        }

        Assert.Equal(0, await h.Db.Tombstones.CountAsync());

        await using var otherDb = h.ContextFor(other.Id);
        Assert.Equal(3, await otherDb.Tombstones.CountAsync());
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

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(account.Id, recycled.SubjectId);
        Assert.Equal(typeof(Account).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(account.DeletedAt);

        // Force delete: the record is destroyed, and is not recycled
        await db.ForceDeleteAsync(account);

        Assert.Equal(0, await db.Accounts.CountAsync());
        Assert.Equal(1, await db.Accounts.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
        Assert.Empty(await db.Tombstones.ToListAsync());

        // A destroyed record cannot be restored
        Assert.False(await db.RestoreAsync(account));
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
    }
}
