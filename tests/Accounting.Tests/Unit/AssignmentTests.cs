using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/AssignmentTest.php.</summary>
public class AssignmentTests
{
    /// <summary>Saves an assignment of <paramref name="amount"/> of a posted transaction against a cleared one.</summary>
    private static async Task<Assignment> AssignAsync(Harness h, Transaction transaction, Transaction cleared, decimal amount,
        Account? forex = null, long? clearedId = null, string? clearedType = null)
    {
        var assignment = new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = transaction.Id,
            ClearedId = clearedId ?? cleared.Id,
            ClearedType = clearedType ?? ClearableType.Transaction,
            ForexAccountId = forex?.Id,
            Amount = amount,
        };
        h.Db.Assignments.Add(assignment);
        await h.Db.SaveChangesAsync();
        return assignment;
    }

    /// <summary>A posted journal entry on an account, with one line of the amount on a new account.</summary>
    private static async Task<JournalEntry> PostedJournalAsync(Harness h, Account account, decimal amount, bool credited = true,
        Currency? currency = null, ExchangeRate? rate = null)
    {
        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Credited = credited,
            CurrencyId = currency?.Id ?? h.Currency.Id,
            ExchangeRateId = rate?.Id ?? (await h.ExchangeRateAsync(1m)).Id,
        };
        journal.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), amount));
        await h.Db.PostAsync(journal);
        return journal;
    }

    [Fact]
    public async Task AssignmentRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 50, credited: true);
        var cleared = await PostedJournalAsync(h, account, 50, credited: false);

        var assignment = await AssignAsync(h, transaction, cleared, 50);
        var loaded = await h.Db.Assignments
            .Include(a => a.Transaction)
            .FirstAsync(a => a.Id == assignment.Id);
        var clearedLoaded = await h.Db.Transactions.FirstAsync(t => t.Id == cleared.Id);

        Assert.Equal(transaction.TransactionNo, loaded.Transaction!.TransactionNo);
        Assert.Equal(cleared.TransactionNo, clearedLoaded.TransactionNo);
    }

    [Fact]
    public async Task AssignmentEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var transaction = await PostedJournalAsync(h, account, 100, credited: true, currency: currency);
        var cleared = await PostedJournalAsync(h, account, 50, credited: false, currency: currency);
        await AssignAsync(h, transaction, cleared, 50);

        Assert.Single(await h.Db.Assignments.ToListAsync());

        // A user of another entity sees none of this entity's assignments
        var other = await h.Db.Entities.AsNoTracking().FirstAsync();
        await using var stranger = h.ContextFor(other.Id + 1000);
        Assert.Empty(await stranger.Assignments.ToListAsync());
    }

    [Fact]
    public async Task AssignmentAndClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);
        await AssignAsync(h, transaction, cleared, 50);

        Assert.Equal(75m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));

        var cleared2 = await PostedJournalAsync(h, account, 100, credited: false);
        await AssignAsync(h, transaction, cleared2, 15);

        Assert.Equal(60m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));
        Assert.Equal(15m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared2.Id));

        var transaction2 = await PostedJournalAsync(h, account, 40, credited: true);
        await AssignAsync(h, transaction2, cleared, 35);

        Assert.Equal(5m, await h.Db.GetBalanceAsync(transaction2));
        Assert.Equal(85m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));

        var balance = new Balance
        {
            AccountId = account.Id,
            TransactionNo = "JN01/0001",
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            CurrencyId = h.Currency.Id,
            BalanceValue = 80m,
            Reference = "opening",
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();

        await AssignAsync(h, transaction, cleared, 35, clearedId: balance.Id, clearedType: ClearableType.Balance);

        Assert.Equal(25m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(35m, await h.Db.GetClearedAmountAsync(ClearableType.Balance, balance.Id));
    }

    /// <summary>
    /// A foreign balance of 100 EUR, held as 200 reporting at a rate of 2. Its clearable amount is the own-currency 100,
    /// so clearing 150 must be refused. Regression test for the balance amount being read unconverted.
    /// </summary>
    [Fact]
    public async Task ForeignBalanceOverClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (transaction, balance) = await ForeignBalanceAsync(h);

        await Assert.ThrowsAsync<OverClearance>(() => AssignAsync(h, transaction, transaction, 150, clearedId: balance.Id, clearedType: ClearableType.Balance));
    }

    [Fact]
    public async Task ForeignBalanceClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (transaction, balance) = await ForeignBalanceAsync(h);

        await AssignAsync(h, transaction, transaction, 100, clearedId: balance.Id, clearedType: ClearableType.Balance);

        Assert.Equal(50m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(100m, await h.Db.GetClearedAmountAsync(ClearableType.Balance, balance.Id));
    }

    /// <summary>
    /// A posted EUR transaction of 150 and an opening EUR balance of 100 at a rate of 2. The pipeline converts the
    /// balance's value on insert, so it is stored as 200 reporting.
    /// </summary>
    private static async Task<(JournalEntry Transaction, Balance Balance)> ForeignBalanceAsync(Harness h)
    {
        var account = await h.AccountAsync(AccountType.Receivable);
        var foreign = await h.CurrencyAsync("EUR");
        var rate = await h.ExchangeRateAsync(2m, foreign);
        var transaction = await PostedJournalAsync(h, account, 150, credited: true, currency: foreign, rate: rate);
        var balance = new Balance
        {
            AccountId = account.Id,
            TransactionNo = "JN01/0001",
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            ExchangeRateId = rate.Id,
            CurrencyId = foreign.Id,
            BalanceValue = 100m,
            Reference = "opening",
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return (transaction, balance);
    }

    [Fact]
    public async Task RealizedForexGain()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank", currency);

        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(bank, 100));
        await h.Db.PostAsync(receipt);

        var invoice = new ClientInvoice
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id,
            CurrencyId = currency.Id,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 100));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await AssignAsync(h, receipt, invoice, 100, forex);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -1000m }, await h.Db.ClosingBalanceAsync(forex));

        var payable = await h.AccountAsync(AccountType.Payable);
        var currency2 = await h.CurrencyAsync();
        var bank2 = await h.AccountAsync(AccountType.Bank, "Bank 2", currency2);
        var payment = new SupplierPayment
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "payment",
            ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id,
            CurrencyId = currency2.Id,
        };
        payment.AddLineItem(Harness.LineItem(bank2, 50));
        await h.Db.PostAsync(payment);

        var bill = new SupplierBill
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "bill",
            ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id,
            CurrencyId = currency2.Id,
        };
        bill.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.NonCurrentAsset), 100));
        await h.Db.PostAsync(bill);

        var forex2 = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex 2");
        await AssignAsync(h, payment, bill, 50, forex2);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -500m }, await h.Db.ClosingBalanceAsync(forex2));
    }

    [Fact]
    public async Task RealizedForexOnVerySmallRates()
    {
        await using var h = await Harness.CreateAsync(o => o.ForexScale = 10);
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank", currency);

        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(0.0000600m)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(bank, 10000000));
        await h.Db.PostAsync(receipt);

        var invoice = new ClientInvoice
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            ExchangeRateId = (await h.ExchangeRateAsync(0.0000578m)).Id,
            CurrencyId = currency.Id,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 10000000));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await AssignAsync(h, receipt, invoice, 10000000, forex);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22m }, await h.Db.ClosingBalanceAsync(forex));
    }

    [Fact]
    public async Task RealizedForexLoss()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(100m, await h.CurrencyAsync())).Id,
        };
        receipt.CurrencyId = receipt.ExchangeRateId;
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank), 50));
        await h.Db.PostAsync(receipt);

        var invoice = new ClientInvoice
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id,
            CurrencyId = h.Currency.Id,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 100));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await AssignAsync(h, receipt, invoice, 50, forex);
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = 500m }, await h.Db.ClosingBalanceAsync(forex));

        var payable = await h.AccountAsync(AccountType.Payable);
        var currency = await h.CurrencyAsync();
        var payment = new SupplierPayment
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "payment",
            ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id,
            CurrencyId = currency.Id,
        };
        payment.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank", currency), 100));
        await h.Db.PostAsync(payment);

        var bill = new SupplierBill
        {
            AccountId = payable.Id,
            TransactionDate = DateTime.Now,
            Narration = "bill",
            ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id,
            CurrencyId = currency.Id,
        };
        bill.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.NonCurrentAsset), 100));
        await h.Db.PostAsync(bill);

        var forex2 = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex 2");
        await AssignAsync(h, payment, bill, 100, forex2);
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = 1000m }, await h.Db.ClosingBalanceAsync(forex2));
    }

    [Fact]
    public async Task InsufficientBalance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<InsufficientBalance>(() => AssignAsync(h, transaction, cleared, 300));
        Assert.Equal("Journal Entry Transaction does not have sufficient balance to clear 300 of the Journal Entry", ex.Message);
    }

    [Fact]
    public async Task OverClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<OverClearance>(() => AssignAsync(h, transaction, cleared, 125));
        Assert.Equal("Journal Entry Transaction amount remaining to be cleared is less than 125", ex.Message);
    }

    [Fact]
    public async Task SelfClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);

        var ex = await Assert.ThrowsAsync<SelfClearance>(() => AssignAsync(h, transaction, transaction, 125));
        Assert.Equal("Transaction cannot be used to clear itself", ex.Message);
    }

    [Fact]
    public async Task UnassignableTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var invoice = new ClientInvoice { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 125));
        await h.Db.PostAsync(invoice);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<UnassignableTransaction>(() => AssignAsync(h, invoice, cleared, 50));
        Assert.Equal(
            "Client Invoice Transaction cannot have assignments. Assignment Transaction must be one of: "
                + "Client Receipt, Supplier Payment, Credit Note, Debit Note, Journal Entry",
            ex.Message);
    }

    [Fact]
    public async Task UnclearableTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);

        var currency = h.Currency;
        var receipt = new ClientReceipt { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "receipt", CurrencyId = currency.Id };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank"), 100));
        await h.Db.PostAsync(receipt);

        var ex = await Assert.ThrowsAsync<UnclearableTransaction>(() => AssignAsync(h, transaction, receipt, 50));
        Assert.Equal(
            "Client Receipt Transaction cannot be cleared. Transaction to be cleared must be one of: "
                + "Client Invoice, Supplier Bill, Journal Entry",
            ex.Message);
    }

    [Fact]
    public async Task UnpostedAssignment()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", Credited = false };
        transaction.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 125));
        h.Db.Transactions.Add(transaction);
        await h.Db.SaveChangesAsync();
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<UnpostedAssignment>(() => AssignAsync(h, transaction, cleared, 50));
        Assert.Equal("An Unposted Transaction cannot be Assigned or Cleared", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceAccount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);

        var account2 = await h.AccountAsync(AccountType.Receivable, "Other receivable");
        var cleared = new JournalEntry { AccountId = account2.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        cleared.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank"), 100));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<InvalidClearanceAccount>(() => AssignAsync(h, transaction, cleared, 100));
        Assert.Equal("Assignment and Clearance Main Account must be the same", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);

        var currency2 = await h.CurrencyAsync();
        var cleared = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", CurrencyId = currency2.Id };
        cleared.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, "Bank", currency2), 100));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<InvalidClearanceCurrency>(() => AssignAsync(h, transaction, cleared, 100));
        Assert.Equal("Assignment and Clearance Currency must be the same", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<InvalidClearanceEntry>(() => AssignAsync(h, transaction, cleared, 100));
        Assert.Equal("Transaction Entry increases the Main Account outstanding balance instead of reducing it", ex.Message);
    }

    [Fact]
    public async Task AssignmentNegativeAmount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<NegativeAmount>(() => AssignAsync(h, transaction, cleared, -50));
        Assert.Equal("Assignment Amount cannot be negative", ex.Message);
    }

    [Fact]
    public async Task MissingForexAccountNamesTheConfiguredAccountType()
    {
        await using var h = await Harness.CreateAsync(options => options.AccountNames[AccountType.NonOperatingRevenue] = "Forex Revenue");
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var transaction = await PostedJournalAsync(h, account, 125, credited: false, currency: currency);

        var rate = await h.ExchangeRateAsync(10m, currency);
        var cleared = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate.Id };
        cleared.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 50));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<MissingForexAccount>(() => AssignAsync(h, transaction, cleared, 10));
        Assert.StartsWith("A Forex Differences Account of type 'Forex Revenue' is required", ex.Message);
    }

    [Fact]
    public async Task MissingForexAccount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var transaction = await PostedJournalAsync(h, account, 125, credited: false, currency: currency);

        var rate = await h.ExchangeRateAsync(10m, currency);
        var cleared = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate.Id };
        cleared.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 50));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<MissingForexAccount>(() => AssignAsync(h, transaction, cleared, 10));
        Assert.Equal(
            "A Forex Differences Account of type 'Non Operating Revenue' is required for Assignment Transactions with different exchange rates",
            ex.Message);
    }

    [Fact]
    public async Task ClearingAssignedTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);
        await AssignAsync(h, transaction, cleared, 50);

        var transaction2 = await PostedJournalAsync(h, account, 125, credited: true);

        var ex = await Assert.ThrowsAsync<MixedAssignment>(() => AssignAsync(h, transaction2, transaction, 50));
        Assert.Equal("A Transaction that has been Assigned cannot be Cleared", ex.Message);
    }

    [Fact]
    public async Task AssigningClearedTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);
        await AssignAsync(h, transaction, cleared, 50);

        var cleared2 = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<MixedAssignment>(() => AssignAsync(h, cleared, cleared2, 50));
        Assert.Equal("A Transaction that has been Cleared cannot be Assigned", ex.Message);
    }

    [Fact]
    public async Task AssignmentCompoundTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(1m, currency);
        var transaction = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            ExchangeRateId = rate.Id,
            CurrencyId = currency.Id,
            Credited = false,
            Compound = true,
            MainAccountAmount = 125,
        };
        var line = Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 125);
        line.Credited = true;
        transaction.AddLineItem(line);
        await h.Db.PostAsync(transaction);

        var cleared = await PostedJournalAsync(h, account, 100, credited: true, currency: currency, rate: null);

        var ex = await Assert.ThrowsAsync<InvalidTransaction>(() => AssignAsync(h, transaction, cleared, 50));
        Assert.Equal("Compound Journal Entry Transactions can be neither Assigned nor Cleared", ex.Message);
    }

    [Fact]
    public async Task TransactionBulkClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 75, credited: false);
        var cleared2 = await PostedJournalAsync(h, account, 25, credited: false);

        await h.Db.BulkAssignAsync(transaction);

        Assert.Equal(25m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(75m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));
        Assert.Equal(25m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared2.Id));
    }
}
