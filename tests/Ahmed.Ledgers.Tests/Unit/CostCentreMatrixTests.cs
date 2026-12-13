using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class CostCentreMatrixTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<CostCentre> CostCentreAsync(Harness h, string code, long? parentId = null)
    {
        var costCentre = new CostCentre { Code = code, Name = "Centre " + code, ParentCostCentreId = parentId, EntityId = h.Entity.Id };
        h.Db.CostCentres.Add(costCentre);
        await h.Db.SaveChangesAsync();
        return costCentre;
    }

    private static Entry Sale(Account bank, Account revenue, decimal amount, CostCentre? costCentre, DateTime date)
    {
        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = date;
        sale.Narration = "Sale";
        var line = Harness.Line(revenue, amount);
        line.CostCentreId = costCentre?.Id;
        sale.AddLine(line);
        return sale;
    }

    private static Entry Purchase(Account bank, Account expense, decimal amount, CostCentre? costCentre, DateTime date)
    {
        var purchase = Harness.NewEntry(EntryKind.CashPurchase);
        purchase.AccountId = bank.Id;
        purchase.EntryDate = date;
        purchase.Narration = "Purchase";
        var line = Harness.Line(expense, amount);
        line.CostCentreId = costCentre?.Id;
        purchase.AddLine(line);
        return purchase;
    }

    [Fact]
    public async Task ParentColumnIncludesChildrenAndGrandTotalCountsEachPostingOnce()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var rent = await h.AccountAsync(AccountType.OperatingExpense, "Rent");
        var region = await CostCentreAsync(h, "REGION");
        var shop = await CostCentreAsync(h, "SHOP", region.Id);
        var depot = await CostCentreAsync(h, "DEPOT", region.Id);
        var day = new DateTime(Year, 3, 10);

        await h.Db.PostAsync(Sale(bank, sales, 100m, shop, day));
        await h.Db.PostAsync(Sale(bank, sales, 20m, region, day));
        await h.Db.PostAsync(Sale(bank, sales, 50m, null, day));
        await h.Db.PostAsync(Purchase(bank, rent, 30m, depot, day));

        var matrix = await CostCentreMatrix.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31), default);

        Assert.Equal(new[] { "DEPOT", "REGION", "SHOP", "" }, matrix.Columns.Select(c => c.Code).ToArray());
        Assert.Equal("No cost centre", matrix.Columns[3].Name);
        Assert.Null(matrix.Columns[3].CostCentre);

        var salesRow = matrix.Rows.Single(r => r.Account.Id == sales.Id);
        Assert.Equal(0m, salesRow.Cells["DEPOT"]);
        Assert.Equal(120m, salesRow.Cells["REGION"]);
        Assert.Equal(100m, salesRow.Cells["SHOP"]);
        Assert.Equal(50m, salesRow.Cells[""]);
        Assert.Equal(170m, salesRow.Total);

        var rentRow = matrix.Rows.Single(r => r.Account.Id == rent.Id);
        Assert.Equal(30m, rentRow.Cells["DEPOT"]);
        Assert.Equal(30m, rentRow.Cells["REGION"]);
        Assert.Equal(0m, rentRow.Cells["SHOP"]);
        Assert.Equal(30m, rentRow.Total);

        Assert.Equal(-30m, matrix.ColumnTotals["DEPOT"]);
        Assert.Equal(90m, matrix.ColumnTotals["REGION"]);
        Assert.Equal(100m, matrix.ColumnTotals["SHOP"]);
        Assert.Equal(50m, matrix.ColumnTotals[""]);
        Assert.Equal(140m, matrix.GrandTotal);

        var report = await CostCentreReport.ResultAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31), default);
        var roots = report.Where(r => r.Depth == 0).ToList();
        Assert.Equal(90m, roots.Single().Result);
        Assert.Equal(roots.Sum(r => r.Result), matrix.GrandTotal - matrix.ColumnTotals[""]);
    }

    [Fact]
    public async Task ColumnsOnlyCoverCostCentresWithPostingsInThePeriod()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var region = await CostCentreAsync(h, "REGION");
        var shop = await CostCentreAsync(h, "SHOP", region.Id);
        await CostCentreAsync(h, "IDLE");

        await h.Db.PostAsync(Sale(bank, sales, 999m, shop, new DateTime(Year, 5, 1)));
        await h.Db.PostAsync(Sale(bank, sales, 80m, shop, new DateTime(Year, 7, 1)));

        var matrix = await CostCentreMatrix.GetAsync(h.Db, h.Entity, new DateTime(Year, 6, 1), new DateTime(Year, 12, 31), default);

        Assert.Equal(new[] { "REGION", "SHOP" }, matrix.Columns.Select(c => c.Code).ToArray());
        Assert.Equal(80m, matrix.Rows.Single().Cells["REGION"]);
        Assert.Equal(80m, matrix.GrandTotal);
    }
}
