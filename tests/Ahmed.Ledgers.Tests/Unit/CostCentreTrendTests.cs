using Ahmed.Ledgers;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class CostCentreTrendTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<CostCentre> CostCentreAsync(Harness h, string code, long? parentId = null)
    {
        var costCentre = new CostCentre { Code = code, Name = "Centre " + code, ParentCostCentreId = parentId, EntityId = h.Entity.Id };
        h.Db.CostCentres.Add(costCentre);
        await h.Db.SaveChangesAsync();
        return costCentre;
    }

    private static Entry Sale(Account bank, Account revenue, decimal amount, CostCentre costCentre, DateTime date)
    {
        var sale = Harness.NewEntry(EntryKind.CashSale);
        sale.AccountId = bank.Id;
        sale.EntryDate = date;
        sale.Narration = "Sale";
        var line = Harness.Line(revenue, amount);
        line.CostCentreId = costCentre.Id;
        sale.AddLine(line);
        return sale;
    }

    private static Entry Purchase(Account bank, Account expense, decimal amount, CostCentre costCentre, DateTime date)
    {
        var purchase = Harness.NewEntry(EntryKind.CashPurchase);
        purchase.AccountId = bank.Id;
        purchase.EntryDate = date;
        purchase.Narration = "Purchase";
        var line = Harness.Line(expense, amount);
        line.CostCentreId = costCentre.Id;
        purchase.AddLine(line);
        return purchase;
    }

    [Fact]
    public async Task EachCostCentreHasItsResultInEachPeriodInOrder()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Cash");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var rent = await h.AccountAsync(AccountType.OperatingExpense, "Rent");
        var region = await CostCentreAsync(h, "REGION");
        var shop = await CostCentreAsync(h, "SHOP", region.Id);

        await h.Db.PostAsync(Sale(bank, sales, 100m, shop, new DateTime(Year, 1, 15)));
        await h.Db.PostAsync(Sale(bank, sales, 60m, shop, new DateTime(Year, 2, 15)));
        await h.Db.PostAsync(Purchase(bank, rent, 40m, region, new DateTime(Year, 2, 20)));

        var periods = new (DateTime Start, DateTime End)[]
        {
            (new DateTime(Year, 1, 1), new DateTime(Year, 1, 31)),
            (new DateTime(Year, 2, 1), new DateTime(Year, 2, 28)),
        };
        var trend = await CostCentreTrend.GetAsync(h.Db, h.Entity, periods, default);

        Assert.Equal(new[] { Year + "-01", Year + "-02" }, trend.PeriodLabels);
        Assert.Equal(new[] { "REGION", "SHOP" }, trend.Rows.Select(r => r.CostCentre.Code).ToArray());

        var regionRow = trend.Rows[0];
        Assert.Equal(2, regionRow.Periods.Count);
        Assert.Equal((100m, 0m, 100m), (regionRow.Periods[0].Revenue, regionRow.Periods[0].Expense, regionRow.Periods[0].Result));
        Assert.Equal((60m, 40m, 20m), (regionRow.Periods[1].Revenue, regionRow.Periods[1].Expense, regionRow.Periods[1].Result));

        var shopRow = trend.Rows[1];
        Assert.Equal((100m, 0m, 100m), (shopRow.Periods[0].Revenue, shopRow.Periods[0].Expense, shopRow.Periods[0].Result));
        Assert.Equal((60m, 0m, 60m), (shopRow.Periods[1].Revenue, shopRow.Periods[1].Expense, shopRow.Periods[1].Result));
    }

    [Fact]
    public async Task NoPeriodsGivesNoRows()
    {
        await using var h = await Harness.CreateAsync();
        await CostCentreAsync(h, "REGION");

        var trend = await CostCentreTrend.GetAsync(h.Db, h.Entity, [], default);

        Assert.Empty(trend.PeriodLabels);
        Assert.Empty(trend.Rows);
    }
}
