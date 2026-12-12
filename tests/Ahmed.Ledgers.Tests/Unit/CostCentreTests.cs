using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class CostCentreTests
{
    private static async Task<CostCentre> CostCentreAsync(Harness h, string code, long? parentId = null, bool active = true, string name = "")
    {
        var costCentre = new CostCentre
        {
            Code = code,
            Name = name,
            IsActive = active,
            ParentCostCentreId = parentId,
            EntityId = h.Entity.Id,
        };
        h.Db.CostCentres.Add(costCentre);
        await h.Db.SaveChangesAsync();
        return costCentre;
    }

    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Fact]
    public async Task CreatesACostCentreInTheEntity()
    {
        await using var h = await Harness.CreateAsync();

        var costCentre = await CostCentreAsync(h, "CC1", name: "Head office");

        var stored = await h.Db.CostCentres.AsNoTracking().SingleAsync(c => c.Id == costCentre.Id);
        Assert.Equal("CC1", stored.Code);
        Assert.Equal("Head office", stored.Name);
        Assert.True(stored.IsActive);
        Assert.Equal(h.Entity.Id, stored.EntityId);
        Assert.Null(stored.ParentCostCentreId);
    }

    [Fact]
    public async Task CodesAreUniqueWithinAnEntityIgnoringCase()
    {
        await using var h = await Harness.CreateAsync();
        await CostCentreAsync(h, "Ops");

        var error = await Assert.ThrowsAsync<DuplicateCostCentreCode>(() => CostCentreAsync(h, "OPS"));
        Assert.Equal("A Cost Centre with the code OPS already exists", error.Message);
    }

    [Fact]
    public async Task CodesOfDeletedCostCentresAreFreed()
    {
        await using var h = await Harness.CreateAsync();
        var first = await CostCentreAsync(h, "Ops");
        h.Db.CostCentres.Remove(first);
        await h.Db.SaveChangesAsync();

        var second = await CostCentreAsync(h, "ops");

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task ParentCanBeGivenThroughTheNavigationInTheSameSave()
    {
        await using var h = await Harness.CreateAsync();
        var parent = new CostCentre { Code = "NP", EntityId = h.Entity.Id };
        var child = new CostCentre { Code = "NC", EntityId = h.Entity.Id, ParentCostCentre = parent };
        h.Db.CostCentres.Add(child);
        await h.Db.SaveChangesAsync();

        Assert.NotEqual(0, parent.Id);
        Assert.Equal(parent.Id, child.ParentCostCentreId);
    }

    [Fact]
    public async Task SelfParentIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var costCentre = await CostCentreAsync(h, "Self");
        costCentre.ParentCostCentreId = costCentre.Id;

        var error = await Assert.ThrowsAsync<InvalidParentCostCentre>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Parent Cost Centre cannot be the Cost Centre itself", error.Message);
    }

    [Fact]
    public async Task CycleInTheTreeIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var first = await CostCentreAsync(h, "A");
        var second = await CostCentreAsync(h, "B", parentId: first.Id);

        first.ParentCostCentreId = second.Id;

        await Assert.ThrowsAsync<CostCentreCycle>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task ParentFromAnotherEntityIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);
        await using var anonymous = h.AnonymousDb();
        var foreign = new CostCentre { Code = "FOREIGN", EntityId = other.Id };
        anonymous.CostCentres.Add(foreign);
        await anonymous.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<InvalidParentCostCentre>(() => CostCentreAsync(h, "CHILD", parentId: foreign.Id));
        Assert.Equal("Parent Cost Centre must belong to the same Entity", error.Message);
    }

    [Fact]
    public async Task CostCentreRequiredOnAConfiguredLineAccountIsRefused()
    {
        await using var h = await Harness.CreateAsync(o => o.CostCentreRequiredFor = [AccountType.OperatingRevenue]);
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.AddLine(Harness.Line(revenue, 200));

        var error = await Assert.ThrowsAsync<CostCentreRequired>(() => h.Db.PostAsync(sale));
        Assert.Equal("A Cost Centre is required for " + Labels.Account(h.Options, revenue, true), error.Message);
    }

    [Fact]
    public async Task CostCentreRequiredOnAConfiguredMainAccountIsRefused()
    {
        await using var h = await Harness.CreateAsync(o => o.CostCentreRequiredFor = [AccountType.Bank]);
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.AddLine(Harness.Line(revenue, 200));

        var error = await Assert.ThrowsAsync<CostCentreRequired>(() => h.Db.PostAsync(sale));
        Assert.Equal("A Cost Centre is required for " + Labels.Account(h.Options, bank, true), error.Message);
    }

    [Fact]
    public async Task InactiveCostCentreIsRefusedOnAnEntry()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var costCentre = await CostCentreAsync(h, "OLD", active: false, name: "Retired");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.CostCentreId = costCentre.Id;
        sale.AddLine(Harness.Line(revenue, 200));

        var error = await Assert.ThrowsAsync<InvalidCostCentre>(() => h.Db.PostAsync(sale));
        Assert.Equal("Cost Centre " + Labels.CostCentre(costCentre) + " is inactive", error.Message);
    }

    [Fact]
    public async Task InactiveCostCentreIsRefusedOnALine()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var costCentre = await CostCentreAsync(h, "OLD", active: false);

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        var line = Harness.Line(revenue, 200);
        line.CostCentreId = costCentre.Id;
        sale.AddLine(line);

        await Assert.ThrowsAsync<InvalidCostCentre>(() => h.Db.PostAsync(sale));
    }

    [Fact]
    public async Task CostCentreOfAnotherEntityIsRefusedOnAnEntry()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var other = await OtherEntityAsync(h);
        await using var anonymous = h.AnonymousDb();
        var foreign = new CostCentre { Code = "FOREIGN", EntityId = other.Id };
        anonymous.CostCentres.Add(foreign);
        await anonymous.SaveChangesAsync();

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.CostCentreId = foreign.Id;
        sale.AddLine(Harness.Line(revenue, 200));

        var error = await Assert.ThrowsAsync<InvalidCostCentre>(() => h.Db.PostAsync(sale));
        Assert.Equal("Cost Centre " + Labels.CostCentre(foreign) + " must belong to the same Entity", error.Message);
    }

    [Fact]
    public async Task DeletedCostCentreIsRefusedOnALine()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var costCentre = await CostCentreAsync(h, "GONE");
        h.Db.CostCentres.Remove(costCentre);
        await h.Db.SaveChangesAsync();

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        var line = Harness.Line(revenue, 200);
        line.CostCentreId = costCentre.Id;
        sale.AddLine(line);

        var error = await Assert.ThrowsAsync<InvalidCostCentre>(() => h.Db.PostAsync(sale));
        Assert.Equal("Cost Centre " + Labels.CostCentre(costCentre) + " is deleted", error.Message);
    }

    [Fact]
    public async Task CostCentreOnTheLineIsStoredOnItsPostingRows()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var entryCentre = await CostCentreAsync(h, "HEAD");
        var lineCentre = await CostCentreAsync(h, "SHOP");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.CostCentreId = entryCentre.Id;
        var line = Harness.Line(revenue, 200);
        line.CostCentreId = lineCentre.Id;
        sale.AddLine(line);
        await h.Db.PostAsync(sale);

        var rows = await h.Db.Postings.AsNoTracking().Where(p => p.EntryId == sale.Id).ToListAsync();
        Assert.Equal(entryCentre.Id, rows.Single(p => p.PostAccountId == bank.Id).CostCentreId);
        Assert.Equal(lineCentre.Id, rows.Single(p => p.PostAccountId == revenue.Id).CostCentreId);
        Assert.True(await h.Db.HasIntegrityAsync(sale.Id));
    }

    [Fact]
    public async Task PostedRowWithChangedCostCentreFailsVerification()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var first = await CostCentreAsync(h, "FIRST");
        var second = await CostCentreAsync(h, "SECOND");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.CostCentreId = first.Id;
        sale.AddLine(Harness.Line(revenue, 200));
        await h.Db.PostAsync(sale);
        Assert.True(await h.Db.HasIntegrityAsync(sale.Id));

        await h.Db.Postings.IgnoreQueryFilters()
            .Where(p => p.EntryId == sale.Id && p.PostAccountId == bank.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CostCentreId, second.Id));

        Assert.False(await h.Db.HasIntegrityAsync(sale.Id));
    }

    [Fact]
    public async Task CostCentreRollsChildrenUpIntoTheParent()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expense = await h.AccountAsync(AccountType.OperatingExpense, "Supplies");
        var parent = await CostCentreAsync(h, "REGION");
        var shop = await CostCentreAsync(h, "SHOP", parentId: parent.Id);
        var depot = await CostCentreAsync(h, "DEPOT", parentId: parent.Id);

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        var income = Harness.Line(revenue, 100);
        income.CostCentreId = shop.Id;
        sale.AddLine(income);
        await h.Db.PostAsync(sale);

        var purchase = Harness.NewEntry(EntryKind.CashPurchase);
        purchase.AccountId = bank.Id;
        purchase.EntryDate = DateTime.Now;
        purchase.Narration = "Supplies";
        var cost = Harness.Line(expense, 30);
        cost.CostCentreId = depot.Id;
        purchase.AddLine(cost);
        await h.Db.PostAsync(purchase);

        var results = await CostCentreReport.ResultAsync(h.Db, h.Entity, DateTime.Today.AddDays(-1), DateTime.Today, default);
        var byCode = results.ToDictionary(r => r.CostCentre.Code);

        Assert.Equal(new[] { "REGION", "DEPOT", "SHOP" }, results.Select(r => r.CostCentre.Code).ToArray());
        Assert.Equal(0, byCode["REGION"].Depth);
        Assert.Equal(1, byCode["SHOP"].Depth);
        Assert.Equal(100m, byCode["REGION"].Revenue);
        Assert.Equal(30m, byCode["REGION"].Expense);
        Assert.Equal(70m, byCode["REGION"].Result);
        Assert.Equal(100m, byCode["SHOP"].Result);
        Assert.Equal(-30m, byCode["DEPOT"].Result);
    }

    [Fact]
    public async Task UsedCostCentreCannotBeSoftDeleted()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var costCentre = await CostCentreAsync(h, "USED");

        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = DateTime.Now;
        sale.Narration = "Sale";
        sale.CostCentreId = costCentre.Id;
        sale.AddLine(Harness.Line(revenue, 200));
        await h.Db.PostAsync(sale);

        h.Db.CostCentres.Remove(costCentre);
        var error = await Assert.ThrowsAsync<CostCentreInUse>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Cost Centre " + Labels.CostCentre(costCentre) + " cannot be deleted because postings use it", error.Message);
    }

    [Fact]
    public async Task UnusedCostCentreCanBeSoftDeleted()
    {
        await using var h = await Harness.CreateAsync();
        var costCentre = await CostCentreAsync(h, "SPARE");

        h.Db.CostCentres.Remove(costCentre);
        await h.Db.SaveChangesAsync();

        var stored = await h.Db.CostCentres.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == costCentre.Id);
        Assert.NotNull(stored.DeletedAt);
    }

    [Fact]
    public async Task CostCentreWithChildrenCannotBeSoftDeleted()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await CostCentreAsync(h, "PARENT");
        await CostCentreAsync(h, "CHILD", parentId: parent.Id);

        h.Db.CostCentres.Remove(parent);
        await Assert.ThrowsAsync<HangingChildCostCentres>(() => h.Db.SaveChangesAsync());
    }
}
