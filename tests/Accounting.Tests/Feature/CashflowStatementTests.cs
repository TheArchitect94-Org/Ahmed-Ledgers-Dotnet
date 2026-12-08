using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/CashflowStatementTest.php. The logged out variant saves through a context with no user, so
/// the records must name their entity; the statement is given the entity explicitly.
/// </summary>
public class CashFlowStatementTests
{
    /// <summary>0 lets the context use the signed in user's entity; a logged out context must name it.</summary>
    private static long Owner(Harness h, bool loggedOut) => loggedOut ? h.Entity.Id : 0;

    /// <summary>An opening balance in the current reporting period, dated before it, as the upstream Balance factory creates.</summary>
    private static async Task OpeningBalanceAsync(Harness h, AccountingDbContext db, Account account, EntryType type, decimal value, long owner)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = type,
            BalanceValue = value,
            EntityId = owner,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A line item on a new account of the type, with 16% VAT when asked.</summary>
    private static async Task<LineItem> LineAsync(Harness h, AccountingDbContext db, AccountType type, decimal amount, bool vat = false)
    {
        var line = Harness.LineItem(await h.AccountAsync(type, context: db), amount);
        if (vat)
        {
            line.AddVat(await h.VatAsync(16, context: db));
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

        // As the upstream test: the statement starts last month, or on the first of this month in January. The upstream
        // constructor takes this date as the start, and the statement is built before anything is posted, as upstream does.
        var now = DateTime.Now;
        var endDate = now.Month > 1 ? now.AddMonths(-1).Date : new DateTime(now.Year, now.Month, 1);
        var statement = new CashFlowStatement(db, h.Entity, startDate: endDate);

        var bank = await h.AccountAsync(AccountType.Bank, "Bank Account", context: db);
        await OpeningBalanceAsync(h, db, bank, EntryType.Debit, 100m, owner);

        // Operating revenue: a client invoice of 500 with VAT, and a credit note of 50
        var clientInvoice = new ClientInvoice
        {
            AccountId = (await h.AccountAsync(AccountType.Receivable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            EntityId = owner,
        };
        clientInvoice.AddLineItem(await LineAsync(h, db, AccountType.OperatingRevenue, 500m, vat: true));
        await db.PostAsync(clientInvoice);

        var creditNote = new CreditNote
        {
            AccountId = (await h.AccountAsync(AccountType.Receivable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "credit note",
            EntityId = owner,
        };
        creditNote.AddLineItem(await LineAsync(h, db, AccountType.OperatingRevenue, 50m));
        await db.PostAsync(creditNote);

        // Non operating revenue: a journal of 500 with VAT into the bank
        var revenueJournal = new JournalEntry
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Credited = false,
            EntityId = owner,
        };
        revenueJournal.AddLineItem(await LineAsync(h, db, AccountType.NonOperatingRevenue, 500m, vat: true));
        await db.PostAsync(revenueJournal);

        // Operating expense: a supplier bill of 100 with VAT
        var operatingBill = new SupplierBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "operating bill",
            EntityId = owner,
        };
        operatingBill.AddLineItem(await LineAsync(h, db, AccountType.OperatingExpense, 100m, vat: true));
        await db.PostAsync(operatingBill);

        // Non operating expenses: a direct expense bill of 100 with VAT, a depreciation journal of 50, a cash purchase of 50
        // from the bank, and a debit note of 50
        var directBill = new SupplierBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "direct bill",
            EntityId = owner,
        };
        directBill.AddLineItem(await LineAsync(h, db, AccountType.DirectExpense, 100m, vat: true));
        await db.PostAsync(directBill);

        var depreciation = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.ContraAsset, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "depreciation",
            EntityId = owner,
        };
        depreciation.AddLineItem(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(depreciation);

        var cashPurchase = new CashPurchase
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "cash purchase",
            EntityId = owner,
        };
        cashPurchase.AddLineItem(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(cashPurchase);

        var debitNote = new DebitNote
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "debit note",
            EntityId = owner,
        };
        debitNote.AddLineItem(await LineAsync(h, db, AccountType.OtherExpense, 50m));
        await db.PostAsync(debitNote);

        // Current asset: a supplier bill of 100 for inventory, with VAT
        var inventoryBill = new SupplierBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "inventory bill",
            EntityId = owner,
        };
        inventoryBill.AddLineItem(await LineAsync(h, db, AccountType.Inventory, 100m, vat: true));
        await db.PostAsync(inventoryBill);

        // Current liability: a journal crediting a current liability with 100 from the bank
        var currentLiabilityJournal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.CurrentLiability, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "current liability",
            EntityId = owner,
        };
        currentLiabilityJournal.AddLineItem(Harness.LineItem(bank, 100m));
        await db.PostAsync(currentLiabilityJournal);

        // Non current asset: a journal crediting the bank 150 for a non current asset
        var assetJournal = new JournalEntry
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "non current asset",
            EntityId = owner,
        };
        assetJournal.AddLineItem(await LineAsync(h, db, AccountType.NonCurrentAsset, 150m));
        await db.PostAsync(assetJournal);

        // Non current liability: a journal crediting a non current liability with 100 paid into the bank
        var liabilityJournal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.NonCurrentLiability, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "non current liability",
            EntityId = owner,
        };
        liabilityJournal.AddLineItem(Harness.LineItem(bank, 100m));
        await db.PostAsync(liabilityJournal);

        // Equity: a journal crediting equity with 100 paid into the bank
        var equityJournal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Equity, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "equity",
            EntityId = owner,
        };
        equityJournal.AddLineItem(Harness.LineItem(bank, 100m));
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
