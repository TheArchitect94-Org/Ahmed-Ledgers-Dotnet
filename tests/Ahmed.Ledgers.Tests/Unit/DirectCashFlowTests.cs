using Ahmed.Ledgers;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;

namespace Ahmed.Ledgers.Tests.Unit;

public class DirectCashFlowTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static Entry Document(EntryKind kind, Account main, Account line, decimal amount, DateTime date)
    {
        var entry = Harness.NewEntry(kind);
        entry.AccountId = main.Id;
        entry.EntryDate = date;
        entry.Narration = kind.ToString();
        entry.AddLine(Harness.Line(line, amount));
        return entry;
    }

    [Fact]
    public async Task ReceiptsAndPaymentsOnBanksWithTransfersLeftOut()
    {
        await using var h = await Harness.CreateAsync();
        var cash = await h.AccountAsync(AccountType.Bank, "Cash");
        var savings = await h.AccountAsync(AccountType.Bank, "Savings");
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var creditors = await h.AccountAsync(AccountType.Payable, "Creditors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");

        await h.Db.PostAsync(Document(EntryKind.CashSale, cash, sales, 500m, new DateTime(Year, 2, 10)));
        await h.Db.PostAsync(Document(EntryKind.Receipt, debtors, cash, 300m, new DateTime(Year, 3, 5)));
        await h.Db.PostAsync(Document(EntryKind.Payment, creditors, cash, 120m, new DateTime(Year, 3, 12)));
        await h.Db.PostAsync(Document(EntryKind.Contra, cash, savings, 200m, new DateTime(Year, 3, 15)));
        await h.Db.PostAsync(Document(EntryKind.CashSale, cash, sales, 50m, new DateTime(Year, 3, 20)));

        var result = await DirectCashFlow.GetAsync(h.Db, h.Entity, new DateTime(Year, 3, 1), new DateTime(Year, 3, 31), default);

        Assert.Equal(new[] { "Operating Revenue", "Receivable" }, result.Receipts.Select(r => r.Label).ToArray());
        Assert.Equal(new[] { 50m, 300m }, result.Receipts.Select(r => r.Amount).ToArray());
        Assert.Equal(new[] { AccountType.OperatingRevenue, AccountType.Receivable }, result.Receipts.Select(r => r.CounterType).ToArray());

        Assert.Single(result.Payments);
        Assert.Equal(AccountType.Payable, result.Payments[0].CounterType);
        Assert.Equal(120m, result.Payments[0].Amount);

        Assert.Equal(230m, result.Net);
        Assert.Equal(500m, result.OpeningCash);
        Assert.Equal(730m, result.ClosingCash);
        Assert.Equal(result.ClosingCash, result.OpeningCash + result.Net);
    }

    [Fact]
    public async Task TransfersBetweenBanksNetToZeroAndAreNotReceiptsOrPayments()
    {
        await using var h = await Harness.CreateAsync();
        var cash = await h.AccountAsync(AccountType.Bank, "Cash");
        var savings = await h.AccountAsync(AccountType.Bank, "Savings");
        await h.Db.PostAsync(Document(EntryKind.Contra, cash, savings, 200m, new DateTime(Year, 3, 15)));

        var result = await DirectCashFlow.GetAsync(h.Db, h.Entity, new DateTime(Year, 3, 1), new DateTime(Year, 3, 31), default);

        Assert.Empty(result.Receipts);
        Assert.Empty(result.Payments);
        Assert.Equal(0m, result.Net);
        Assert.Equal(result.OpeningCash, result.ClosingCash);
    }
}
