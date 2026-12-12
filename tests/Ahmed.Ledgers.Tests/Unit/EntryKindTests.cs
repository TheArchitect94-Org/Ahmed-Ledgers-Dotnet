using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntryKindTests
{
    private const string PurchasableMessage =
        "Operating Expense, Direct Expense, Overhead Expense, Other Expense, Non Current Asset, Current Asset, Inventory";

    private sealed record Kind(
        string Prefix,
        bool Credited,
        AccountType Main,
        AccountType Line,
        AccountType BadLine,
        string BadLineMessage,
        AccountType BadMain,
        string BadMainMessage,
        bool Tax,
        Func<long, Entry> Create);

    private static readonly Dictionary<string, Kind> Kinds = new()
    {
        ["CS"] = new("CS", false, AccountType.Bank, AccountType.OperatingRevenue, AccountType.Reconciliation,
            "Cash Sale Line Account must be of type Operating Revenue", AccountType.Reconciliation,
            "Cash Sale Main Account must be of type Bank", true, id => Harness.NewEntry(EntryKind.CashSale, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "sale";
            })),
        ["CN"] = new("CN", true, AccountType.Receivable, AccountType.OperatingRevenue, AccountType.Reconciliation,
            "Credit Note Line Account must be of type Operating Revenue", AccountType.Reconciliation,
            "Credit Note Main Account must be of type Receivable", true, id => Harness.NewEntry(EntryKind.CreditNote, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "note";
            })),
        ["DN"] = new("DN", false, AccountType.Payable, AccountType.DirectExpense, AccountType.Reconciliation,
            "Debit Note Line Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Debit Note Main Account must be of type Payable", true, id => Harness.NewEntry(EntryKind.DebitNote, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "note";
            })),
        ["CP"] = new("CP", true, AccountType.Bank, AccountType.OperatingExpense, AccountType.Reconciliation,
            "Cash Purchase Line Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Cash Purchase Main Account must be of type Bank", true, id => Harness.NewEntry(EntryKind.CashPurchase, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "purchase";
            })),
        ["BL"] = new("BL", true, AccountType.Payable, AccountType.DirectExpense, AccountType.Reconciliation,
            "Supplier Bill Line Account must be of type " + PurchasableMessage, AccountType.Reconciliation,
            "Supplier Bill Main Account must be of type Payable", true, id => Harness.NewEntry(EntryKind.Bill, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "bill";
            })),
        ["RC"] = new("RC", true, AccountType.Receivable, AccountType.Bank, AccountType.Reconciliation,
            "Client Receipt Line Account must be of type Bank", AccountType.Reconciliation,
            "Client Receipt Main Account must be of type Receivable", false, id => Harness.NewEntry(EntryKind.Receipt, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "receipt";
            })),
        ["PY"] = new("PY", false, AccountType.Payable, AccountType.Bank, AccountType.Reconciliation,
            "Supplier Payment Line Account must be of type Bank", AccountType.Reconciliation,
            "Supplier Payment Main Account must be of type Payable", false, id => Harness.NewEntry(EntryKind.Payment, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "payment";
            })),
        ["CE"] = new("CE", false, AccountType.Bank, AccountType.Bank, AccountType.Reconciliation,
            "Contra Entry Line Account must be of type Bank", AccountType.Reconciliation,
            "Contra Entry Main Account must be of type Bank", false, id => Harness.NewEntry(EntryKind.Contra, e =>
            {
                e.AccountId = id;
                e.EntryDate = DateTime.Now;
                e.Narration = "contra";
            })),
    };

    public static TheoryData<string> Codes => new("CS", "CN", "DN", "CP", "BL", "RC", "PY", "CE");

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Create(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(kind.Main);

        var entry = kind.Create(account.Id);
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();

        Assert.Equal(account.Id, entry.AccountId);
        Assert.Equal($"{kind.Prefix}0{h.Period.PeriodCount}/0001", entry.Number);
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task Post(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var main = await h.AccountAsync(kind.Main, "Main");
        var line = await h.AccountAsync(kind.Line, "Line");

        var entry = kind.Create(main.Id);
        var entryLine = Harness.Line(line, 100, 1);
        Tax? tax = null;
        if (kind.Tax)
        {
            tax = await h.TaxAsync(16);
            entryLine.AddTax(tax);
        }

        entry.AddLine(entryLine);
        await h.Db.PostAsync(entry);

        var postings = await h.Db.Postings.Where(l => l.EntryId == entry.Id).OrderBy(l => l.Id).ToListAsync();
        var debits = postings.Where(l => l.Side == Side.Debit).ToList();
        var credits = postings.Where(l => l.Side == Side.Credit).ToList();

        // The main account is on the debit side unless the type is credited, and the line account on the other
        var (debitPost, debitCounter) = kind.Credited ? (line.Id, main.Id) : (main.Id, line.Id);
        var debit = debits[0];
        var credit = credits[0];
        Assert.Equal(debitPost, debit.PostAccountId);
        Assert.Equal(debitCounter, debit.CounterAccountId);
        Assert.Equal(debitCounter, credit.PostAccountId);
        Assert.Equal(debitPost, credit.CounterAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);

        if (tax is null)
        {
            Assert.Equal(2, postings.Count);
            Assert.Equal(100m, await h.Db.GetAmountAsync(entry));
            return;
        }

        var (taxPost, taxCounter) = kind.Credited ? (tax.AccountId!.Value, main.Id) : (main.Id, tax.AccountId!.Value);
        var taxDebit = debits[1];
        var taxCredit = credits[1];
        Assert.Equal(taxPost, taxDebit.PostAccountId);
        Assert.Equal(taxCounter, taxDebit.CounterAccountId);
        Assert.Equal(taxCounter, taxCredit.PostAccountId);
        Assert.Equal(taxPost, taxCredit.CounterAccountId);
        Assert.Equal(16m, taxDebit.Amount);
        Assert.Equal(16m, taxCredit.Amount);
        Assert.Equal(116m, await h.Db.GetAmountAsync(entry));
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public async Task LineAccount(string code)
    {
        var kind = Kinds[code];
        await using var h = await Harness.CreateAsync();
        var main = await h.AccountAsync(kind.Main, "Main");
        var badLine = await h.AccountAsync(kind.BadLine, "Bad line");
        var tax = await h.TaxAsync(16);

        var ex = await Assert.ThrowsAsync<LineAccount>(async () =>
        {
            var entry = kind.Create(main.Id);
            var entryLine = Harness.Line(badLine, 100, 1);
            entryLine.AddTax(tax);
            entry.AddLine(entryLine);
            await h.Db.PostAsync(entry);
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
        var tax = await h.TaxAsync(16);

        var ex = await Assert.ThrowsAsync<MainAccount>(async () =>
        {
            var entry = kind.Create(badMain.Id);
            var entryLine = Harness.Line(line, 100, 1);
            if (kind.Tax)
            {
                entryLine.AddTax(tax);
            }

            entry.AddLine(entryLine);
            await h.Db.PostAsync(entry);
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

        var entry = kind.Create(account.Id);
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Entries.FirstAsync(t => t.Id == entry.Id);
        Assert.Equal(entry.Number, found.Number);
    }

    [Fact]
    public async Task SalesReceiptTaxCharge()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank);
        var tax = await h.TaxAsync(16);

        var ex = await Assert.ThrowsAsync<TaxCharge>(async () =>
        {
            var receipt = Harness.NewEntry(EntryKind.Receipt);
            receipt.AccountId = account.Id;
            receipt.EntryDate = DateTime.Now;
            receipt.Narration = "receipt";
            var entryLine = Harness.Line(bank, 100, 1);
            entryLine.AddTax(tax);
            receipt.AddLine(entryLine);
            await h.Db.PostAsync(receipt);
        });

        Assert.Equal("Client Receipt Lines cannot be Charged Tax", ex.Message);
    }
}
