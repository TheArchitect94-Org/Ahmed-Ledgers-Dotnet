using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class TaxDetailTests
{
    private static readonly int Year = DateTime.Now.Year;

    private sealed record Ledger(Entry SaleTwenty, Entry SaleFive, Entry PurchaseTwenty, Tax Twenty, Tax Five);

    private static Entry Document(EntryKind kind, Account account, Account lineAccount, decimal amount, Tax tax, DateTime date)
    {
        var entry = Harness.NewEntry(kind);
        entry.AccountId = account.Id;
        entry.EntryDate = date;
        entry.Narration = kind.ToString();
        var line = Harness.Line(lineAccount, amount);
        line.AddTax(tax);
        entry.AddLine(line);
        return entry;
    }

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var creditors = await h.AccountAsync(AccountType.Payable, "Creditors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expenses = await h.AccountAsync(AccountType.OperatingExpense, "Expenses");
        var twenty = await h.TaxAsync(20m, await h.AccountAsync(AccountType.Control, "VAT 20"));
        var five = await h.TaxAsync(5m, await h.AccountAsync(AccountType.Control, "VAT 5"));

        var saleTwenty = Document(EntryKind.Invoice, debtors, sales, 1000m, twenty, new DateTime(Year, 1, 10));
        var saleFive = Document(EntryKind.Invoice, debtors, sales, 400m, five, new DateTime(Year, 1, 11));
        var purchaseTwenty = Document(EntryKind.Bill, creditors, expenses, 500m, twenty, new DateTime(Year, 1, 15));
        await h.Db.PostAsync(saleTwenty);
        await h.Db.PostAsync(saleFive);
        await h.Db.PostAsync(purchaseTwenty);

        return new Ledger(saleTwenty, saleFive, purchaseTwenty, twenty, five);
    }

    [Fact]
    public async Task EachTaxedLineHasARowWithItsTaxAndDirection()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var result = await TaxDetail.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal(3, result.Rows.Count);
        var sale = result.Rows[0];
        Assert.Equal((new DateTime(Year, 1, 10), l.SaleTwenty.Number, "V20", "Tax 20", 20m, "Sales", 1000m, 200m, "Output"),
            (sale.EntryDate, sale.EntryNumber, sale.TaxCode, sale.TaxName, sale.Rate, sale.LineAccountName, sale.LineNetAmount, sale.TaxAmount,
                sale.Direction));
        var saleFive = result.Rows[1];
        Assert.Equal((l.SaleFive.Number, "V5", 5m, 400m, 20m, "Output"),
            (saleFive.EntryNumber, saleFive.TaxCode, saleFive.Rate, saleFive.LineNetAmount, saleFive.TaxAmount, saleFive.Direction));
        var purchase = result.Rows[2];
        Assert.Equal((new DateTime(Year, 1, 15), l.PurchaseTwenty.Number, "V20", "Expenses", 500m, 100m, "Input"),
            (purchase.EntryDate, purchase.EntryNumber, purchase.TaxCode, purchase.LineAccountName, purchase.LineNetAmount, purchase.TaxAmount,
                purchase.Direction));
    }

    [Fact]
    public async Task LineNetAmountsAddUpToTheTaxableBaseOfTheSummary()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);
        var start = new DateTime(Year, 1, 1);
        var end = new DateTime(Year, 1, 31);

        var result = await TaxDetail.GetAsync(h.Db, h.Entity, start, end);
        var summary = await TaxSummary.GetAsync(h.Db, h.Entity, start, end);

        var twenty = result.Totals.Single(t => t.Tax.Id == l.Twenty.Id);
        Assert.Equal((1500m, 200m, 100m), (twenty.Base, twenty.OutputTax, twenty.InputTax));
        Assert.Equal(1500m, result.Rows.Where(r => r.TaxCode == "V20").Sum(r => r.LineNetAmount));
        var summaryTwenty = summary.Single(s => s.TaxId == l.Twenty.Id);
        Assert.Equal((summaryTwenty.TaxableBase, summaryTwenty.OutputTax, summaryTwenty.InputTax), (twenty.Base, twenty.OutputTax, twenty.InputTax));

        var five = result.Totals.Single(t => t.Tax.Id == l.Five.Id);
        Assert.Equal((400m, 20m, 0m), (five.Base, five.OutputTax, five.InputTax));
        Assert.Equal(400m, result.Rows.Where(r => r.TaxCode == "V5").Sum(r => r.LineNetAmount));
    }

    [Fact]
    public async Task ATaxIdLimitsTheRowsAndTotalsToThatTax()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var result = await TaxDetail.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31), l.Five.Id);

        var row = Assert.Single(result.Rows);
        Assert.Equal(("V5", 400m, 20m, "Output"), (row.TaxCode, row.LineNetAmount, row.TaxAmount, row.Direction));
        var total = Assert.Single(result.Totals);
        Assert.Equal((l.Five.Id, 400m, 20m, 0m), (total.Tax.Id, total.Base, total.OutputTax, total.InputTax));
    }
}
