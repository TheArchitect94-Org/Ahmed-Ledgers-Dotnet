using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class EquityStatementTests
{
    private static readonly int Year = DateTime.Now.Year;

    private sealed record Ledger(Account Bank, Account Debtors, Account Sales, Account Expenses, Account Capital, Account SharePremium,
        Account Drawings);

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var expenses = await h.AccountAsync(AccountType.OperatingExpense, "Expenses");
        var capital = await h.AccountAsync(AccountType.Equity, "Capital");
        var sharePremium = await h.AccountAsync(AccountType.Equity, "Share premium");
        var drawings = await h.AccountAsync(AccountType.Equity, "Drawings");

        // Opening capital of 500 credited
        h.Db.Balances.Add(new Balance
        {
            AccountId = capital.Id,
            BalanceType = Side.Credit,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            PeriodId = h.Period.Id,
            CurrencyId = h.Currency.Id,
            EntryDate = new DateTime(Year, 1, 1),
            BalanceValue = 500m,
        });
        await h.Db.SaveChangesAsync();

        // Sales of 300 and purchases of 120 give a profit of 180
        await h.Db.PostAsync(Invoice(debtors, sales, 300m, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(CashPurchase(bank, expenses, 120m, new DateTime(Year, 1, 15)));

        // Share premium of 200 received into the bank, and 80 drawn out of it
        await h.Db.PostAsync(Journal(bank, sharePremium, 200m, new DateTime(Year, 3, 1), debit: true));
        await h.Db.PostAsync(Journal(bank, drawings, 80m, new DateTime(Year, 6, 1), debit: false));
        return new Ledger(bank, debtors, sales, expenses, capital, sharePremium, drawings);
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

    // A journal debits or credits the bank, and the other account takes the opposite side
    private static Entry Journal(Account bank, Account other, decimal amount, DateTime date, bool debit)
    {
        var journal = Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = bank.Id;
            e.EntryDate = date;
            e.Narration = "Journal";
            e.Credited = !debit;
        });
        journal.AddLine(Harness.Line(other, amount));
        return journal;
    }

    [Fact]
    public async Task ShowsEachEquityAccountAndTheNetProfit()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);

        var result = await EquityStatement.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31));

        Assert.Equal(3, result.Columns.Count);
        Assert.Equal((500m, 0m, 500m), Column(result, l.Capital));
        Assert.Equal((0m, 200m, 200m), Column(result, l.SharePremium));
        Assert.Equal((0m, -80m, -80m), Column(result, l.Drawings));
        Assert.Equal(500m, result.OpeningEquity);
        Assert.Equal(120m, result.Movements);
        Assert.Equal(180m, result.NetProfit);
        Assert.Equal(800m, result.ClosingEquity);
    }

    [Fact]
    public async Task ClosingEquityEqualsTheBalanceSheetTotalEquity()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);
        var end = new DateTime(Year, 12, 31);

        var result = await EquityStatement.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), end);
        var balanceSheet = await new BalanceSheet(h.Db, h.Entity, end).GetSectionsAsync();

        Assert.Equal(balanceSheet.Results[Statements.TotalEquity], result.ClosingEquity);
    }

    private static (decimal Opening, decimal Movements, decimal Closing) Column(EquityStatementResult result, Account account)
    {
        var column = result.Columns.Single(c => c.Account.Id == account.Id);
        return (column.OpeningEquity, column.Movements, column.ClosingEquity);
    }
}
