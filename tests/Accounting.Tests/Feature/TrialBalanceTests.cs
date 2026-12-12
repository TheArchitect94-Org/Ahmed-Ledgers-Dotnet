using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Entries;

namespace Accounting.Tests.Feature;

public class TrialBalanceTests
{
    private static long Owner(Harness h, bool loggedOut) => loggedOut ? h.Entity.Id : 0;

    private static async Task OpeningAsync(Harness h, AccountingDbContext db, Account account, Side type, long owner, Currency? currency = null)
    {
        currency ??= h.Currency;
        var rate = await h.ExchangeRateAsync(1m, currency, context: db);
        db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = type,
            BalanceValue = 100m,
            EntityId = owner,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<EntryLine> LineAsync(Harness h, AccountingDbContext db, decimal amount, AccountType type = AccountType.OtherExpense) =>
        Harness.Line(await h.AccountAsync(type, context: db), amount);

    private static async Task<Entry> BillAsync(Harness h, AccountingDbContext db, Account payable, EntryLine line, long owner)
    {
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = payable.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.EntityId = owner;
        bill.AddLine(line);
        await db.PostAsync(bill);
        return bill;
    }

    private static async Task JournalAsync(AccountingDbContext db, Account account, EntryLine line, long owner)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.EntityId = owner;
        journal.AddLine(line);
        await db.PostAsync(journal);
    }

    private static async Task InvoiceAsync(AccountingDbContext db, Account receivable, EntryLine line, long owner)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.EntityId = owner;
        invoice.AddLine(line);
        await db.PostAsync(invoice);
    }

    private static async Task CashPurchaseAsync(Harness h, AccountingDbContext db, Account bank, Currency currency, EntryLine line, long owner)
    {
        var rate = await h.ExchangeRateAsync(1m, currency, context: db);
        var purchase = Harness.NewEntry(EntryKind.CashPurchase);
        purchase.AccountId = bank.Id;
        purchase.EntryDate = DateTime.Now;
        purchase.Narration = "cash purchase";
        purchase.CurrencyId = currency.Id;
        purchase.ExchangeRateId = rate.Id;
        purchase.EntityId = owner;
        purchase.AddLine(line);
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

        // Balance sheet: assets, each with an opening debit of 100 and then an entry
        var nonCurrentAsset = await h.AccountAsync(AccountType.NonCurrentAsset, context: db);
        await OpeningAsync(h, db, nonCurrentAsset, Side.Debit, owner);
        await BillAsync(h, db, await h.AccountAsync(AccountType.Payable, context: db), Harness.Line(nonCurrentAsset, 10m), owner);

        var contraAsset = await h.AccountAsync(AccountType.ContraAsset, context: db);
        await OpeningAsync(h, db, contraAsset, Side.Debit, owner);
        await JournalAsync(db, contraAsset, await LineAsync(h, db, 20m), owner);

        var inventory = await h.AccountAsync(AccountType.Inventory, context: db);
        await OpeningAsync(h, db, inventory, Side.Debit, owner);

        var currency = await h.CurrencyAsync(context: db);
        var bank = await h.AccountAsync(AccountType.Bank, currency: currency, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.Line(inventory, 30m), owner);

        await OpeningAsync(h, db, bank, Side.Debit, owner, currency);
        var bankTransfer = Harness.NewEntry(EntryKind.Contra);
        bankTransfer.AccountId = (await h.AccountAsync(AccountType.Bank, currency: currency, context: db)).Id;
        bankTransfer.EntryDate = DateTime.Now;
        bankTransfer.Narration = "contra entry";
        bankTransfer.CurrencyId = currency.Id;
        bankTransfer.ExchangeRateId = (await h.ExchangeRateAsync(1m, currency, context: db)).Id;
        bankTransfer.EntityId = owner;
        bankTransfer.AddLine(Harness.Line(bank, 50m));
        await db.PostAsync(bankTransfer);

        var currentAsset = await h.AccountAsync(AccountType.CurrentAsset, context: db);
        await OpeningAsync(h, db, currentAsset, Side.Debit, owner);
        await JournalAsync(db, currentAsset, await LineAsync(h, db, 20m), owner);

        var receivable = await h.AccountAsync(AccountType.Receivable, context: db);
        await OpeningAsync(h, db, receivable, Side.Debit, owner);
        await InvoiceAsync(db, receivable, await LineAsync(h, db, 40m, AccountType.OperatingRevenue), owner);

        // Balance sheet: liabilities, equity and reconciliation, each with an opening credit of 100 and then a journal
        var nonCurrentLiability = await h.AccountAsync(AccountType.NonCurrentLiability, context: db);
        await OpeningAsync(h, db, nonCurrentLiability, Side.Credit, owner);
        await JournalAsync(db, nonCurrentLiability, await LineAsync(h, db, 20m), owner);

        var control = await h.AccountAsync(AccountType.Control, context: db);
        await OpeningAsync(h, db, control, Side.Credit, owner);
        await JournalAsync(db, control, await LineAsync(h, db, 20m), owner);

        var currentLiability = await h.AccountAsync(AccountType.CurrentLiability, context: db);
        await OpeningAsync(h, db, currentLiability, Side.Credit, owner);
        await JournalAsync(db, currentLiability, await LineAsync(h, db, 20m), owner);

        var payable = await h.AccountAsync(AccountType.Payable, context: db);
        await OpeningAsync(h, db, payable, Side.Credit, owner);
        await BillAsync(h, db, payable, Harness.Line(nonCurrentAsset, 10m), owner);

        var reconciliation = await h.AccountAsync(AccountType.Reconciliation, context: db);
        await OpeningAsync(h, db, reconciliation, Side.Credit, owner);
        await JournalAsync(db, reconciliation, await LineAsync(h, db, 20m), owner);

        var equity = await h.AccountAsync(AccountType.Equity, context: db);
        await OpeningAsync(h, db, equity, Side.Credit, owner);
        await JournalAsync(db, equity, await LineAsync(h, db, 20m), owner);

        // Income statement: revenue and expense accounts, each with one entry
        var operatingIncome = await h.AccountAsync(AccountType.OperatingRevenue, context: db);
        await InvoiceAsync(db, receivable, Harness.Line(operatingIncome, 40m), owner);

        var operatingExpenses = await h.AccountAsync(AccountType.OperatingExpense, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.Line(operatingExpenses, 40m), owner);

        var nonOperatingRevenue = await h.AccountAsync(AccountType.NonOperatingRevenue, context: db);
        await JournalAsync(db, nonOperatingRevenue, await LineAsync(h, db, 40m), owner);

        var directExpense = await h.AccountAsync(AccountType.DirectExpense, context: db);
        await BillAsync(h, db, payable, Harness.Line(directExpense, 40m), owner);

        var overheadExpense = await h.AccountAsync(AccountType.OverheadExpense, context: db);
        await CashPurchaseAsync(h, db, await h.AccountAsync(AccountType.Bank, currency: currency, context: db), currency,
            Harness.Line(overheadExpense, 40m), owner);

        var otherExpense = await h.AccountAsync(AccountType.OtherExpense, context: db);
        await BillAsync(h, db, payable, Harness.Line(otherExpense, 40m), owner);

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

    private static void AssertContains(Dictionary<string, TrialBalanceGroup> groups, AccountType type, Account account)
    {
        Assert.True(groups.TryGetValue(FinancialStatement.Key(type), out var group), $"No {type} group");
        Assert.Contains(group.Accounts, a => a.Id == account.Id);
    }
}
