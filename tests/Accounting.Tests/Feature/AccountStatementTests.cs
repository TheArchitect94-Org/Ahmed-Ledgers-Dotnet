using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/AccountStatementTest.php. The upstream "date" attributes are not transaction dates (the
/// upstream model ignores them), so these transactions are dated now, as they are upstream.
/// </summary>
public class AccountStatementTests
{
    /// <summary>An opening balance of an account in the current reporting period, in a currency at a rate.</summary>
    private static async Task OpeningAsync(Harness h, Account account, EntryType type, decimal value, Currency? currency = null, decimal rate = 1m)
    {
        var balanceCurrency = currency ?? h.Currency;
        var exchangeRate = await h.ExchangeRateAsync(rate, balanceCurrency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = balanceCurrency.Id,
            ExchangeRateId = exchangeRate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = type,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A line item on a new account of the type, with 16% VAT when asked.</summary>
    private static async Task<LineItem> LineAsync(Harness h, AccountType type, decimal amount, bool vat = false, Currency? currency = null)
    {
        var line = Harness.LineItem(await h.AccountAsync(type, currency: currency), amount);
        if (vat)
        {
            line.AddVat(await h.VatAsync(16));
        }

        return line;
    }

    private static async Task<ClientInvoice> InvoiceAsync(Harness h, Account account, LineItem line)
    {
        var invoice = new ClientInvoice { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        invoice.AddLineItem(line);
        await h.Db.PostAsync(invoice);
        return invoice;
    }

    private static async Task<CreditNote> CreditNoteAsync(Harness h, Account account, LineItem line)
    {
        var note = new CreditNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "credit note" };
        note.AddLineItem(line);
        await h.Db.PostAsync(note);
        return note;
    }

    private static async Task<SupplierBill> BillAsync(Harness h, Account account, LineItem line)
    {
        var bill = new SupplierBill { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "bill" };
        bill.AddLineItem(line);
        await h.Db.PostAsync(bill);
        return bill;
    }

    private static async Task<DebitNote> DebitNoteAsync(Harness h, Account account, LineItem line)
    {
        var note = new DebitNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "debit note" };
        note.AddLineItem(line);
        await h.Db.PostAsync(note);
        return note;
    }

    private static async Task<T> PostAsync<T>(Harness h, T transaction, LineItem line) where T : Transaction
    {
        transaction.TransactionDate = DateTime.Now;
        transaction.Narration = "transaction";
        transaction.AddLineItem(line);
        await h.Db.PostAsync(transaction);
        return transaction;
    }

    [Fact]
    public async Task AccountStatementMissingAccount()
    {
        await using var h = await Harness.CreateAsync();

        var error = Assert.Throws<MissingAccount>(() => new AccountStatement(h.Db, null));
        Assert.Equal("Account Statement Transactions require an Account", error.Message);
    }

    [Fact]
    public async Task BankAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, EntryType.Debit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, EntryType.Credit, 40m);
        }

        // Cash sale of 100 with 16% VAT into the bank
        var cashSale = new CashSale { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "cash sale" };
        cashSale.AddLineItem(await LineAsync(h, AccountType.OperatingRevenue, 100m, vat: true));
        await h.Db.PostAsync(cashSale);

        // Contra entries: 50 out of the bank, then 50 into it
        var creditContra = await PostAsync(h, new ContraEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Bank)).Id,
            TransactionDate = DateTime.Now,
        }, Harness.LineItem(account, 50m));

        var debitContra = await PostAsync(h, new ContraEntry { AccountId = account.Id, TransactionDate = DateTime.Now },
            Harness.LineItem(await h.AccountAsync(AccountType.Bank), 50m));

        // Client receipt of 100 into the bank, cash purchase of 75 with VAT out of it
        var receipt = await PostAsync(h, new ClientReceipt
        {
            AccountId = (await h.AccountAsync(AccountType.Receivable)).Id,
            TransactionDate = DateTime.Now,
        }, Harness.LineItem(account, 100m));

        var purchase = await PostAsync(h, new CashPurchase { AccountId = account.Id, TransactionDate = DateTime.Now },
            await LineAsync(h, AccountType.OtherExpense, 75m, vat: true));

        // Supplier payment of 50 out of the bank, and journals of 50 each way
        var payment = await PostAsync(h, new SupplierPayment
        {
            AccountId = (await h.AccountAsync(AccountType.Payable)).Id,
            TransactionDate = DateTime.Now,
        }, Harness.LineItem(account, 50m));

        var creditJournal = await PostAsync(h, new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now },
            Harness.LineItem(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var debitJournal = await PostAsync(h, new JournalEntry { AccountId = (await h.AccountAsync(AccountType.OtherExpense)).Id, TransactionDate = DateTime.Now },
            Harness.LineItem(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetTransactionsAsync();

        Assert.Equal(70m, statement.OpeningBalance);
        Assert.Equal(8, statement.Transactions.Count);

        AssertLine(statement.Transactions[0], cashSale, debit: 116m, balance: 186m);
        AssertLine(statement.Transactions[1], creditContra, credit: 50m, balance: 136m);
        AssertLine(statement.Transactions[2], debitContra, debit: 50m, balance: 186m);
        AssertLine(statement.Transactions[3], receipt, debit: 100m, balance: 286m);
        AssertLine(statement.Transactions[4], purchase, credit: 87m, balance: 199m);
        AssertLine(statement.Transactions[5], payment, credit: 50m, balance: 149m);
        AssertLine(statement.Transactions[6], creditJournal, credit: 50m, balance: 99m);
        AssertLine(statement.Transactions[7], debitJournal, debit: 50m, balance: 149m);
        Assert.Equal(149m, statement.ClosingBalance);
    }

    [Fact]
    public async Task ClientAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, EntryType.Debit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, EntryType.Credit, 40m);
        }

        var invoice = await InvoiceAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 100m, vat: true));
        var creditNote = await CreditNoteAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 50m, vat: true));

        // A receipt in another currency at rate 1, into a bank account in that currency
        var currency = await h.CurrencyAsync();
        var receiptRate = await h.ExchangeRateAsync(1m, currency);
        var receipt = await PostAsync(h, new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            CurrencyId = currency.Id,
            ExchangeRateId = receiptRate.Id,
        }, Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: currency), 100m));

        var creditJournal = await PostAsync(h, new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now },
            Harness.LineItem(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var debitJournal = await PostAsync(h, new JournalEntry { AccountId = (await h.AccountAsync(AccountType.OtherExpense)).Id, TransactionDate = DateTime.Now },
            Harness.LineItem(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetTransactionsAsync();

        Assert.Equal(70m, statement.OpeningBalance);
        Assert.Equal(5, statement.Transactions.Count);
        AssertLine(statement.Transactions[0], invoice, debit: 116m, balance: 186m);
        AssertLine(statement.Transactions[1], creditNote, credit: 58m, balance: 128m);
        AssertLine(statement.Transactions[2], receipt, credit: 100m, balance: 28m);
        AssertLine(statement.Transactions[3], creditJournal, credit: 50m, balance: -22m);
        AssertLine(statement.Transactions[4], debitJournal, debit: 50m, balance: 28m);
        Assert.Equal(28m, statement.ClosingBalance);
    }

    [Fact]
    public async Task SupplierAccountAccountStatement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Payable);

        for (var i = 0; i < 3; i++)
        {
            await OpeningAsync(h, account, EntryType.Credit, 50m);
        }

        for (var i = 0; i < 2; i++)
        {
            await OpeningAsync(h, account, EntryType.Debit, 40m);
        }

        var bill = await BillAsync(h, account, await LineAsync(h, AccountType.OperatingExpense, 100m, vat: true));
        var debitNote = await DebitNoteAsync(h, account, await LineAsync(h, AccountType.OverheadExpense, 50m, vat: true));

        // A payment in another currency at rate 1, out of a bank account in that currency
        var currency = await h.CurrencyAsync();
        var paymentRate = await h.ExchangeRateAsync(1m, currency);
        var payment = await PostAsync(h, new SupplierPayment
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            CurrencyId = currency.Id,
            ExchangeRateId = paymentRate.Id,
        }, Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: currency), 100m));

        var creditJournal = await PostAsync(h, new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now },
            Harness.LineItem(await h.AccountAsync(AccountType.OtherExpense), 50m));

        var debitJournal = await PostAsync(h, new JournalEntry { AccountId = (await h.AccountAsync(AccountType.OtherExpense)).Id, TransactionDate = DateTime.Now },
            Harness.LineItem(account, 50m));

        var statement = new AccountStatement(h.Db, account);
        await statement.GetTransactionsAsync();

        Assert.Equal(-70m, statement.OpeningBalance);
        Assert.Equal(5, statement.Transactions.Count);
        AssertLine(statement.Transactions[0], bill, credit: 116m, balance: -186m);
        AssertLine(statement.Transactions[1], debitNote, debit: 58m, balance: -128m);
        AssertLine(statement.Transactions[2], payment, debit: 100m, balance: -28m);
        AssertLine(statement.Transactions[3], creditJournal, credit: 50m, balance: -78m);
        AssertLine(statement.Transactions[4], debitJournal, debit: 50m, balance: -28m);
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
        await OpeningAsync(h, account, EntryType.Debit, 50m);
        await OpeningAsync(h, account, EntryType.Credit, 40m);
        await OpeningAsync(h, account, EntryType.Debit, 40m, foreign, 105m);
        await OpeningAsync(h, account, EntryType.Credit, 50m, foreign, 105m);

        var invoice1 = await InvoiceAsync(h, account, await LineAsync(h, AccountType.OperatingRevenue, 100m, vat: true));

        var invoice2Line = await LineAsync(h, AccountType.OperatingRevenue, 100m, vat: true);
        var invoice2 = new ClientInvoice
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "foreign invoice",
            CurrencyId = foreign.Id,
            ExchangeRateId = rate.Id,
        };
        invoice2.AddLineItem(invoice2Line);
        await h.Db.PostAsync(invoice2);

        var receipt1 = await PostAsync(h, new ClientReceipt { AccountId = account.Id, TransactionDate = DateTime.Now },
            Harness.LineItem(await h.AccountAsync(AccountType.Bank), 100m));

        var receipt2 = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "foreign receipt",
            CurrencyId = foreign.Id,
            ExchangeRateId = rate.Id,
        };
        receipt2.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: foreign), 100m));
        await h.Db.PostAsync(receipt2);

        // All currencies
        var all = new AccountStatement(h.Db, account);
        await all.GetTransactionsAsync();
        Assert.Equal(-1040m, all.OpeningBalance);
        Assert.Equal(4, all.Transactions.Count);
        AssertLine(all.Transactions[0], invoice1, debit: 116m, balance: -924m);
        AssertLine(all.Transactions[1], invoice2, debit: 116m * 105m, balance: 11256m);
        AssertLine(all.Transactions[2], receipt1, credit: 100m, balance: 11156m);
        AssertLine(all.Transactions[3], receipt2, credit: 100m * 105m, balance: 656m);
        Assert.Equal(656m, all.ClosingBalance);

        // Reporting currency only
        var reporting = new AccountStatement(h.Db, account, h.Currency.Id);
        await reporting.GetTransactionsAsync();
        Assert.Equal(10m, reporting.OpeningBalance);
        Assert.Equal(2, reporting.Transactions.Count);
        AssertLine(reporting.Transactions[0], invoice1, debit: 116m, balance: 126m);
        AssertLine(reporting.Transactions[1], receipt1, credit: 100m, balance: 26m);
        Assert.Equal(26m, reporting.ClosingBalance);

        // Foreign currency only, in its own units
        var inForeign = new AccountStatement(h.Db, account, foreign.Id);
        await inForeign.GetTransactionsAsync();
        Assert.Equal(-10m, inForeign.OpeningBalance);
        Assert.Equal(2, inForeign.Transactions.Count);
        AssertLine(inForeign.Transactions[0], invoice2, debit: 116m, balance: 106m);
        AssertLine(inForeign.Transactions[1], receipt2, credit: 100m, balance: 6m);
        Assert.Equal(6m, inForeign.ClosingBalance);
    }

    /// <summary>Checks a statement line: its transaction, its debit or credit, and its running balance.</summary>
    private static void AssertLine(StatementLine line, Transaction transaction, decimal balance, decimal debit = 0m, decimal credit = 0m)
    {
        Assert.Equal(transaction.Id, line.Transaction.Id);
        Assert.Equal(debit, line.Debit);
        Assert.Equal(credit, line.Credit);
        Assert.Equal(balance, line.Balance);
    }
}
