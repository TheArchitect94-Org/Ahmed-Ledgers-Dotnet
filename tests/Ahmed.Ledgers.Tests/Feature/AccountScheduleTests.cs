using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class AccountScheduleTests
{
    private static int YearDays()
    {
        var now = DateTime.Now;
        return (int)(now - now.AddYears(-1)).TotalDays;
    }

    private static async Task<Balance> OpeningAsync(Harness h, Account account, Side type, decimal value, Currency? currency = null,
        decimal rate = 1m)
    {
        var balanceCurrency = currency ?? h.Currency;
        var exchangeRate = await h.ExchangeRateAsync(rate, balanceCurrency);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = balanceCurrency.Id,
            ExchangeRateId = exchangeRate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = type,
            BalanceValue = value,
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return balance;
    }

    private static async Task<EntryLine> LineAsync(Harness h, AccountType type, decimal amount, bool tax = false)
    {
        var line = Harness.Line(await h.AccountAsync(type), amount);
        if (tax)
        {
            line.AddTax(await h.TaxAsync(16));
        }

        return line;
    }

    private static async Task SettleAsync(Harness h, Entry by, long targetId, string clearedType, decimal amount)
    {
        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            EntryId = by.Id,
            TargetId = targetId,
            TargetType = clearedType,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task PostInCurrencyAsync(Harness h, Entry entry, EntryLine line, Currency currency, ExchangeRate rate)
    {
        entry.EntryDate = DateTime.Now;
        entry.CurrencyId = currency.Id;
        entry.ExchangeRateId = rate.Id;
        entry.AddLine(line);
        await h.Db.PostAsync(entry);
    }

    [Fact]
    public async Task AccountScheduleMissingAccount()
    {
        await using var h = await Harness.CreateAsync();

        var error = Assert.Throws<MissingAccount>(() => new AccountSchedule(h.Db, null));
        Assert.Equal("Account Schedule Entries require an Account", error.Message);
    }

    [Fact]
    public async Task AccountScheduleInvalidAccountType()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);

        var error = Assert.Throws<InvalidAccountType>(() => new AccountSchedule(h.Db, bank));
        Assert.Equal("Schedule Account Type must be one of: Receivable, Payable", error.Message);
    }

    [Fact]
    public async Task ClientAccountScheduleTest()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(1m, currency);
        var account = await h.AccountAsync(AccountType.Receivable, currency: currency);

        var balance = await OpeningAsync(h, account, Side.Debit, 50m, currency);

        // A receipt of 100 in the currency, clearing 15 of the opening balance
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        await PostInCurrencyAsync(h, receipt, Harness.Line(await h.AccountAsync(AccountType.Bank, currency: currency), 100m), currency, rate);
        await SettleAsync(h, receipt, balance.Id, SettlementTarget.Balance, 15m);

        // An invoice of 100 with tax, cleared 50 by a credit note of 50 with tax
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        await PostInCurrencyAsync(h, invoice, await LineAsync(h, AccountType.OperatingRevenue, 100m, tax: true), currency, rate);

        var creditNote = Harness.NewEntry(EntryKind.CreditNote);
        creditNote.AccountId = account.Id;
        creditNote.EntryDate = DateTime.Now;
        creditNote.Narration = "credit note";
        await PostInCurrencyAsync(h, creditNote, await LineAsync(h, AccountType.OperatingRevenue, 50m, tax: true), currency, rate);
        await SettleAsync(h, creditNote, invoice.Id, SettlementTarget.Entry, 50m);

        // A journal debiting the account 75, cleared 30 by a credit journal of 30 (a credit journal is not part of the schedule)
        var debitJournal = Harness.NewEntry(EntryKind.Journal);
        debitJournal.AccountId = account.Id;
        debitJournal.EntryDate = DateTime.Now;
        debitJournal.Narration = "debit journal";
        debitJournal.Credited = false;
        await PostInCurrencyAsync(h, debitJournal, await LineAsync(h, AccountType.OtherExpense, 75m), currency, rate);

        var creditJournal = Harness.NewEntry(EntryKind.Journal);
        creditJournal.AccountId = account.Id;
        creditJournal.EntryDate = DateTime.Now;
        creditJournal.Narration = "credit journal";
        await PostInCurrencyAsync(h, creditJournal, await LineAsync(h, AccountType.OtherExpense, 30m), currency, rate);
        await SettleAsync(h, creditJournal, debitJournal.Id, SettlementTarget.Entry, 30m);

        var schedule = new AccountSchedule(h.Db, account, currency.Id);
        await schedule.GetEntriesAsync();

        Assert.Equal(3, schedule.Entries.Count);
        AssertLine(schedule.Entries[0], balance.Id, isBalance: true, "Journal Entry", originalAmount: 50m, cleared: 15m, uncleared: 35m);
        AssertLine(schedule.Entries[1], invoice.Id, false, "Client Invoice", 116m, 50m, 66m);
        AssertLine(schedule.Entries[2], debitJournal.Id, false, "Journal Entry", 75m, 30m, 45m);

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

        var balance = await OpeningAsync(h, account, Side.Credit, 60m, currency);

        // A payment of 100 in the currency, clearing 24 of the opening balance
        var payment = Harness.NewEntry(EntryKind.Payment);
        payment.AccountId = account.Id;
        payment.EntryDate = DateTime.Now;
        payment.Narration = "payment";
        await PostInCurrencyAsync(h, payment, Harness.Line(await h.AccountAsync(AccountType.Bank, currency: currency), 100m), currency, rate);
        await SettleAsync(h, payment, balance.Id, SettlementTarget.Balance, 24m);

        // A bill of 300 with tax, cleared 85 by a debit note of 175 with tax
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = account.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        await PostInCurrencyAsync(h, bill, await LineAsync(h, AccountType.DirectExpense, 300m, tax: true), currency, rate);

        var debitNote = Harness.NewEntry(EntryKind.DebitNote);
        debitNote.AccountId = account.Id;
        debitNote.EntryDate = DateTime.Now;
        debitNote.Narration = "debit note";
        await PostInCurrencyAsync(h, debitNote, await LineAsync(h, AccountType.OverheadExpense, 175m, tax: true), currency, rate);
        await SettleAsync(h, debitNote, bill.Id, SettlementTarget.Entry, 85m);

        // A debit journal of 180 on a payable (not part of the schedule), cleared 112.8 by a credit journal of 240 with tax
        var debitJournal = Harness.NewEntry(EntryKind.Journal);
        debitJournal.AccountId = account.Id;
        debitJournal.EntryDate = DateTime.Now;
        debitJournal.Narration = "debit journal";
        debitJournal.Credited = false;
        await PostInCurrencyAsync(h, debitJournal, await LineAsync(h, AccountType.OtherExpense, 180m), currency, rate);

        var creditJournal = Harness.NewEntry(EntryKind.Journal);
        creditJournal.AccountId = account.Id;
        creditJournal.EntryDate = DateTime.Now;
        creditJournal.Narration = "credit journal";
        await PostInCurrencyAsync(h, creditJournal, await LineAsync(h, AccountType.OtherExpense, 240m, tax: true), currency, rate);
        await SettleAsync(h, debitJournal, creditJournal.Id, SettlementTarget.Entry, 112.8m);

        var schedule = new AccountSchedule(h.Db, account, currency.Id);
        await schedule.GetEntriesAsync();

        Assert.Equal(3, schedule.Entries.Count);
        AssertLine(schedule.Entries[0], balance.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(schedule.Entries[1], bill.Id, false, "Supplier Bill", 348m, 85m, 263m);
        AssertLine(schedule.Entries[2], creditJournal.Id, false, "Journal Entry", 278.4m, 112.8m, 165.6m);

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

        // Reporting currency: an opening balance of 60 cleared 24 by a payment; a bill of 300 with tax cleared 85 by a note
        var balance1 = await OpeningAsync(h, account, Side.Credit, 60m);
        var payment1 = Harness.NewEntry(EntryKind.Payment);
        payment1.AccountId = account.Id;
        payment1.EntryDate = DateTime.Now;
        payment1.Narration = "payment";
        await PostInCurrencyAsync(h, payment1, Harness.Line(await h.AccountAsync(AccountType.Bank), 100m), h.Currency, baseRate);
        await SettleAsync(h, payment1, balance1.Id, SettlementTarget.Balance, 24m);

        var bill1 = Harness.NewEntry(EntryKind.Bill);
        bill1.AccountId = account.Id;
        bill1.EntryDate = DateTime.Now;
        bill1.Narration = "bill";
        await PostInCurrencyAsync(h, bill1, await LineAsync(h, AccountType.DirectExpense, 300m, tax: true), h.Currency, baseRate);

        var note1 = Harness.NewEntry(EntryKind.DebitNote);
        note1.AccountId = account.Id;
        note1.EntryDate = DateTime.Now;
        note1.Narration = "debit note";
        await PostInCurrencyAsync(h, note1, await LineAsync(h, AccountType.OverheadExpense, 175m, tax: true), h.Currency, baseRate);
        await SettleAsync(h, note1, bill1.Id, SettlementTarget.Entry, 85m);

        // Foreign currency: the same shapes in the foreign currency at 105
        var balance2 = await OpeningAsync(h, account, Side.Credit, 60m, foreign, 105m);
        var payment2 = Harness.NewEntry(EntryKind.Payment);
        payment2.AccountId = account.Id;
        payment2.EntryDate = DateTime.Now;
        payment2.Narration = "payment";
        await PostInCurrencyAsync(h, payment2, Harness.Line(await h.AccountAsync(AccountType.Bank, currency: foreign), 100m), foreign, rate);
        await SettleAsync(h, payment2, balance2.Id, SettlementTarget.Balance, 24m);

        var bill2 = Harness.NewEntry(EntryKind.Bill);
        bill2.AccountId = account.Id;
        bill2.EntryDate = DateTime.Now;
        bill2.Narration = "foreign bill";
        await PostInCurrencyAsync(h, bill2, await LineAsync(h, AccountType.DirectExpense, 300m, tax: true), foreign, rate);

        var note2 = Harness.NewEntry(EntryKind.DebitNote);
        note2.AccountId = account.Id;
        note2.EntryDate = DateTime.Now;
        note2.Narration = "foreign debit note";
        await PostInCurrencyAsync(h, note2, await LineAsync(h, AccountType.OverheadExpense, 175m, tax: true), foreign, rate);
        await SettleAsync(h, note2, bill2.Id, SettlementTarget.Entry, 85m);

        // All currencies: amounts in the reporting currency
        var all = new AccountSchedule(h.Db, account);
        await all.GetEntriesAsync();
        Assert.Equal(4, all.Entries.Count);
        AssertLine(all.Entries[0], balance1.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(all.Entries[1], balance2.Id, isBalance: true, "Journal Entry", 6300m, 2520m, 3780m);
        AssertLine(all.Entries[2], bill1.Id, false, "Supplier Bill", 348m, 85m, 263m);
        AssertLine(all.Entries[3], bill2.Id, false, "Supplier Bill", 36540m, 8925m, 27615m);
        Assert.Equal(43248m, all.OriginalAmount);
        Assert.Equal(11554m, all.AmountCleared);
        Assert.Equal(31694m, all.UnclearedAmount);
        Assert.Equal(2 * YearDays(), all.TotalAge);
        Assert.Equal(183m, all.AverageAge);

        // Reporting currency only
        var reporting = new AccountSchedule(h.Db, account, h.Currency.Id);
        await reporting.GetEntriesAsync();
        Assert.Equal(2, reporting.Entries.Count);
        AssertLine(reporting.Entries[0], balance1.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(reporting.Entries[1], bill1.Id, false, "Supplier Bill", 348m, 85m, 263m);
        Assert.Equal(408m, reporting.OriginalAmount);
        Assert.Equal(109m, reporting.AmountCleared);
        Assert.Equal(299m, reporting.UnclearedAmount);
        Assert.Equal(YearDays(), reporting.TotalAge);
        Assert.Equal(183m, reporting.AverageAge);

        // Foreign currency only
        var inForeign = new AccountSchedule(h.Db, account, foreign.Id);
        await inForeign.GetEntriesAsync();
        Assert.Equal(2, inForeign.Entries.Count);
        AssertLine(inForeign.Entries[0], balance2.Id, isBalance: true, "Journal Entry", 60m, 24m, 36m);
        AssertLine(inForeign.Entries[1], bill2.Id, false, "Supplier Bill", 348m, 85m, 263m);
        Assert.Equal(408m, inForeign.OriginalAmount);
        Assert.Equal(109m, inForeign.AmountCleared);
        Assert.Equal(299m, inForeign.UnclearedAmount);
        Assert.Equal(YearDays(), inForeign.TotalAge);
        Assert.Equal(183m, inForeign.AverageAge);
    }

    private static void AssertLine(ScheduleLine line, long id, bool isBalance, string type, decimal originalAmount, decimal cleared,
        decimal uncleared)
    {
        Assert.Equal(id, line.Id);
        Assert.Equal(isBalance, line.IsBalance);
        Assert.Equal(type, line.EntryKind);
        Assert.Equal(originalAmount, line.OriginalAmount);
        Assert.Equal(cleared, line.AmountCleared);
        Assert.Equal(uncleared, line.UnclearedAmount);
    }
}
