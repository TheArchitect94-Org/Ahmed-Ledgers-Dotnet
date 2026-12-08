using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/AccountScheduleTest.php. The upstream "date" attributes are not transaction dates (the
/// upstream model ignores them), so the transactions here are dated now, as they are upstream. The upstream opening
/// balances are dated <c>subYears(1.5)</c>, but the upstream ages (totals of 365 for one balance a year old) only add up if
/// that is one year, so the balances here are dated a year back.
/// </summary>
public class AccountScheduleTests
{
    /// <summary>The days from a year back to now: 366 when the year back contains 29 February, otherwise 365.</summary>
    /// <summary>Days in the year to now. One reading of the clock, so two calls cannot differ by a tick and truncate to one day less.</summary>
    private static int YearDays()
    {
        var now = DateTime.Now;
        return (int)(now - now.AddYears(-1)).TotalDays;
    }

    /// <summary>An opening balance in the current reporting period, a year back, in a currency at a rate.</summary>
    private static async Task<Balance> OpeningAsync(Harness h, Account account, EntryType type, decimal value, Currency? currency = null,
        decimal rate = 1m)
    {
        var balanceCurrency = currency ?? h.Currency;
        var exchangeRate = await h.ExchangeRateAsync(rate, balanceCurrency);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = balanceCurrency.Id,
            ExchangeRateId = exchangeRate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = type,
            BalanceValue = value,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    /// <summary>A line item on a new account of the reporting currency of the type, with 16% VAT when asked.</summary>
    private static async Task<LineItem> LineAsync(Harness h, AccountType type, decimal amount, bool vat = false)
    {
        var line = Harness.LineItem(await h.AccountAsync(type), amount);
        if (vat)
        {
            line.AddVat(await h.VatAsync(16));
        }

        return line;
    }

    /// <summary>A transaction's clearance of a transaction or balance, dated now (the assignment date is set when saved).</summary>
    private static async Task AssignAsync(Harness h, Transaction by, long clearedId, string clearedType, decimal amount)
    {
        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            TransactionId = by.Id,
            ClearedId = clearedId,
            ClearedType = clearedType,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A transaction in a currency at a rate, with its line item.</summary>
    private static async Task PostInCurrencyAsync(Harness h, Transaction transaction, LineItem line, Currency currency, ExchangeRate rate)
    {
        transaction.TransactionDate = DateTime.Now;
        transaction.CurrencyId = currency.Id;
        transaction.ExchangeRateId = rate.Id;
        transaction.AddLineItem(line);
        await h.Db.PostAsync(transaction);
    }

    [Fact]
    public async Task AccountScheduleMissingAccount()
    {
        await using var h = await Harness.CreateAsync();

        // The upstream check that the account is given is the argument's non-null check here
        Assert.Throws<ArgumentNullException>(() => new AccountSchedule(h.Db, null!));
    }

    [Fact]
    public async Task AccountScheduleInvalidAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);

        var error = Assert.Throws<InvalidAccountTypes>(() => new AccountSchedule(h.Db, bank));
        Assert.Equal("Schedule Account Type must be one of: Receivable, Payable", error.Message);
    }

    [Fact]
    public async Task ClientAccountScheduleTest()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(1m, currency);
        var account = await h.AccountAsync(AccountType.Receivable, currency: currency);

        var balance = await OpeningAsync(h, account, EntryType.Debit, 50m, currency);

        // A receipt of 100 in the currency, clearing 15 of the opening balance
        var receipt = new ClientReceipt { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "receipt" };
        await PostInCurrencyAsync(h, receipt, Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: currency), 100m), currency, rate);
        await AssignAsync(h, receipt, balance.Id, ClearableType.Balance, 15m);

        // An invoice of 100 with VAT, cleared 50 by a credit note of 50 with VAT
        var invoice = new ClientInvoice { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        await PostInCurrencyAsync(h, invoice, await LineAsync(h, AccountType.OperatingRevenue, 100m, vat: true), currency, rate);

        var creditNote = new CreditNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "credit note" };
        await PostInCurrencyAsync(h, creditNote, await LineAsync(h, AccountType.OperatingRevenue, 50m, vat: true), currency, rate);
        await AssignAsync(h, creditNote, invoice.Id, ClearableType.Transaction, 50m);

        // A journal debiting the account 75, cleared 30 by a credit journal of 30 (a credit journal is not part of the schedule)
        var debitJournal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "debit journal", Credited = false };
        await PostInCurrencyAsync(h, debitJournal, await LineAsync(h, AccountType.OtherExpense, 75m), currency, rate);

        var creditJournal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "credit journal" };
        await PostInCurrencyAsync(h, creditJournal, await LineAsync(h, AccountType.OtherExpense, 30m), currency, rate);
        await AssignAsync(h, creditJournal, debitJournal.Id, ClearableType.Transaction, 30m);

        var schedule = new AccountSchedule(h.Db, account, currency.Id);
        await schedule.GetTransactionsAsync();

        Assert.Equal(3, schedule.Transactions.Count);
        AssertLine(schedule.Transactions[0], balance.Id, isBalance: true, "Journal Entry", originalAmount: 50m, cleared: 15m, uncleared: 35m);
        AssertLine(schedule.Transactions[1], invoice.Id, false, "Client Invoice", 116m, 50m, 66m);
        AssertLine(schedule.Transactions[2], debitJournal.Id, false, "Journal Entry", 75m, 30m, 45m);

        Assert.Equal(241m, schedule.OriginalAmount);
        Assert.Equal(95m, schedule.AmountCleared);
        Assert.Equal(146m, schedule.UnclearedAmount);
        Assert.Equal(YearDays(), schedule.TotalAge);
        Assert.Equal(122m, schedule.AverageAge);
    }

    [Fact]
    public async Task SupplierAccountAccountSchedule()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(1m, currency);
        var account = await h.AccountAsync(AccountType.Payable, currency: currency);

        var balance = await OpeningAsync(h, account, EntryType.Credit, 60m, currency);

        // A payment of 100 in the currency, clearing 24 of the opening balance
        var payment = new SupplierPayment { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "payment" };
        await PostInCurrencyAsync(h, payment, Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: currency), 100m), currency, rate);
        await AssignAsync(h, payment, balance.Id, ClearableType.Balance, 24m);

        // A bill of 300 with VAT, cleared 85 by a debit note of 175 with VAT
        var bill = new SupplierBill { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "bill" };
        await PostInCurrencyAsync(h, bill, await LineAsync(h, AccountType.DirectExpense, 300m, vat: true), currency, rate);

        var debitNote = new DebitNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "debit note" };
        await PostInCurrencyAsync(h, debitNote, await LineAsync(h, AccountType.OverheadExpense, 175m, vat: true), currency, rate);
        await AssignAsync(h, debitNote, bill.Id, ClearableType.Transaction, 85m);

        // A debit journal of 180 on a payable (not part of the schedule), cleared 112.8 by a credit journal of 240 with VAT
        var debitJournal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "debit journal", Credited = false };
        await PostInCurrencyAsync(h, debitJournal, await LineAsync(h, AccountType.OtherExpense, 180m), currency, rate);

        var creditJournal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "credit journal" };
        await PostInCurrencyAsync(h, creditJournal, await LineAsync(h, AccountType.OtherExpense, 240m, vat: true), currency, rate);
        await AssignAsync(h, debitJournal, creditJournal.Id, ClearableType.Transaction, 112.8m);

        var schedule = new AccountSchedule(h.Db, account, currency.Id);
        await schedule.GetTransactionsAsync();

        Assert.Equal(3, schedule.Transactions.Count);
        AssertLine(schedule.Transactions[0], balance.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(schedule.Transactions[1], bill.Id, false, "Supplier Bill", 348m, 85m, 263m);
        AssertLine(schedule.Transactions[2], creditJournal.Id, false, "Journal Entry", 278.4m, 112.8m, 165.6m);

        Assert.Equal(686.4m, schedule.OriginalAmount);
        Assert.Equal(221.8m, schedule.AmountCleared);
        Assert.Equal(464.6m, schedule.UnclearedAmount);
        Assert.Equal(YearDays(), schedule.TotalAge);
        Assert.Equal(122m, schedule.AverageAge);
    }

    [Fact]
    public async Task AccountScheduleCurrencyFilters()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Payable);

        // A foreign currency at 105 to the reporting currency
        var foreign = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(105m, foreign);
        var baseRate = await h.ExchangeRateAsync(1m, h.Currency);

        // Reporting currency: an opening balance of 60 cleared 24 by a payment; a bill of 300 with VAT cleared 85 by a note
        var balance1 = await OpeningAsync(h, account, EntryType.Credit, 60m);
        var payment1 = new SupplierPayment { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "payment" };
        await PostInCurrencyAsync(h, payment1, Harness.LineItem(await h.AccountAsync(AccountType.Bank), 100m), h.Currency, baseRate);
        await AssignAsync(h, payment1, balance1.Id, ClearableType.Balance, 24m);

        var bill1 = new SupplierBill { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "bill" };
        await PostInCurrencyAsync(h, bill1, await LineAsync(h, AccountType.DirectExpense, 300m, vat: true), h.Currency, baseRate);

        var note1 = new DebitNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "debit note" };
        await PostInCurrencyAsync(h, note1, await LineAsync(h, AccountType.OverheadExpense, 175m, vat: true), h.Currency, baseRate);
        await AssignAsync(h, note1, bill1.Id, ClearableType.Transaction, 85m);

        // Foreign currency: the same shapes in the foreign currency at 105
        var balance2 = await OpeningAsync(h, account, EntryType.Credit, 60m, foreign, 105m);
        var payment2 = new SupplierPayment { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "payment" };
        await PostInCurrencyAsync(h, payment2, Harness.LineItem(await h.AccountAsync(AccountType.Bank, currency: foreign), 100m), foreign, rate);
        await AssignAsync(h, payment2, balance2.Id, ClearableType.Balance, 24m);

        var bill2 = new SupplierBill { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "foreign bill" };
        await PostInCurrencyAsync(h, bill2, await LineAsync(h, AccountType.DirectExpense, 300m, vat: true), foreign, rate);

        var note2 = new DebitNote { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "foreign debit note" };
        await PostInCurrencyAsync(h, note2, await LineAsync(h, AccountType.OverheadExpense, 175m, vat: true), foreign, rate);
        await AssignAsync(h, note2, bill2.Id, ClearableType.Transaction, 85m);

        // All currencies: amounts in the reporting currency
        var all = new AccountSchedule(h.Db, account);
        await all.GetTransactionsAsync();
        Assert.Equal(4, all.Transactions.Count);
        AssertLine(all.Transactions[0], balance1.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(all.Transactions[1], balance2.Id, isBalance: true, "Journal Entry", 6300m, 2520m, 3780m);
        AssertLine(all.Transactions[2], bill1.Id, false, "Supplier Bill", 348m, 85m, 263m);
        AssertLine(all.Transactions[3], bill2.Id, false, "Supplier Bill", 36540m, 8925m, 27615m);
        Assert.Equal(43248m, all.OriginalAmount);
        Assert.Equal(11554m, all.AmountCleared);
        Assert.Equal(31694m, all.UnclearedAmount);
        Assert.Equal(2 * YearDays(), all.TotalAge);
        Assert.Equal(183m, all.AverageAge);

        // Reporting currency only
        var reporting = new AccountSchedule(h.Db, account, h.Currency.Id);
        await reporting.GetTransactionsAsync();
        Assert.Equal(2, reporting.Transactions.Count);
        AssertLine(reporting.Transactions[0], balance1.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(reporting.Transactions[1], bill1.Id, false, "Supplier Bill", 348m, 85m, 263m);
        Assert.Equal(408m, reporting.OriginalAmount);
        Assert.Equal(109m, reporting.AmountCleared);
        Assert.Equal(299m, reporting.UnclearedAmount);
        Assert.Equal(YearDays(), reporting.TotalAge);
        Assert.Equal(183m, reporting.AverageAge);

        // Foreign currency only
        var inForeign = new AccountSchedule(h.Db, account, foreign.Id);
        await inForeign.GetTransactionsAsync();
        Assert.Equal(2, inForeign.Transactions.Count);
        AssertLine(inForeign.Transactions[0], balance2.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(inForeign.Transactions[1], bill2.Id, false, "Supplier Bill", 348m, 85m, 263m);
        Assert.Equal(408m, inForeign.OriginalAmount);
        Assert.Equal(109m, inForeign.AmountCleared);
        Assert.Equal(299m, inForeign.UnclearedAmount);
        Assert.Equal(YearDays(), inForeign.TotalAge);
        Assert.Equal(183m, inForeign.AverageAge);
    }

    /// <summary>Checks a schedule line: its identity, type and amounts.</summary>
    private static void AssertLine(ScheduleLine line, long id, bool isBalance, string type, decimal originalAmount, decimal cleared,
        decimal uncleared)
    {
        Assert.Equal(id, line.Id);
        Assert.Equal(isBalance, line.IsBalance);
        Assert.Equal(type, line.TransactionType);
        Assert.Equal(originalAmount, line.OriginalAmount);
        Assert.Equal(cleared, line.AmountCleared);
        Assert.Equal(uncleared, line.UnclearedAmount);
    }
}
