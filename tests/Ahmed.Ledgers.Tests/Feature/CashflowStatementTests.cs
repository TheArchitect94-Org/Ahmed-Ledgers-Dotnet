using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class CashFlowStatementTests
{
    private static long Owner(Harness h, bool loggedOut) => loggedOut ? h.Entity.Id : 0;

    private static async Task OpeningBalanceAsync(Harness h, LedgerDbContext db, Account account, Side type, decimal value, long owner)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = type,
            BalanceValue = value,
            EntityId = owner,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<EntryLine> LineAsync(Harness h, LedgerDbContext db, AccountType type, decimal amount, bool tax = false)
    {
        var line = Harness.Line(await h.AccountAsync(type, context: db), amount);
        if (tax)
        {
            line.AddTax(await h.TaxAsync(16, context: db));
        }

        return line;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CashFlowStatement(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = loggedOut ? h.AnonymousDb() : h.Db;
        var owner = Owner(h, loggedOut);

        var now = DateTime.Now;
        var endDate = now.Month > 1 ? now.AddMonths(-1).Date : new DateTime(now.Year, now.Month, 1);
        var statement = new CashFlowStatement(db, h.Entity, startDate: endDate);

        var bank = await h.AccountAsync(AccountType.Bank, "Bank Account", context: db);
        await OpeningBalanceAsync(h, db, bank, Side.Debit, 100m, owner);

        // Operating revenue: a client invoice of 500 with tax, and a credit note of 50
        var salesInvoice = Harness.NewEntry(EntryKind.Invoice);
        salesInvoice.AccountId = (await h.AccountAsync(AccountType.Receivable, context: db)).Id;
        salesInvoice.EntryDate = DateTime.Now;
        salesInvoice.Narration = "invoice";
        salesInvoice.EntityId = owner;
        salesInvoice.AddLine(await LineAsync(h, db, AccountType.OperatingRevenue, 500m, tax: true));
        await db.PostAsync(salesInvoice);

        var creditNote = Harness.NewEntry(EntryKind.CreditNote);
        creditNote.AccountId = (await h.AccountAsync(AccountType.Receivable, context: db)).Id;
        creditNote.EntryDate = DateTime.Now;
        creditNote.Narration = "credit note";
        creditNote.EntityId = owner;
        creditNote.AddLine(await LineAsync(h, db, AccountType.OperatingRevenue, 50m));
        await db.PostAsync(creditNote);

        // Non operating revenue: a journal of 500 with tax into the bank
        var revenueJournal = Harness.NewEntry(EntryKind.Journal);
        revenueJournal.AccountId = bank.Id;
        revenueJournal.EntryDate = DateTime.Now;
        revenueJournal.Narration = "journal";
        revenueJournal.Credited = false;
        revenueJournal.EntityId = owner;
        revenueJournal.AddLine(await LineAsync(h, db, AccountType.NonOperatingRevenue, 500m, tax: true));
        await db.PostAsync(revenueJournal);

        // Operating expense: a supplier bill of 100 with tax
        var operatingBill = Harness.NewEntry(EntryKind.Bill);
        operatingBill.AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id;
        operatingBill.EntryDate = DateTime.Now;
        operatingBill.Narration = "operating bill";
        operatingBill.EntityId = owner;
        operatingBill.AddLine(await LineAsync(h, db, AccountType.OperatingExpense, 100m, tax: true));
        await db.PostAsync(operatingBill);

        // Non operating expenses: a direct expense bill of 100 with tax, a depreciation journal of 50, a cash purchase of 50
        // from the bank, and a debit note of 50
        var directBill = Harness.NewEntry(EntryKind.Bill);
        directBill.AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id;
        directBill.EntryDate = DateTime.Now;
        directBill.Narration = "direct bill";
        directBill.EntityId = owner;
        directBill.AddLine(await LineAsync(h, db, AccountType.DirectExpense, 100m, tax: true));
        await db.PostAsync(directBill);

        var depreciation = Harness.NewEntry(EntryKind.Journal);
        depreciation.AccountId = (await h.AccountAsync(AccountType.ContraAsset, context: db)).Id;
        depreciation.EntryDate = DateTime.Now;
        depreciation.Narration = "depreciation";
        depreciation.EntityId = owner;
        depreciation.AddLine(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(depreciation);

        var cashPurchase = Harness.NewEntry(EntryKind.CashPurchase);
        cashPurchase.AccountId = bank.Id;
        cashPurchase.EntryDate = DateTime.Now;
        cashPurchase.Narration = "cash purchase";
        cashPurchase.EntityId = owner;
        cashPurchase.AddLine(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(cashPurchase);

        var debitNote = Harness.NewEntry(EntryKind.DebitNote);
        debitNote.AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id;
        debitNote.EntryDate = DateTime.Now;
        debitNote.Narration = "debit note";
        debitNote.EntityId = owner;
        debitNote.AddLine(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(debitNote);

        // Current asset: a supplier bill of 100 for inventory, with tax
        var inventoryBill = Harness.NewEntry(EntryKind.Bill);
        inventoryBill.AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id;
        inventoryBill.EntryDate = DateTime.Now;
        inventoryBill.Narration = "inventory bill";
        inventoryBill.EntityId = owner;
        inventoryBill.AddLine(await LineAsync(h, db, AccountType.Inventory, 100m, tax: true));
        await db.PostAsync(inventoryBill);

        // Current liability: a journal crediting a current liability with 100 from the bank
        var currentLiabilityJournal = Harness.NewEntry(EntryKind.Journal);
        currentLiabilityJournal.AccountId = (await h.AccountAsync(AccountType.CurrentLiability, context: db)).Id;
        currentLiabilityJournal.EntryDate = DateTime.Now;
        currentLiabilityJournal.Narration = "current liability";
        currentLiabilityJournal.EntityId = owner;
        currentLiabilityJournal.AddLine(Harness.Line(bank, 100m));
        await db.PostAsync(currentLiabilityJournal);

        // Non current asset: a journal crediting the bank 150 for a non current asset
        var assetJournal = Harness.NewEntry(EntryKind.Journal);
        assetJournal.AccountId = bank.Id;
        assetJournal.EntryDate = DateTime.Now;
        assetJournal.Narration = "non current asset";
        assetJournal.EntityId = owner;
        assetJournal.AddLine(await LineAsync(h, db, AccountType.NonCurrentAsset, 150m));
        await db.PostAsync(assetJournal);

        // Non current liability: a journal crediting a non current liability with 100 paid into the bank
        var liabilityJournal = Harness.NewEntry(EntryKind.Journal);
        liabilityJournal.AccountId = (await h.AccountAsync(AccountType.NonCurrentLiability, context: db)).Id;
        liabilityJournal.EntryDate = DateTime.Now;
        liabilityJournal.Narration = "non current liability";
        liabilityJournal.EntityId = owner;
        liabilityJournal.AddLine(Harness.Line(bank, 100m));
        await db.PostAsync(liabilityJournal);

        // Equity: a journal crediting equity with 100 paid into the bank
        var equityJournal = Harness.NewEntry(EntryKind.Journal);
        equityJournal.AccountId = (await h.AccountAsync(AccountType.Equity, context: db)).Id;
        equityJournal.EntryDate = DateTime.Now;
        equityJournal.Narration = "equity";
        equityJournal.EntityId = owner;
        equityJournal.AddLine(Harness.Line(bank, 100m));
        await db.PostAsync(equityJournal);

        await statement.GetSectionsAsync();

        Assert.Equal(50m, statement.Balances[Statements.Provisions]);
        Assert.Equal(-530m, statement.Balances[Statements.Receivables]);
        Assert.Equal(298m, statement.Balances[Statements.Payables]);
        Assert.Equal(112m, statement.Balances[Statements.Taxation]);
        Assert.Equal(-100m, statement.Balances[Statements.CurrentAssets]);
        Assert.Equal(100m, statement.Balances[Statements.CurrentLiabilities]);
        Assert.Equal(-150m, statement.Balances[Statements.NonCurrentAssets]);
        Assert.Equal(100m, statement.Balances[Statements.NonCurrentLiabilities]);
        Assert.Equal(100m, statement.Balances[Statements.Equity]);
        Assert.Equal(700m, statement.Balances[Statements.Profit]);
        Assert.Equal(100m, statement.Balances[Statements.StartCashBalance]);
        Assert.Equal(680m, statement.Balances[Statements.NetCashFlow]);

        Assert.Equal(780m, statement.Results[Statements.EndCashBalance]);
        Assert.Equal(780m, statement.Results[Statements.CashbookBalance]);
        Assert.Equal(630m, statement.Results[Statements.OperationsCashFlow]);
        Assert.Equal(-150m, statement.Results[Statements.InvestmentCashFlow]);
        Assert.Equal(200m, statement.Results[Statements.FinancingCashFlow]);
    }
}
