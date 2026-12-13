using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class ExtendedTrialBalanceTests
{
    private static readonly int Year = DateTime.Now.Year;

    private sealed record Ledger(Account Bank, Account Debtors, Account Sales, Account Expenses, Account Capital);

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expenses = await h.AccountAsync(AccountType.OperatingExpense, "Expenses");
        var capital = await h.AccountAsync(AccountType.Equity, "Capital");

        // Opening balances: the bank is debited and the capital credited with 500 each
        await OpeningAsync(h, bank, Side.Debit, 500m);
        await OpeningAsync(h, capital, Side.Credit, 500m);

        await h.Db.PostAsync(Invoice(debtors, sales, 100m, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(Receipt(debtors, bank, 40m, new DateTime(Year, 1, 12)));
        await h.Db.PostAsync(Invoice(debtors, sales, 300m, new DateTime(Year, 2, 5)));
        await h.Db.PostAsync(CashPurchase(bank, expenses, 50m, new DateTime(Year, 2, 20)));
        return new Ledger(bank, debtors, sales, expenses, capital);
    }

    private static async Task OpeningAsync(Harness h, Account account, Side side, decimal value)
    {
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            BalanceType = side,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            PeriodId = h.Period.Id,
            CurrencyId = h.Currency.Id,
            EntryDate = new DateTime(Year, 1, 1),
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    private static Entry Invoice(Account debtors, Account sales, decimal amount, DateTime date)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = debtors.Id;
            e.EntryDate = date;
            e.Narration = "Invoice";
        });
        invoice.AddLine(Harness.Line(sales, amount));
        return invoice;
    }

    private static Entry Receipt(Account debtors, Account bank, decimal amount, DateTime date)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt, e =>
        {
            e.AccountId = debtors.Id;
            e.EntryDate = date;
            e.Narration = "Receipt";
        });
        receipt.AddLine(Harness.Line(bank, amount));
        return receipt;
    }

    private static Entry CashPurchase(Account bank, Account expenses, decimal amount, DateTime date)
    {
        var purchase = Harness.NewEntry(EntryKind.CashPurchase, e =>
        {
            e.AccountId = bank.Id;
            e.EntryDate = date;
            e.Narration = "Cash purchase";
        });
        purchase.AddLine(Harness.Line(expenses, amount));
        return purchase;
    }

    private static ExtendedTrialBalanceRow RowOf(ExtendedTrialBalanceResult result, string name) =>
        result.Rows.Single(r => r.Account.Name == name);

    [Fact]
    public async Task JanuaryGivesOpeningMovementAndClosingPerAccount()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);

        var result = await ExtendedTrialBalance.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal(4, result.Rows.Count);
        Assert.Equal((500m, 40m, 0m, 540m), Figures(RowOf(result, "Bank")));
        Assert.Equal((0m, 100m, 40m, 60m), Figures(RowOf(result, "Debtors")));
        Assert.Equal((0m, 0m, 100m, -100m), Figures(RowOf(result, "Sales")));
        Assert.Equal((-500m, 0m, 0m, -500m), Figures(RowOf(result, "Capital")));
        Assert.Equal(new DebitCredit(500m, 500m), result.Totals.Opening);
        Assert.Equal(new DebitCredit(140m, 140m), result.Totals.Movement);
        Assert.Equal(new DebitCredit(600m, 600m), result.Totals.Closing);
    }

    [Fact]
    public async Task FebruaryOpensWithJanuarysClosing()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var result = await ExtendedTrialBalance.GetAsync(h.Db, h.Entity, new DateTime(Year, 2, 1), new DateTime(Year, 2, 28));

        Assert.Equal(5, result.Rows.Count);
        Assert.Equal((540m, 0m, 50m, 490m), Figures(RowOf(result, "Bank")));
        Assert.Equal((60m, 300m, 0m, 360m), Figures(RowOf(result, "Debtors")));
        Assert.Equal((-100m, 0m, 300m, -400m), Figures(RowOf(result, "Sales")));
        Assert.Equal((0m, 50m, 0m, 50m), Figures(RowOf(result, "Expenses")));
        Assert.Equal((-500m, 0m, 0m, -500m), Figures(RowOf(result, "Capital")));
        Assert.Equal(new DebitCredit(600m, 600m), result.Totals.Opening);
        Assert.Equal(new DebitCredit(350m, 350m), result.Totals.Movement);
        Assert.Equal(new DebitCredit(900m, 900m), result.Totals.Closing);

        // The closing balance agrees with the balance at the same date from the ledger
        Assert.Equal(360m, (await h.Db.ClosingBalanceAsync(l.Debtors, new DateTime(Year, 2, 28)))[h.ReportingCurrencyId]);
    }

    [Fact]
    public async Task ClosingBalancesMatchTheTrialBalanceForTheYear()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);

        var result = await ExtendedTrialBalance.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31));
        var trial = await new TrialBalance(h.Db, h.Entity, Year).GetSectionsAsync();

        Assert.Equal(new DebitCredit(490m, 490m), result.Totals.Movement);
        Assert.Equal(new DebitCredit(900m, 900m), result.Totals.Closing);
        Assert.Equal(trial.Debit, result.Totals.Closing.Debit);
        Assert.Equal(trial.Credit, result.Totals.Closing.Credit);
    }

    [Fact]
    public async Task ComparesTheCurrentPeriodWithThePriorOne()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);

        var result = await ComparativeTrialBalance.GetAsync(h.Db, h.Entity, new DateTime(Year, 2, 1), new DateTime(Year, 2, 28),
            new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal(5, result.Rows.Count);
        var bank = result.Rows.Single(r => r.Account.Name == "Bank");
        Assert.Equal((490m, 540m, -50m), (bank.CurrentClosing, bank.PriorClosing, bank.Change));
        var debtors = result.Rows.Single(r => r.Account.Name == "Debtors");
        Assert.Equal((360m, 60m, 300m), (debtors.CurrentClosing, debtors.PriorClosing, debtors.Change));
        var sales = result.Rows.Single(r => r.Account.Name == "Sales");
        Assert.Equal((-400m, -100m, -300m), (sales.CurrentClosing, sales.PriorClosing, sales.Change));
        var expenses = result.Rows.Single(r => r.Account.Name == "Expenses");
        Assert.Equal((50m, 0m, 50m), (expenses.CurrentClosing, expenses.PriorClosing, expenses.Change));
        Assert.Equal(new DebitCredit(900m, 900m), result.Totals.Current);
        Assert.Equal(new DebitCredit(600m, 600m), result.Totals.Prior);
        Assert.Equal(new DebitCredit(350m, 350m), result.Totals.Change);
    }

    private static (decimal Opening, decimal Debit, decimal Credit, decimal Closing) Figures(ExtendedTrialBalanceRow row) =>
        (row.OpeningBalance, row.DebitMovement, row.CreditMovement, row.ClosingBalance);
}
