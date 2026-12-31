using Ahmed.Ledgers.Models;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class AccessorTests
{
    [Fact]
    public void BalanceIsCreditedFollowsItsBalanceType()
    {
        Assert.True(new Balance { BalanceType = Side.Credit }.IsCredited);
        Assert.False(new Balance { BalanceType = Side.Debit }.IsCredited);
    }

    [Fact]
    public void BalanceTargetTypeIsTheBalanceRecordType()
    {
        Assert.Equal(SettlementTarget.Balance, new Balance().TargetType);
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
