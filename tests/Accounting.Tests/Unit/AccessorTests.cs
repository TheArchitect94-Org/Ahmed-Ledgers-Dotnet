using Accounting.Models;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>The accessors that upstream's Balance and Entity models expose: is_credited, cleared_type and daughters.</summary>
public class AccessorTests
{
    [Fact]
    public void BalanceIsCreditedFollowsItsBalanceType()
    {
        Assert.True(new Balance { BalanceType = EntryType.Credit }.IsCredited);
        Assert.False(new Balance { BalanceType = EntryType.Debit }.IsCredited);
    }

    [Fact]
    public void BalanceClearedTypeIsTheBalanceRecordType()
    {
        Assert.Equal(ClearableType.Balance, new Balance().ClearedType);
    }

    [Fact]
    public async Task EntityDaughtersAreTheChildEntities()
    {
        await using var h = await Harness.CreateAsync();
        var daughter = new Entity { Name = "Daughter entity", CurrencyId = h.Currency.Id, ParentId = h.Entity.Id };
        h.Db.Entities.Add(daughter);
        await h.Db.SaveChangesAsync();

        var parent = await h.Db.Entities.Include(e => e.Daughters).SingleAsync(e => e.Id == h.Entity.Id);
        Assert.Equal(["Daughter entity"], parent.Daughters.Select(e => e.Name));
    }
}
