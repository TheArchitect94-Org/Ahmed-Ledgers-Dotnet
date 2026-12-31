using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class SettlementTests
{
    private static async Task<Settlement> SettleAsync(Harness h, Entry entry, Entry cleared, decimal amount,
        Account? forex = null, long? targetId = null, string? clearedType = null)
    {
        var settlement = new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = entry.Id,
            TargetId = targetId ?? cleared.Id,
            TargetType = clearedType ?? SettlementTarget.Entry,
            ForexAccountId = forex?.Id,
            Amount = amount,
        };
        h.Db.Settlements.Add(settlement);
        await h.Db.SaveChangesAsync();
        return settlement;
    }

    private static async Task<Entry> PostedJournalAsync(Harness h, Account account, decimal amount, bool credited = true,
        Currency? currency = null, ExchangeRate? rate = null)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.Credited = credited;
        journal.CurrencyId = currency?.Id ?? h.Currency.Id;
        journal.ExchangeRateId = rate?.Id ?? (await h.ExchangeRateAsync(1m)).Id;
        journal.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), amount));
        await h.Db.PostAsync(journal);
        return journal;
    }

    [Fact]
    public async Task SettlementRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 50, credited: true);
        var cleared = await PostedJournalAsync(h, account, 50, credited: false);

        var settlement = await SettleAsync(h, entry, cleared, 50);
        var loaded = await h.Db.Settlements
            .Include(a => a.Entry)
            .FirstAsync(a => a.Id == settlement.Id);
        var clearedLoaded = await h.Db.Entries.FirstAsync(t => t.Id == cleared.Id);

        Assert.Equal(entry.Number, loaded.Entry!.Number);
        Assert.Equal(cleared.Number, clearedLoaded.Number);
    }

    [Fact]
    public async Task SettlementEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var entry = await PostedJournalAsync(h, account, 100, credited: true, currency: currency);
        var cleared = await PostedJournalAsync(h, account, 50, credited: false, currency: currency);
        await SettleAsync(h, entry, cleared, 50);

        Assert.Single(await h.Db.Settlements.ToListAsync());

        // A user of another entity sees none of this entity's settlements
        var other = await h.Db.Entities.AsNoTracking().FirstAsync();
        await using var stranger = h.ContextFor(other.Id + 1000);
        Assert.Empty(await stranger.Settlements.ToListAsync());
    }

    [Fact]
    public async Task SettlementAndClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);
        await SettleAsync(h, entry, cleared, 50);

        Assert.Equal(75m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));

        var cleared2 = await PostedJournalAsync(h, account, 100, credited: false);
        await SettleAsync(h, entry, cleared2, 15);

        Assert.Equal(60m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));
        Assert.Equal(15m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared2.Id));

        var entry2 = await PostedJournalAsync(h, account, 40, credited: true);
        await SettleAsync(h, entry2, cleared, 35);

        Assert.Equal(5m, await h.Db.GetBalanceAsync(entry2));
        Assert.Equal(85m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));

        var balance = new Balance
        {
            AccountId = account.Id,
            Number = "JN01/0001",
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
            CurrencyId = h.Currency.Id,
            BalanceValue = 80m,
            Reference = "opening",
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();

        await SettleAsync(h, entry, cleared, 35, targetId: balance.Id, clearedType: SettlementTarget.Balance);

        Assert.Equal(25m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(35m, await h.Db.GetClearedAmountAsync(SettlementTarget.Balance, balance.Id));
    }

    [Fact]
    public async Task ForeignBalanceOverClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (entry, balance) = await ForeignBalanceAsync(h);

        await Assert.ThrowsAsync<OverClearance>(() => SettleAsync(h, entry, entry, 150, targetId: balance.Id, clearedType: SettlementTarget.Balance));
    }

    [Fact]
    public async Task ForeignBalanceClearance()
    {
        await using var h = await Harness.CreateAsync();
        var (entry, balance) = await ForeignBalanceAsync(h);

        await SettleAsync(h, entry, entry, 100, targetId: balance.Id, clearedType: SettlementTarget.Balance);

        Assert.Equal(50m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(100m, await h.Db.GetClearedAmountAsync(SettlementTarget.Balance, balance.Id));
    }

    private static async Task<(Entry Entry, Balance Balance)> ForeignBalanceAsync(Harness h)
    {
        var account = await h.AccountAsync(AccountType.Receivable);
        var foreign = await h.CurrencyAsync("EUR");
        var rate = await h.ExchangeRateAsync(2m, foreign);
        var entry = await PostedJournalAsync(h, account, 150, credited: true, currency: foreign, rate: rate);
        var balance = new Balance
        {
            AccountId = account.Id,
            Number = "JN01/0001",
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            ExchangeRateId = rate.Id,
            CurrencyId = foreign.Id,
            BalanceValue = 100m,
            Reference = "opening",
        };
        h.Db.Balances.Add(balance);
        await h.Db.SaveChangesAsync();
        return (entry, balance);
    }

    [Fact]
    public async Task RealizedForexGain()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank", currency);

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id;
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(bank, 100));
        await h.Db.PostAsync(receipt);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id;
        invoice.CurrencyId = currency.Id;
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 100));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await SettleAsync(h, receipt, invoice, 100, forex);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -1000m }, await h.Db.ClosingBalanceAsync(forex));

        var payable = await h.AccountAsync(AccountType.Payable);
        var currency2 = await h.CurrencyAsync();
        var bank2 = await h.AccountAsync(AccountType.Bank, "Bank 2", currency2);
        var payment = Harness.NewEntry(EntryKind.Payment);
        payment.AccountId = payable.Id;
        payment.EntryDate = DateTime.Now;
        payment.Narration = "payment";
        payment.ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id;
        payment.CurrencyId = currency2.Id;
        payment.AddLine(Harness.Line(bank2, 50));
        await h.Db.PostAsync(payment);

        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = payable.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id;
        bill.CurrencyId = currency2.Id;
        bill.AddLine(Harness.Line(await h.AccountAsync(AccountType.NonCurrentAsset), 100));
        await h.Db.PostAsync(bill);

        var forex2 = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex 2");
        await SettleAsync(h, payment, bill, 50, forex2);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -500m }, await h.Db.ClosingBalanceAsync(forex2));
    }

    [Fact]
    public async Task RealizedForexOnVerySmallRates()
    {
        await using var h = await Harness.CreateAsync(o => o.ForexScale = 10);
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank", currency);

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(0.0000600m)).Id;
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(bank, 10000000));
        await h.Db.PostAsync(receipt);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.ExchangeRateId = (await h.ExchangeRateAsync(0.0000578m)).Id;
        invoice.CurrencyId = currency.Id;
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 10000000));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await SettleAsync(h, receipt, invoice, 10000000, forex);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22m }, await h.Db.ClosingBalanceAsync(forex));
    }

    [Fact]
    public async Task RealizedForexLoss()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(100m, await h.CurrencyAsync())).Id;
        receipt.CurrencyId = receipt.ExchangeRateId;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank), 50));
        await h.Db.PostAsync(receipt);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id;
        invoice.CurrencyId = h.Currency.Id;
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 100));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        await SettleAsync(h, receipt, invoice, 50, forex);
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = 500m }, await h.Db.ClosingBalanceAsync(forex));

        var payable = await h.AccountAsync(AccountType.Payable);
        var currency = await h.CurrencyAsync();
        var payment = Harness.NewEntry(EntryKind.Payment);
        payment.AccountId = payable.Id;
        payment.EntryDate = DateTime.Now;
        payment.Narration = "payment";
        payment.ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id;
        payment.CurrencyId = currency.Id;
        payment.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank", currency), 100));
        await h.Db.PostAsync(payment);

        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = payable.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id;
        bill.CurrencyId = currency.Id;
        bill.AddLine(Harness.Line(await h.AccountAsync(AccountType.NonCurrentAsset), 100));
        await h.Db.PostAsync(bill);

        var forex2 = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex 2");
        await SettleAsync(h, payment, bill, 100, forex2);
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = 1000m }, await h.Db.ClosingBalanceAsync(forex2));
    }

    [Fact]
    public async Task InsufficientBalance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<InsufficientBalance>(() => SettleAsync(h, entry, cleared, 300));
        Assert.Equal("Journal Entry Entry does not have sufficient balance to clear 300 of the Journal Entry", ex.Message);
    }

    [Fact]
    public async Task OverClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<OverClearance>(() => SettleAsync(h, entry, cleared, 125));
        Assert.Equal("Journal Entry Entry amount remaining to be cleared is less than 125", ex.Message);
    }

    [Fact]
    public async Task SelfClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);

        var ex = await Assert.ThrowsAsync<SelfClearance>(() => SettleAsync(h, entry, entry, 125));
        Assert.Equal("Entry cannot be used to clear itself", ex.Message);
    }

    [Fact]
    public async Task UnsettleableEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 125));
        await h.Db.PostAsync(invoice);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<UnsettleableEntry>(() => SettleAsync(h, invoice, cleared, 50));
        Assert.Equal(
            "Client Invoice Entry cannot have settlements. Settlement Entry must be one of: "
                + "Client Receipt, Supplier Payment, Credit Note, Debit Note, Journal Entry",
            ex.Message);
    }

    [Fact]
    public async Task UnclearableEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: false);

        var currency = h.Currency;
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = account.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.CurrencyId = currency.Id;
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank"), 100));
        await h.Db.PostAsync(receipt);

        var ex = await Assert.ThrowsAsync<UnclearableEntry>(() => SettleAsync(h, entry, receipt, 50));
        Assert.Equal(
            "Client Receipt Entry cannot be cleared. Entry to be cleared must be one of: "
                + "Client Invoice, Supplier Bill, Journal Entry",
            ex.Message);
    }

    [Fact]
    public async Task UnpostedSettlement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.Credited = false;
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 125));
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();
        var cleared = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<UnpostedSettlement>(() => SettleAsync(h, entry, cleared, 50));
        Assert.Equal("An Unposted Entry cannot be Settled or Cleared", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceAccount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: false);

        var account2 = await h.AccountAsync(AccountType.Receivable, "Other receivable");
        var cleared = Harness.NewEntry(EntryKind.Journal);
        cleared.AccountId = account2.Id;
        cleared.EntryDate = DateTime.Now;
        cleared.Narration = "journal";
        cleared.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank"), 100));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<InvalidClearanceAccount>(() => SettleAsync(h, entry, cleared, 100));
        Assert.Equal("Settlement and Clearance Main Account must be the same", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var entry = await PostedJournalAsync(h, account, 125, credited: false);

        var currency2 = await h.CurrencyAsync();
        var cleared = Harness.NewEntry(EntryKind.Journal);
        cleared.AccountId = account.Id;
        cleared.EntryDate = DateTime.Now;
        cleared.Narration = "journal";
        cleared.CurrencyId = currency2.Id;
        cleared.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, "Bank", currency2), 100));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<InvalidClearanceCurrency>(() => SettleAsync(h, entry, cleared, 100));
        Assert.Equal("Settlement and Clearance Currency must be the same", ex.Message);
    }

    [Fact]
    public async Task InvalidClearanceEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<InvalidClearanceEntry>(() => SettleAsync(h, entry, cleared, 100));
        Assert.Equal("Entry increases the Main Account outstanding balance instead of reducing it", ex.Message);
    }

    [Fact]
    public async Task SettlementNegativeAmount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);

        var ex = await Assert.ThrowsAsync<NegativeAmount>(() => SettleAsync(h, entry, cleared, -50));
        Assert.Equal("Settlement Amount cannot be negative", ex.Message);
    }

    [Fact]
    public async Task MissingForexAccountNamesTheConfiguredAccountType()
    {
        await using var h = await Harness.CreateAsync(options => options.AccountNames[AccountType.NonOperatingRevenue] = "Forex Revenue");
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var entry = await PostedJournalAsync(h, account, 125, credited: false, currency: currency);

        var rate = await h.ExchangeRateAsync(10m, currency);
        var cleared = Harness.NewEntry(EntryKind.Journal);
        cleared.AccountId = account.Id;
        cleared.EntryDate = DateTime.Now;
        cleared.Narration = "journal";
        cleared.ExchangeRateId = rate.Id;
        cleared.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 50));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<MissingForexAccount>(() => SettleAsync(h, entry, cleared, 10));
        Assert.StartsWith("A Forex Differences Account of type 'Forex Revenue' is required", ex.Message);
    }

    [Fact]
    public async Task MissingForexAccount()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var entry = await PostedJournalAsync(h, account, 125, credited: false, currency: currency);

        var rate = await h.ExchangeRateAsync(10m, currency);
        var cleared = Harness.NewEntry(EntryKind.Journal);
        cleared.AccountId = account.Id;
        cleared.EntryDate = DateTime.Now;
        cleared.Narration = "journal";
        cleared.ExchangeRateId = rate.Id;
        cleared.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 50));
        await h.Db.PostAsync(cleared);

        var ex = await Assert.ThrowsAsync<MissingForexAccount>(() => SettleAsync(h, entry, cleared, 10));
        Assert.Equal(
            "A Forex Differences Account of type 'Non Operating Revenue' is required for Settlement Entries with different exchange rates",
            ex.Message);
    }

    [Fact]
    public async Task ClearingSettledEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);
        await SettleAsync(h, entry, cleared, 50);

        var entry2 = await PostedJournalAsync(h, account, 125, credited: true);

        var ex = await Assert.ThrowsAsync<MixedSettlement>(() => SettleAsync(h, entry2, entry, 50));
        Assert.Equal("An Entry that has been Settled cannot be Cleared", ex.Message);
    }

    [Fact]
    public async Task SettlingClearedEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: false);
        var cleared = await PostedJournalAsync(h, account, 100, credited: true);
        await SettleAsync(h, entry, cleared, 50);

        var cleared2 = await PostedJournalAsync(h, account, 100, credited: false);

        var ex = await Assert.ThrowsAsync<MixedSettlement>(() => SettleAsync(h, cleared, cleared2, 50));
        Assert.Equal("An Entry that has been Cleared cannot be Settled", ex.Message);
    }

    [Fact]
    public async Task SettlementCompoundEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var rate = await h.ExchangeRateAsync(1m, currency);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.ExchangeRateId = rate.Id;
        entry.CurrencyId = currency.Id;
        entry.Credited = false;
        entry.Compound = true;
        entry.MainAccountAmount = 125;
        var line = Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 125);
        line.Credited = true;
        entry.AddLine(line);
        await h.Db.PostAsync(entry);

        var cleared = await PostedJournalAsync(h, account, 100, credited: true, currency: currency, rate: null);

        var ex = await Assert.ThrowsAsync<InvalidEntry>(() => SettleAsync(h, entry, cleared, 50));
        Assert.Equal("Compound Journal Entries can be neither Settled nor Cleared", ex.Message);
    }

    [Fact]
    public async Task EntryBulkClearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await PostedJournalAsync(h, account, 125, credited: true);
        var cleared = await PostedJournalAsync(h, account, 75, credited: false);
        var cleared2 = await PostedJournalAsync(h, account, 25, credited: false);

        await h.Db.BulkSettleAsync(entry);

        Assert.Equal(25m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(75m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));
        Assert.Equal(25m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared2.Id));
    }
}
