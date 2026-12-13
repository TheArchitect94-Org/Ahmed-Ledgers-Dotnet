using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class TaxSummaryTests
{
    private static readonly int Year = DateTime.Now.Year;

    private sealed record Ledger(Account Bank, Account Debtors, Account Creditors, Account Sales, Account Expenses, Tax Twenty, Tax Five,
        Account TwentyAccount, Account FiveAccount);

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var creditors = await h.AccountAsync(AccountType.Payable, "Creditors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expenses = await h.AccountAsync(AccountType.OperatingExpense, "Expenses");
        var twentyAccount = await h.AccountAsync(AccountType.Control, "VAT 20");
        var fiveAccount = await h.AccountAsync(AccountType.Control, "VAT 5");
        var twenty = await h.TaxAsync(20m, twentyAccount);
        var five = await h.TaxAsync(5m, fiveAccount);

        await h.Db.PostAsync(Sale(debtors, sales, 1000m, twenty, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(Sale(debtors, sales, 400m, five, new DateTime(Year, 1, 11)));

        await h.Db.PostAsync(Sale(debtors, sales, 120m, twenty, new DateTime(Year, 1, 12), inclusive: true));

        await h.Db.PostAsync(Purchase(creditors, expenses, 500m, twenty, new DateTime(Year, 1, 15)));
        await h.Db.PostAsync(CashPurchase(bank, expenses, 300m, five, new DateTime(Year, 2, 3)));

        return new Ledger(bank, debtors, creditors, sales, expenses, twenty, five, twentyAccount, fiveAccount);
    }

    private static Entry Sale(Account debtors, Account sales, decimal amount, Tax tax, DateTime date, bool inclusive = false)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = debtors.Id;
            e.EntryDate = date;
            e.Narration = "Sale";
        });
        var line = Harness.Line(sales, amount);
        line.TaxInclusive = inclusive;
        line.AddTax(tax);
        invoice.AddLine(line);
        return invoice;
    }

    private static Entry Purchase(Account creditors, Account expenses, decimal amount, Tax tax, DateTime date)
    {
        var bill = Harness.NewEntry(EntryKind.Bill, e =>
        {
            e.AccountId = creditors.Id;
            e.EntryDate = date;
            e.Narration = "Purchase";
        });
        var line = Harness.Line(expenses, amount);
        line.AddTax(tax);
        bill.AddLine(line);
        return bill;
    }

    private static Entry CashPurchase(Account bank, Account expenses, decimal amount, Tax tax, DateTime date)
    {
        var purchase = Harness.NewEntry(EntryKind.CashPurchase, e =>
        {
            e.AccountId = bank.Id;
            e.EntryDate = date;
            e.Narration = "Cash purchase";
        });
        var line = Harness.Line(expenses, amount);
        line.AddTax(tax);
        purchase.AddLine(line);
        return purchase;
    }

    [Fact]
    public async Task JanuaryGivesOutputInputAndBaseForEachTax()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var rows = await TaxSummary.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal(2, rows.Count);
        var twenty = rows.Single(r => r.TaxId == l.Twenty.Id);
        Assert.Equal(("V20", "Tax 20", 20m), (twenty.Code, twenty.Name, twenty.Rate));
        Assert.Equal(1600m, twenty.TaxableBase);
        Assert.Equal(220m, twenty.OutputTax);
        Assert.Equal(100m, twenty.InputTax);
        Assert.Equal(120m, twenty.NetTax);

        var five = rows.Single(r => r.TaxId == l.Five.Id);
        Assert.Equal(("V5", "Tax 5", 5m), (five.Code, five.Name, five.Rate));
        Assert.Equal(400m, five.TaxableBase);
        Assert.Equal(20m, five.OutputTax);
        Assert.Equal(0m, five.InputTax);
        Assert.Equal(20m, five.NetTax);
    }

    [Fact]
    public async Task TheFullYearIncludesTheCashPurchase()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var rows = await TaxSummary.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31));

        var five = rows.Single(r => r.TaxId == l.Five.Id);
        Assert.Equal(700m, five.TaxableBase);
        Assert.Equal(20m, five.OutputTax);
        Assert.Equal(15m, five.InputTax);
        Assert.Equal(5m, five.NetTax);

        var twenty = rows.Single(r => r.TaxId == l.Twenty.Id);
        Assert.Equal(1600m, twenty.TaxableBase);
        Assert.Equal(120m, twenty.NetTax);
    }

    [Fact]
    public async Task ATaxWithNoPostingsStillHasARow()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);
        var zero = await h.TaxAsync(0m);

        var rows = await TaxSummary.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31));

        var row = rows.Single(r => r.TaxId == zero.Id);
        Assert.Equal((0m, 0m, 0m, 0m), (row.TaxableBase, row.OutputTax, row.InputTax, row.NetTax));
    }
}
