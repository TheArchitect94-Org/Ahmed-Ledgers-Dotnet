using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class AccountStatementTests
{
    private static async Task OpeningAsync(Harness h, Account account, Side type, decimal value, Currency? currency = null, decimal rate = 1m)
    {
        var balanceCurrency = currency ?? h.Currency;
        var exchangeRate = await h.ExchangeRateAsync(rate, balanceCurrency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = balanceCurrency.Id,
            ExchangeRateId = exchangeRate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = type,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task<EntryLine> LineAsync(Harness h, AccountType type, decimal amount, bool tax = false, Currency? currency = null)
    {
        var line = Harness.Line(await h.AccountAsync(type, currency: currency), amount);
        if (tax)
        {
            line.AddTax(await h.TaxAsync(16));
        }

        return line;
    }

    private static async Task<Entry> InvoiceAsync(Harness h, Account account, EntryLine line)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.AddLine(line);
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    private static async Task<Entry> CreditNoteAsync(Harness h, Account account, EntryLine line)
    {
        var note = Harness.NewEntry(EntryKind.CreditNote);
        note.AccountId = account.Id;
        note.EntryDate = DateTime.Now;
        note.Narration = "credit note";
        note.AddLine(line);
        await h.Db.PostAsync(note);
        return note;
    }

    private static async Task<Entry> BillAsync(Harness h, Account account, EntryLine line)
    {
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = account.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.AddLine(line);
        await h.Db.PostAsync(bill);
        return bill;
    }

    private static async Task<Entry> DebitNoteAsync(Harness h, Account account, EntryLine line)
    {
        var note = Harness.NewEntry(EntryKind.DebitNote);
        note.AccountId = account.Id;
        note.EntryDate = DateTime.Now;
        note.Narration = "debit note";
        note.AddLine(line);
        await h.Db.PostAsync(note);
        return note;
    }

    private static async Task<T> PostAsync<T>(Harness h, T entry, EntryLine line) where T : Entry
    {
        entry.EntryDate = DateTime.Now;
        entry.Narration = "entry";
        entry.AddLine(line);
        await h.Db.PostAsync(entry);
        return entry;
    }

    [Fact]
    public async Task AccountStatementMissingAccount()
    {
        await using var h = await Harness.CreateAsync();

        var error = Assert.Throws<MissingAccount>(() => new AccountStatement(h.Db, null));
        Assert.Equal("Account Statement Entries require an Account", error.Message);
    }

    [Fact]
    public async Task BankAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, Side.Debit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, Side.Credit, 40m);
        }

        // Cash sale of 100 with 16% tax into the bank
        var cashSale = Harness.NewEntry(EntryKind.CashSale);
        cashSale.AccountId = account.Id;
        cashSale.EntryDate = DateTime.Now;
        cashSale.Narration = "cash sale";
        cashSale.AddLine(await LineAsync(h, AccountType.OperatingRevenue, 100m, tax: true));
        await h.Db.PostAsync(cashSale);

        // Contra entries: 50 out of the bank, then 50 into it
        var bank = await h.AccountAsync(AccountType.Bank);
        var creditContra = await PostAsync(h, Harness.NewEntry(EntryKind.Contra, e =>
        {
            e.AccountId = bank.Id;
            e.EntryDate = DateTime.Now;
        }), Harness.Line(account, 50m));

        var debitContra = await PostAsync(h, Harness.NewEntry(EntryKind.Contra, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(await h.AccountAsync(AccountType.Bank), 50m));

        // Client receipt of 100 into the bank, cash purchase of 75 with tax out of it
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var receipt = await PostAsync(h, Harness.NewEntry(EntryKind.Receipt, e =>
        {
            e.AccountId = receivable.Id;
            e.EntryDate = DateTime.Now;
        }), Harness.Line(account, 100m));

        var purchase = await PostAsync(h, Harness.NewEntry(EntryKind.CashPurchase, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            await LineAsync(h, AccountType.OtherExpense, 75m, tax: true));

        // Supplier payment of 50 out of the bank, and journals of 50 each way
        var payable = await h.AccountAsync(AccountType.Payable);
        var payment = await PostAsync(h, Harness.NewEntry(EntryKind.Payment, e =>
        {
            e.AccountId = payable.Id;
            e.EntryDate = DateTime.Now;
        }), Harness.Line(account, 50m));

        var creditJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var otherExpense = await h.AccountAsync(AccountType.OtherExpense);
        var debitJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = otherExpense.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetEntriesAsync();

        Assert.Equal(70m, statement.OpeningBalance);
        Assert.Equal(8, statement.Entries.Count);

        AssertLine(statement.Entries[0], cashSale, debit: 116m, balance: 186m);
        AssertLine(statement.Entries[1], creditContra, credit: 50m, balance: 136m);
        AssertLine(statement.Entries[2], debitContra, debit: 50m, balance: 186m);
        AssertLine(statement.Entries[3], receipt, debit: 100m, balance: 286m);
        AssertLine(statement.Entries[4], purchase, credit: 87m, balance: 199m);
        AssertLine(statement.Entries[5], payment, credit: 50m, balance: 149m);
        AssertLine(statement.Entries[6], creditJournal, credit: 50m, balance: 99m);
        AssertLine(statement.Entries[7], debitJournal, debit: 50m, balance: 149m);
        Assert.Equal(149m, statement.ClosingBalance);
    }

    [Fact]
    public async Task ClientAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, Side.Debit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, Side.Credit, 40m);
        }

        var invoice = await InvoiceAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 100m, tax: true));
        var creditNote = await CreditNoteAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 50m, tax: true));

        // A receipt in another currency at rate 1, into a bank account in that currency
        var currency = await h.CurrencyAsync();
        var receiptRate = await h.ExchangeRateAsync(1m, currency);
        var receipt = await PostAsync(h, Harness.NewEntry(EntryKind.Receipt, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
            e.CurrencyId = currency.Id;
            e.ExchangeRateId = receiptRate.Id;
        }), Harness.Line(await h.AccountAsync(AccountType.Bank, currency: currency), 100m));

        var creditJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var otherExpense = await h.AccountAsync(AccountType.OtherExpense);
        var debitJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = otherExpense.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetEntriesAsync();

        Assert.Equal(70m, statement.OpeningBalance);
        Assert.Equal(5, statement.Entries.Count);
        AssertLine(statement.Entries[0], invoice, debit: 116m, balance: 186m);
        AssertLine(statement.Entries[1], creditNote, credit: 58m, balance: 128m);
        AssertLine(statement.Entries[2], receipt, credit: 100m, balance: 28m);
        AssertLine(statement.Entries[3], creditJournal, credit: 50m, balance: -22m);
        AssertLine(statement.Entries[4], debitJournal, debit: 50m, balance: 28m);
        Assert.Equal(28m, statement.ClosingBalance);
    }

    [Fact]
    public async Task SupplierAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Payable);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, Side.Credit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, Side.Debit, 40m);
        }

        var bill = await BillAsync(h, account, await LineAsync(h, AccountType.OperatingExpense, 100m, tax: true));
        var debitNote = await DebitNoteAsync(h, account, await LineAsync(h, AccountType.OverheadExpense, 50m, tax: true));

        // A payment in another currency at rate 1, out of a bank account in that currency
        var currency = await h.CurrencyAsync();
        var paymentRate = await h.ExchangeRateAsync(1m, currency);
        var payment = await PostAsync(h, Harness.NewEntry(EntryKind.Payment, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
            e.CurrencyId = currency.Id;
            e.ExchangeRateId = paymentRate.Id;
        }), Harness.Line(await h.AccountAsync(AccountType.Bank, currency: currency), 100m));

        var creditJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var otherExpense = await h.AccountAsync(AccountType.OtherExpense);
        var debitJournal = await PostAsync(h, Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = otherExpense.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetEntriesAsync();

        Assert.Equal(-70m, statement.OpeningBalance);
        Assert.Equal(5, statement.Entries.Count);
        AssertLine(statement.Entries[0], bill, credit: 116m, balance: -186m);
        AssertLine(statement.Entries[1], debitNote, debit: 58m, balance: -128m);
        AssertLine(statement.Entries[2], payment, debit: 100m, balance: -28m);
        AssertLine(statement.Entries[3], creditJournal, credit: 50m, balance: -78m);
        AssertLine(statement.Entries[4], debitJournal, debit: 50m, balance: -28m);
        Assert.Equal(-28m, statement.ClosingBalance);
    }

    [Fact]
    public async Task AccountStatementCurrencyFilters()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        // A foreign currency at 105 to the reporting currency
        var foreign = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(105m, foreign);

        // Reporting currency balances: 50 debit and 40 credit. Foreign balances: 40 debit and 50 credit, in the foreign currency
        await OpeningAsync(h, account, Side.Debit, 50m);
        await OpeningAsync(h, account, Side.Credit, 40m);
        await OpeningAsync(h, account, Side.Debit, 40m, foreign, 105m);
        await OpeningAsync(h, account, Side.Credit, 50m, foreign, 105m);

        var invoice1 = await InvoiceAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 100m, tax: true));

        var invoice2Line = await LineAsync(h, AccountType.OperatingRevenue, 100m, tax: true);
        var invoice2 = Harness.NewEntry(EntryKind.Invoice);
        invoice2.AccountId = account.Id;
        invoice2.EntryDate = DateTime.Now;
        invoice2.Narration = "foreign invoice";
        invoice2.CurrencyId = foreign.Id;
        invoice2.ExchangeRateId = rate.Id;
        invoice2.AddLine(invoice2Line);
        await h.Db.PostAsync(invoice2);

        var receipt1 = await PostAsync(h, Harness.NewEntry(EntryKind.Receipt, e =>
        {
            e.AccountId = account.Id;
            e.EntryDate = DateTime.Now;
        }),
            Harness.Line(await h.AccountAsync(AccountType.Bank), 100m));

        var receipt2 = Harness.NewEntry(EntryKind.Receipt);
        receipt2.AccountId = account.Id;
        receipt2.EntryDate = DateTime.Now;
        receipt2.Narration = "foreign receipt";
        receipt2.CurrencyId = foreign.Id;
        receipt2.ExchangeRateId = rate.Id;
        receipt2.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, currency: foreign), 100m));
        await h.Db.PostAsync(receipt2);

        // All currencies
        var all = new AccountStatement(h.Db, account);
        await all.GetEntriesAsync();
        Assert.Equal(-1040m, all.OpeningBalance);
        Assert.Equal(4, all.Entries.Count);
        AssertLine(all.Entries[0], invoice1, debit: 116m, balance: -924m);
        AssertLine(all.Entries[1], invoice2, debit: 116m * 105m, balance: 11256m);
        AssertLine(all.Entries[2], receipt1, credit: 100m, balance: 11156m);
        AssertLine(all.Entries[3], receipt2, credit: 100m * 105m, balance: 656m);
        Assert.Equal(656m, all.ClosingBalance);

        // Reporting currency only
        var reporting = new AccountStatement(h.Db, account, h.Currency.Id);
        await reporting.GetEntriesAsync();
        Assert.Equal(10m, reporting.OpeningBalance);
        Assert.Equal(2, reporting.Entries.Count);
        AssertLine(reporting.Entries[0], invoice1, debit: 116m, balance: 126m);
        AssertLine(reporting.Entries[1], receipt1, credit: 100m, balance: 26m);
        Assert.Equal(26m, reporting.ClosingBalance);

        // Foreign currency only, in its own units
        var inForeign = new AccountStatement(h.Db, account, foreign.Id);
        await inForeign.GetEntriesAsync();
        Assert.Equal(-10m, inForeign.OpeningBalance);
        Assert.Equal(2, inForeign.Entries.Count);
        AssertLine(inForeign.Entries[0], invoice2, debit: 116m, balance: 106m);
        AssertLine(inForeign.Entries[1], receipt2, credit: 100m, balance: 6m);
        Assert.Equal(6m, inForeign.ClosingBalance);
    }

    private static void AssertLine(StatementLine line, Entry entry, decimal balance, decimal debit = 0m, decimal credit = 0m)
    {
        Assert.Equal(entry.Id, line.Entry.Id);
        Assert.Equal(debit, line.Debit);
        Assert.Equal(credit, line.Credit);
        Assert.Equal(balance, line.Balance);
    }
}
