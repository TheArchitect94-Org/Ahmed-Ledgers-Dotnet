using Accounting;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/JournalEntryTest.php.</summary>
public class JournalEntryTests
{
    [Fact]
    public async Task CreateJournalEntryTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);

        var journalEntry = new JournalEntry { AccountId = mainAccount.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        h.Db.Transactions.Add(journalEntry);
        await h.Db.SaveChangesAsync();

        Assert.Equal(mainAccount.Id, journalEntry.AccountId);
        Assert.Equal($"JN0{h.Period.PeriodCount}/0001", journalEntry.TransactionNo);
    }

    [Fact]
    public async Task PostJournalEntryTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Main");
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Line");

        var journalEntry = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        journalEntry.AddLineItem(Harness.LineItem(lineAccount, 100, 1));
        await h.Db.PostAsync(journalEntry);

        var ledgers = await h.Db.Ledgers.Where(l => l.TransactionId == journalEntry.Id).OrderBy(l => l.Id).ToListAsync();
        var debit = ledgers.First(l => l.EntryType == EntryType.Debit);
        var credit = ledgers.First(l => l.EntryType == EntryType.Credit);
        Assert.Equal(account.Id, debit.FolioAccountId);
        Assert.Equal(lineAccount.Id, debit.PostAccountId);
        Assert.Equal(account.Id, credit.PostAccountId);
        Assert.Equal(lineAccount.Id, credit.FolioAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);
        Assert.Equal(100m, await h.Db.GetAmountAsync(journalEntry));

        var account2 = await h.AccountAsync(AccountType.Bank, "Second");
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var vat = await h.VatAsync(16);

        var journalEntry2 = new JournalEntry { AccountId = account2.Id, TransactionDate = DateTime.Now, Narration = "journal", Credited = false };
        journalEntry2.AddLineItem(Harness.LineItem(lineAccount1, 50, 1));
        var lineItem2 = Harness.LineItem(lineAccount2, 25, 1);
        lineItem2.AddVat(vat);
        journalEntry2.AddLineItem(lineItem2);
        await h.Db.PostAsync(journalEntry2);

        var ledgers2 = await h.Db.Ledgers.Where(l => l.TransactionId == journalEntry2.Id).OrderBy(l => l.Id).ToListAsync();
        var debits = ledgers2.Where(l => l.EntryType == EntryType.Debit).ToList();
        var credits = ledgers2.Where(l => l.EntryType == EntryType.Credit).ToList();
        var debit1 = debits.First(l => l.Amount == 50);
        var credit1 = credits.First(l => l.Amount == 50);
        var debit2 = debits.First(l => l.Amount == 25);
        var credit2 = credits.First(l => l.Amount == 25);
        var debit3 = debits.First(l => l.Amount == 4);
        var credit3 = credits.First(l => l.Amount == 4);

        Assert.Equal(account2.Id, debit1.PostAccountId);
        Assert.Equal(lineAccount1.Id, debit1.FolioAccountId);
        Assert.Equal(account2.Id, credit1.FolioAccountId);
        Assert.Equal(lineAccount1.Id, credit1.PostAccountId);
        Assert.Equal(account2.Id, debit2.PostAccountId);
        Assert.Equal(lineAccount2.Id, debit2.FolioAccountId);
        Assert.Equal(account2.Id, credit2.FolioAccountId);
        Assert.Equal(lineAccount2.Id, credit2.PostAccountId);
        Assert.Equal(account2.Id, debit3.PostAccountId);
        Assert.Equal(vat.AccountId, debit3.FolioAccountId);
        Assert.Equal(account2.Id, credit3.FolioAccountId);
        Assert.Equal(vat.AccountId, credit3.PostAccountId);
        Assert.Equal(79m, await h.Db.GetAmountAsync(journalEntry2));
    }

    [Fact]
    public async Task JournalEntryFind()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", CurrencyId = account.CurrencyId };
        h.Db.Transactions.Add(transaction);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Transactions.OfType<JournalEntry>().FirstAsync(t => t.Id == transaction.Id);
        Assert.Equal(transaction.TransactionNo, found.TransactionNo);
    }

    [Fact]
    public async Task CompoundJournalEntryTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank, "Main");
        var journalEntry = new JournalEntry
        {
            AccountId = mainAccount.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Compound = true,
            MainAccountAmount = 10,
        };
        h.Db.Transactions.Add(journalEntry);
        await h.Db.SaveChangesAsync();

        var doubleAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Double");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var lineAccount3 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 3");

        var lineItem1 = Harness.LineItem(doubleAccount, 30, 1);
        lineItem1.Credited = true;
        var lineItem2 = Harness.LineItem(lineAccount2, 25, 1);
        var lineItem3 = Harness.LineItem(lineAccount3, 20, 1);
        var lineItem4 = Harness.LineItem(doubleAccount, 5, 1);
        lineItem4.Credited = true;

        journalEntry.AddLineItem(lineItem1);
        journalEntry.AddLineItem(lineItem2);
        journalEntry.AddLineItem(lineItem3);
        journalEntry.AddLineItem(lineItem4);

        Assert.Equal(45m, await h.Db.GetAmountAsync(journalEntry));
        var entries = journalEntry.GetCompoundEntries();
        Assert.Equal(new[] { (mainAccount.Id, 10m), (doubleAccount.Id, 30m), (doubleAccount.Id, 5m) }, entries.Credit);
        Assert.Equal(new[] { (lineAccount2.Id, 25m), (lineAccount3.Id, 20m) }, entries.Debit);

        await h.Db.PostAsync(journalEntry);

        var transaction = await h.Db.Transactions.FirstAsync(t => t.Id == journalEntry.Id);
        var posted = transaction.GetCompoundEntries();
        Assert.Equal(new[] { (mainAccount.Id, 10m), (doubleAccount.Id, 30m), (doubleAccount.Id, 5m) }, posted.Credit);
        Assert.Equal(new[] { (lineAccount2.Id, 25m), (lineAccount3.Id, 20m) }, posted.Debit);

        Assert.Equal(-10m, await h.Db.ContributionAsync(mainAccount, transaction.Id));
        Assert.Equal(-35m, await h.Db.ContributionAsync(doubleAccount, transaction.Id));
        Assert.Equal(25m, await h.Db.ContributionAsync(lineAccount2, transaction.Id));
        Assert.Equal(20m, await h.Db.ContributionAsync(lineAccount3, transaction.Id));
        Assert.Equal(45m, await h.Db.GetAmountAsync(transaction));
    }

    [Fact]
    public async Task UnbalancedJournalEntryException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);

        var journalEntry = new JournalEntry
        {
            AccountId = mainAccount.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Compound = true,
            MainAccountAmount = 10,
        };
        journalEntry.AddLineItem(Harness.LineItem(lineAccount, 30, 1));

        var ex = await Assert.ThrowsAsync<UnbalancedTransaction>(() => h.Db.PostAsync(journalEntry));
        Assert.Equal("Total Debit amounts do not match total Credit amounts", ex.Message);
    }

    [Fact]
    public async Task MultipleVatErrorException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);
        var journalEntry = new JournalEntry
        {
            AccountId = mainAccount.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Compound = true,
            MainAccountAmount = 10,
        };

        var lineItem = Harness.LineItem(lineAccount, 30, 1);
        lineItem.AddVat(await h.VatAsync(1));

        var ex = Assert.Throws<MultipleVatError>(() => journalEntry.AddLineItem(lineItem));
        Assert.Equal("Compound Journal Entries cannot have Vat", ex.Message);
    }

    [Fact]
    public async Task MissingMainAccountAmountException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var journalEntry = new JournalEntry
        {
            AccountId = mainAccount.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Compound = true,
        };
        h.Db.Transactions.Add(journalEntry);

        var ex = await Assert.ThrowsAsync<MissingMainAccountAmount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Compund Journal Entries must have a Main Account Amount", ex.Message);
    }
}
