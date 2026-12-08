using Accounting;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>
/// The ports of the upstream per-type tests: CashSaleTest, CreditNoteTest, DebitNoteTest, CashPurchaseTest,
/// SupplierBillTest (the VAT-bearing types), and ClientReceiptTest, SupplierPaymentTest, ContraEntryTest (no VAT). Each
/// type's create, post, line item account, main account and find tests are the same tests with that type's accounts and
/// messages. ClientInvoiceTests covers the type IN.
/// </summary>
public class TransactionKindTests
{
    private const string PurchasableMessage =
        "Operating Expense, Direct Expense, Overhead Expense, Other Expense, Non Current Asset, Current Asset, Inventory";

    /// <summary>What a transaction type's tests use: its sides, accounts, messages and class.</summary>
    private sealed record Kind(
        string Prefix,
        bool Credited,
        AccountType Main,
        AccountType Line,
        AccountType BadLine,
        string BadLineMessage,
        AccountType BadMain,
        string BadMainMessage,
        bool Vat,
        Func<long, Transaction> Create);

    private static readonly Dictionary<string, Kind> Kinds = new()
    {
        ["CS"] = new("CS", false, AccountType.Bank, AccountType.OperatingRevenue, AccountType.Reconciliation,
            "Cash Sale LineItem Account must be of type Operating Revenue", AccountType.Reconciliation,
            "Cash Sale Main Account must be of type Bank", true, id => new CashSale { AccountId = id, TransactionDate = DateTime.Now, Narration = "sale" }),
        ["CN"] = new("CN", true, AccountType.Receivable, AccountType.OperatingRevenue, AccountType.Reconciliation,
            "Credit Note LineItem Account must be of type Operating Revenue", AccountType.Reconciliation,
            "Credit Note Main Account must be of type Receivable", true, id => new CreditNote { AccountId = id, TransactionDate = DateTime.Now, Narration = "note" }),
        ["DN"] = new("DN", false, AccountType.Payable, AccountType.DirectExpense, AccountType.Reconciliation,
            "Debit Note LineItem Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Debit Note Main Account must be of type Payable", true, id => new DebitNote { AccountId = id, TransactionDate = DateTime.Now, Narration = "note" }),
        ["CP"] = new("CP", true, AccountType.Bank, AccountType.OperatingExpense, AccountType.Reconciliation,
            "Cash Purchase LineItem Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Cash Purchase Main Account must be of type Bank", true, id => new CashPurchase { AccountId = id, TransactionDate = DateTime.Now, Narration = "purchase" }),
        ["BL"] = new("BL", true, AccountType.Payable, AccountType.DirectExpense, AccountType.Reconciliation,
            "Supplier Bill LineItem Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Supplier Bill Main Account must be of type Payable", true, id => new SupplierBill { AccountId = id, TransactionDate = DateTime.Now, Narration = "bill" }),
        ["RC"] = new("RC", true, AccountType.Receivable, AccountType.Bank, AccountType.Reconciliation,
            "Client Receipt LineItem Account must be of type Bank", AccountType.Reconciliation,
            "Client Receipt Main Account must be of type Receivable", false, id => new ClientReceipt { AccountId = id, TransactionDate = DateTime.Now, Narration = "receipt" }),
        ["PY"] = new("PY", false, AccountType.Payable, AccountType.Bank, AccountType.Reconciliation,
            "Supplier Payment LineItem Account must be of type Bank", AccountType.Reconciliation,
            "Supplier Payment Main Account must be of type Payable", false, id => new SupplierPayment { AccountId = id, TransactionDate = DateTime.Now, Narration = "payment" }),
        ["CE"] = new("CE", false, AccountType.Bank, AccountType.Bank, AccountType.Reconciliation,
            "Contra Entry LineItem Account must be of type Bank", AccountType.Reconciliation,
            "Contra Entry Main Account must be of type Bank", false, id => new ContraEntry { AccountId = id, TransactionDate = DateTime.Now, Narration = "contra" }),
    };

    public static TheoryData<string> Codes => new("CS", "CN", "DN", "CP", "BL", "RC", "PY", "CE");

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Create(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(kind.Main);

        var transaction = kind.Create(account.Id);
        h.Db.Transactions.Add(transaction);
        await h.Db.SaveChangesAsync();

        Assert.Equal(account.Id, transaction.AccountId);
        Assert.Equal($"{kind.Prefix}0{h.Period.PeriodCount}/0001", transaction.TransactionNo);
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Post(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var main = await h.AccountAsync(kind.Main, "Main");
        var line = await h.AccountAsync(kind.Line, "Line");

        var transaction = kind.Create(main.Id);
        var lineItem = Harness.LineItem(line, 100, 1);
        Vat? vat = null;
        if (kind.Vat)
        {
            vat = await h.VatAsync(16);
            lineItem.AddVat(vat);
        }

        transaction.AddLineItem(lineItem);
        await h.Db.PostAsync(transaction);

        var ledgers = await h.Db.Ledgers.Where(l => l.TransactionId == transaction.Id).OrderBy(l => l.Id).ToListAsync();
        var debits = ledgers.Where(l => l.EntryType == EntryType.Debit).ToList();
        var credits = ledgers.Where(l => l.EntryType == EntryType.Credit).ToList();

        // The main account is on the debit side unless the type is credited, and the line account on the other
        var (debitPost, debitFolio) = kind.Credited ? (line.Id, main.Id) : (main.Id, line.Id);
        var debit = debits[0];
        var credit = credits[0];
        Assert.Equal(debitPost, debit.PostAccountId);
        Assert.Equal(debitFolio, debit.FolioAccountId);
        Assert.Equal(debitFolio, credit.PostAccountId);
        Assert.Equal(debitPost, credit.FolioAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);

        if (vat is null)
        {
            Assert.Equal(2, ledgers.Count);
            Assert.Equal(100m, await h.Db.GetAmountAsync(transaction));
            return;
        }

        var (vatPost, vatFolio) = kind.Credited ? (vat.AccountId!.Value, main.Id) : (main.Id, vat.AccountId!.Value);
        var vatDebit = debits[1];
        var vatCredit = credits[1];
        Assert.Equal(vatPost, vatDebit.PostAccountId);
        Assert.Equal(vatFolio, vatDebit.FolioAccountId);
        Assert.Equal(vatFolio, vatCredit.PostAccountId);
        Assert.Equal(vatPost, vatCredit.FolioAccountId);
        Assert.Equal(16m, vatDebit.Amount);
        Assert.Equal(16m, vatCredit.Amount);
        Assert.Equal(116m, await h.Db.GetAmountAsync(transaction));
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task LineItemAccount(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var main = await h.AccountAsync(kind.Main, "Main");
        var badLine = await h.AccountAsync(kind.BadLine, "Bad line");
        var vat = await h.VatAsync(16);

        var ex = await Assert.ThrowsAsync<LineItemAccount>(async () =>
        {
            var transaction = kind.Create(main.Id);
            var lineItem = Harness.LineItem(badLine, 100, 1);
            lineItem.AddVat(vat);
            transaction.AddLineItem(lineItem);
            await h.Db.PostAsync(transaction);
        });

        Assert.Equal(kind.BadLineMessage, ex.Message);
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task MainAccount(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var badMain = await h.AccountAsync(kind.BadMain, "Bad main");
        var line = await h.AccountAsync(kind.Line, "Line");
        var vat = await h.VatAsync(16);

        var ex = await Assert.ThrowsAsync<MainAccount>(async () =>
        {
            var transaction = kind.Create(badMain.Id);
            var lineItem = Harness.LineItem(line, 100, 1);
            if (kind.Vat)
            {
                lineItem.AddVat(vat);
            }

            transaction.AddLineItem(lineItem);
            await h.Db.PostAsync(transaction);
        });

        Assert.Equal(kind.BadMainMessage, ex.Message);
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Find(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(kind.Main);

        var transaction = kind.Create(account.Id);
        h.Db.Transactions.Add(transaction);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Transactions.FirstAsync(t => t.Id == transaction.Id);
        Assert.Equal(transaction.TransactionNo, found.TransactionNo);
    }

    [Fact]
    public async Task ClientReceiptVatCharge()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank);
        var vat = await h.VatAsync(16);

        var ex = await Assert.ThrowsAsync<VatCharge>(async () =>
        {
            var receipt = new ClientReceipt { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "receipt" };
            var lineItem = Harness.LineItem(bank, 100, 1);
            lineItem.AddVat(vat);
            receipt.AddLineItem(lineItem);
            await h.Db.PostAsync(receipt);
        });

        Assert.Equal("Client Receipt LineItems cannot be Charged VAT", ex.Message);
    }
}
