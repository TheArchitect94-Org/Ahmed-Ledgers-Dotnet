using Ahmed.Ledgers;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class ChartOfAccountsTests
{
    [Fact]
    public async Task AccountsAreListedInTreeOrderWithTheirDepth()
    {
        await using var h = await Harness.CreateAsync();
        var category = new Category { Name = "Fixed", CategoryType = AccountType.NonCurrentAsset, EntityId = h.Entity.Id };
        h.Db.Categories.Add(category);
        await h.Db.SaveChangesAsync();

        var bank = new Account { Name = "Bank", Code = 50, AccountType = AccountType.Bank, CurrencyId = h.Currency.Id, EntityId = h.Entity.Id };
        var fixedAssets = new Account
        {
            Name = "Fixed assets", Code = 300, AccountType = AccountType.NonCurrentAsset, CurrencyId = h.Currency.Id, EntityId = h.Entity.Id,
        };
        h.Db.Accounts.AddRange(bank, fixedAssets);
        await h.Db.SaveChangesAsync();
        var vehicles = new Account
        {
            Name = "Vehicles", Code = 110, AccountType = AccountType.NonCurrentAsset, CurrencyId = h.Currency.Id, EntityId = h.Entity.Id,
            ParentAccountId = fixedAssets.Id, CategoryId = category.Id,
        };
        var closed = new Account
        {
            Name = "Old", Code = 60, AccountType = AccountType.Bank, CurrencyId = h.Currency.Id, EntityId = h.Entity.Id,
            DeletedAt = DateTime.UtcNow,
        };
        h.Db.Accounts.AddRange(vehicles, closed);
        await h.Db.SaveChangesAsync();

        var rows = await ChartOfAccounts.GetAsync(h.Db, h.Entity);

        Assert.Equal(3, rows.Count);
        Assert.Equal(new ChartOfAccountsRow("50", "Bank", AccountType.Bank, null, 0, false, "GBP"), rows[0]);
        Assert.Equal(new ChartOfAccountsRow("300", "Fixed assets", AccountType.NonCurrentAsset, null, 0, true, "GBP"), rows[1]);
        Assert.Equal(new ChartOfAccountsRow("110", "Vehicles", AccountType.NonCurrentAsset, "Fixed", 1, false, "GBP"), rows[2]);
    }
}
