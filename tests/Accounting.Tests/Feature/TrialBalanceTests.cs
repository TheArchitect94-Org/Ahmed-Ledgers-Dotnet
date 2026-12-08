using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/TrialBalanceTest.php. The upstream line items have random amounts and random account
/// types; these use fixed amounts and types, chosen so that every asserted account keeps a non-zero balance. The logged out
/// variant saves through a context with no user, so the records must name their entity.
/// </summary>
public class TrialBalanceTests
{
    /// <summary>0 lets the context use the signed in user's entity; a logged out context must name it.</summary>
    private static long Owner(Harness h, bool loggedOut) => loggedOut ? h.Entity.Id : 0;

    /// <summary>An opening balance of 100 in the current reporting period, dated before it, in the given currency.</summary>
    private static async Task OpeningAsync(Harness h, AccountingDbContext db, Account account, EntryType type, long owner, Currency? currency = null)
    {
        currency ??= h.Currency;
        var rate = await h.ExchangeRateAsync(1m, currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = type,
            BalanceValue = 100m,
            EntityId = owner,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A line item on a new account of the type.</summary>
    private static async Task<LineItem> LineAsync(Harness h, AccountingDbContext db, decimal amount, AccountType type = AccountType.OtherExpense) =>
        Harness.LineItem(await h.AccountAsync(type, context: db), amount);

    private static async Task<SupplierBill> BillAsync(Harness h, AccountingDbContext db, Account payable, LineItem line, long owner)
    {
        var bill = new SupplierBill { AccountId = payable.Id, TransactionDate = DateTime.Now, Narration = "bill", EntityId = owner };
        bill.AddLineItem(line);
        await db.PostAsync(bill);
        return bill;
    }

    private static async Task JournalAsync(AccountingDbContext db, Account account, LineItem line, long owner)
    {
        var journal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", EntityId = owner };
        journal.AddLineItem(line);
        await db.PostAsync(journal);
    }

    private static async Task InvoiceAsync(AccountingDbContext db, Account receivable, LineItem line, long owner)
    {
        var invoice = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice", EntityId = owner };
        invoice.AddLineItem(line);
        await db.PostAsync(invoice);
    }

    private static async Task CashPurchaseAsync(Harness h, AccountingDbContext db, Account bank, Currency currency, LineItem line, long owner)
    {
        var rate = await h.ExchangeRateAsync(1m, currency, context: db);
        var purchase = new CashPurchase
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "cash purchase",
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
            EntityId = owner,
        };
        purchase.AddLineItem(line);
        await db.PostAsync(purchase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrialBalance(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = loggedOut ? h.AnonymousDb() : h.Db;
        var owner = Owner(h, loggedOut);

        // Balance sheet: assets, each with an opening debit of 100 and then a transaction
        var nonCurrentAsset = await h.AccountAsync(AccountType.NonCurrentAsset, context: db);
        await OpeningAsync(h, db, nonCurrentAsset, EntryType.Debit, owner);
        await BillAsync(h, db, await h.AccountAsync(AccountType.Payable, context: db), Harness.LineItem(nonCurrentAsset, 10m), owner);

        var contraAsset = await h.AccountAsync(AccountType.ContraAsset, context: db);
        await OpeningAsync(h, db, contraAsset, EntryType.Debit, owner);
        await JournalAsync(db, contraAsset, await LineAsync(h, db, 20m), owner);

        var inventory = await h.AccountAsync(AccountType.Inventory, context: db);
        await OpeningAsync(h, db, inventory, EntryType.Debit, owner);

        var currency = await h.CurrencyAsync(context: db);
        var bank = await h.AccountAsync(AccountType.Bank, currency: currency, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.LineItem(inventory, 30m), owner);

        await OpeningAsync(h, db, bank, EntryType.Debit, owner, currency);
        var contraEntry = new ContraEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Bank, currency: currency, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "contra entry",
            CurrencyId = currency.Id,
            ExchangeRateId = (await h.ExchangeRateAsync(1m, currency, context: db)).Id,
            EntityId = owner,
        };
        contraEntry.AddLineItem(Harness.LineItem(bank, 50m));
        await db.PostAsync(contraEntry);

        var currentAsset = await h.AccountAsync(AccountType.CurrentAsset, context: db);
        await OpeningAsync(h, db, currentAsset, EntryType.Debit, owner);
        await JournalAsync(db, currentAsset, await LineAsync(h, db, 20m), owner);

        var receivable = await h.AccountAsync(AccountType.Receivable, context: db);
        await OpeningAsync(h, db, receivable, EntryType.Debit, owner);
        await InvoiceAsync(db, receivable, await LineAsync(h, db, 40m, AccountType.OperatingRevenue), owner);

        // Balance sheet: liabilities, equity and reconciliation, each with an opening credit of 100 and then a journal
        var nonCurrentLiability = await h.AccountAsync(AccountType.NonCurrentLiability, context: db);
        await OpeningAsync(h, db, nonCurrentLiability, EntryType.Credit, owner);
        await JournalAsync(db, nonCurrentLiability, await LineAsync(h, db, 20m), owner);

        var control = await h.AccountAsync(AccountType.Control, context: db);
        await OpeningAsync(h, db, control, EntryType.Credit, owner);
        await JournalAsync(db, control, await LineAsync(h, db, 20m), owner);

        var currentLiability = await h.AccountAsync(AccountType.CurrentLiability, context: db);
        await OpeningAsync(h, db, currentLiability, EntryType.Credit, owner);
        await JournalAsync(db, currentLiability, await LineAsync(h, db, 20m), owner);

        var payable = await h.AccountAsync(AccountType.Payable, context: db);
        await OpeningAsync(h, db, payable, EntryType.Credit, owner);
        await BillAsync(h, db, payable, Harness.LineItem(nonCurrentAsset, 10m), owner);

        var reconciliation = await h.AccountAsync(AccountType.Reconciliation, context: db);
        await OpeningAsync(h, db, reconciliation, EntryType.Credit, owner);
        await JournalAsync(db, reconciliation, await LineAsync(h, db, 20m), owner);

        var equity = await h.AccountAsync(AccountType.Equity, context: db);
        await OpeningAsync(h, db, equity, EntryType.Credit, owner);
        await JournalAsync(db, equity, await LineAsync(h, db, 20m), owner);

        // Income statement: revenue and expense accounts, each with one transaction
        var operatingIncome = await h.AccountAsync(AccountType.OperatingRevenue, context: db);
        await InvoiceAsync(db, receivable, Harness.LineItem(operatingIncome, 40m), owner);

        var operatingExpenses = await h.AccountAsync(AccountType.OperatingExpense, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.LineItem(operatingExpenses, 40m), owner);

        var nonOperatingRevenue = await h.AccountAsync(AccountType.NonOperatingRevenue, context: db);
        await JournalAsync(db, nonOperatingRevenue, await LineAsync(h, db, 40m), owner);

        var directExpense = await h.AccountAsync(AccountType.DirectExpense, context: db);
        await BillAsync(h, db, payable, Harness.LineItem(directExpense, 40m), owner);

        var overheadExpense = await h.AccountAsync(AccountType.OverheadExpense, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.LineItem(overheadExpense, 40m), owner);

        var otherExpense = await h.AccountAsync(AccountType.OtherExpense, context: db);
        await BillAsync(h, db, payable, Harness.LineItem(otherExpense, 40m), owner);

        var trialBalance = new TrialBalance(db, h.Entity);
        await trialBalance.GetSectionsAsync();

        // The trial balance balances
        Assert.Equal(Math.Round(trialBalance.Debit, 0), Math.Round(trialBalance.Credit, 0));

        var bs = trialBalance.Accounts[Statements.BalanceSheet];
        AssertContains(bs, AccountType.NonCurrentAsset, nonCurrentAsset);
        AssertContains(bs, AccountType.ContraAsset, contraAsset);
        AssertContains(bs, AccountType.Inventory, inventory);
        AssertContains(bs, AccountType.Bank, bank);
        AssertContains(bs, AccountType.CurrentAsset, currentAsset);
        AssertContains(bs, AccountType.Receivable, receivable);
        AssertContains(bs, AccountType.NonCurrentLiability, nonCurrentLiability);
        AssertContains(bs, AccountType.Control, control);
        AssertContains(bs, AccountType.CurrentLiability, currentLiability);
        AssertContains(bs, AccountType.Payable, payable);
        AssertContains(bs, AccountType.Reconciliation, reconciliation);
        AssertContains(bs, AccountType.Equity, equity);

        var isAccounts = trialBalance.Accounts[Statements.IncomeStatement];
        AssertContains(isAccounts, AccountType.OperatingRevenue, operatingIncome);
        AssertContains(isAccounts, AccountType.OperatingExpense, operatingExpenses);
        AssertContains(isAccounts, AccountType.NonOperatingRevenue, nonOperatingRevenue);
        AssertContains(isAccounts, AccountType.DirectExpense, directExpense);
        AssertContains(isAccounts, AccountType.OverheadExpense, overheadExpense);
        AssertContains(isAccounts, AccountType.OtherExpense, otherExpense);
    }

    /// <summary>The account is in the group of its type, under the statement.</summary>
    private static void AssertContains(Dictionary<string, TrialBalanceGroup> groups, AccountType type, Account account)
    {
        Assert.True(groups.TryGetValue(FinancialStatement.Key(type), out var group), $"No {type} group");
        Assert.Contains(group.Accounts, a => a.Id == account.Id);
    }
}
