using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class JournalEntryTests
{
    [Fact]
    public async Task CreateJournalEntryEntry()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);

        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = mainAccount.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        h.Db.Entries.Add(journalEntry);
        await h.Db.SaveChangesAsync();

        Assert.Equal(mainAccount.Id, journalEntry.AccountId);
        Assert.Equal($"JN0{h.Period.PeriodCount}/0001", journalEntry.Number);
    }

    [Fact]
    public async Task PostJournalEntryEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Main");
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Line");

        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = account.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        journalEntry.AddLine(Harness.Line(lineAccount, 100, 1));
        await h.Db.PostAsync(journalEntry);

        var postings = await h.Db.Postings.Where(l => l.EntryId == journalEntry.Id).OrderBy(l => l.Id).ToListAsync();
        var debit = postings.First(l => l.Side == Side.Debit);
        var credit = postings.First(l => l.Side == Side.Credit);
        Assert.Equal(account.Id, debit.CounterAccountId);
        Assert.Equal(lineAccount.Id, debit.PostAccountId);
        Assert.Equal(account.Id, credit.PostAccountId);
        Assert.Equal(lineAccount.Id, credit.CounterAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);
        Assert.Equal(100m, await h.Db.GetAmountAsync(journalEntry));

        var account2 = await h.AccountAsync(AccountType.Bank, "Second");
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var tax = await h.TaxAsync(16);

        var journalEntry2 = Harness.NewEntry(EntryKind.Journal);
        journalEntry2.AccountId = account2.Id;
        journalEntry2.EntryDate = DateTime.Now;
        journalEntry2.Narration = "journal";
        journalEntry2.Credited = false;
        journalEntry2.AddLine(Harness.Line(lineAccount1, 50, 1));
        var entryLine2 = Harness.Line(lineAccount2, 25, 1);
        entryLine2.AddTax(tax);
        journalEntry2.AddLine(entryLine2);
        await h.Db.PostAsync(journalEntry2);

        var postings2 = await h.Db.Postings.Where(l => l.EntryId == journalEntry2.Id).OrderBy(l => l.Id).ToListAsync();
        var debits = postings2.Where(l => l.Side == Side.Debit).ToList();
        var credits = postings2.Where(l => l.Side == Side.Credit).ToList();
        var debit1 = debits.First(l => l.Amount == 50);
        var credit1 = credits.First(l => l.Amount == 50);
        var debit2 = debits.First(l => l.Amount == 25);
        var credit2 = credits.First(l => l.Amount == 25);
        var debit3 = debits.First(l => l.Amount == 4);
        var credit3 = credits.First(l => l.Amount == 4);

        Assert.Equal(account2.Id, debit1.PostAccountId);
        Assert.Equal(lineAccount1.Id, debit1.CounterAccountId);
        Assert.Equal(account2.Id, credit1.CounterAccountId);
        Assert.Equal(lineAccount1.Id, credit1.PostAccountId);
        Assert.Equal(account2.Id, debit2.PostAccountId);
        Assert.Equal(lineAccount2.Id, debit2.CounterAccountId);
        Assert.Equal(account2.Id, credit2.CounterAccountId);
        Assert.Equal(lineAccount2.Id, credit2.PostAccountId);
        Assert.Equal(account2.Id, debit3.PostAccountId);
        Assert.Equal(tax.AccountId, debit3.CounterAccountId);
        Assert.Equal(account2.Id, credit3.CounterAccountId);
        Assert.Equal(tax.AccountId, credit3.PostAccountId);
        Assert.Equal(79m, await h.Db.GetAmountAsync(journalEntry2));
    }

    [Fact]
    public async Task JournalEntryFind()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.CurrencyId = account.CurrencyId;
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Entries.FirstAsync(t => t.Id == entry.Id);
        Assert.Equal(EntryKind.Journal, found.EntryKind);
        Assert.Equal(entry.Number, found.Number);
    }

    [Fact]
    public async Task CompoundJournalEntryEntry()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank, "Main");
        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = mainAccount.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        journalEntry.Compound = true;
        journalEntry.MainAccountAmount = 10;
        h.Db.Entries.Add(journalEntry);
        await h.Db.SaveChangesAsync();

        var doubleAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Double");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var lineAccount3 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 3");

        var entryLine1 = Harness.Line(doubleAccount, 30, 1);
        entryLine1.Credited = true;
        var entryLine2 = Harness.Line(lineAccount2, 25, 1);
        var entryLine3 = Harness.Line(lineAccount3, 20, 1);
        var entryLine4 = Harness.Line(doubleAccount, 5, 1);
        entryLine4.Credited = true;

        journalEntry.AddLine(entryLine1);
        journalEntry.AddLine(entryLine2);
        journalEntry.AddLine(entryLine3);
        journalEntry.AddLine(entryLine4);

        Assert.Equal(45m, await h.Db.GetAmountAsync(journalEntry));
        var entries = journalEntry.GetCompoundEntries();
        Assert.Equal(new[] { (mainAccount.Id, 10m), (doubleAccount.Id, 30m), (doubleAccount.Id, 5m) }, entries.Credit);
        Assert.Equal(new[] { (lineAccount2.Id, 25m), (lineAccount3.Id, 20m) }, entries.Debit);

        await h.Db.PostAsync(journalEntry);

        var entry = await h.Db.Entries.FirstAsync(t => t.Id == journalEntry.Id);
        var posted = entry.GetCompoundEntries();
        Assert.Equal(new[] { (mainAccount.Id, 10m), (doubleAccount.Id, 30m), (doubleAccount.Id, 5m) }, posted.Credit);
        Assert.Equal(new[] { (lineAccount2.Id, 25m), (lineAccount3.Id, 20m) }, posted.Debit);

        Assert.Equal(-10m, await h.Db.ContributionAsync(mainAccount, entry.Id));
        Assert.Equal(-35m, await h.Db.ContributionAsync(doubleAccount, entry.Id));
        Assert.Equal(25m, await h.Db.ContributionAsync(lineAccount2, entry.Id));
        Assert.Equal(20m, await h.Db.ContributionAsync(lineAccount3, entry.Id));
        Assert.Equal(45m, await h.Db.GetAmountAsync(entry));
    }

    [Fact]
    public async Task UnbalancedJournalEntryException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);

        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = mainAccount.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        journalEntry.Compound = true;
        journalEntry.MainAccountAmount = 10;
        journalEntry.AddLine(Harness.Line(lineAccount, 30, 1));

        var ex = await Assert.ThrowsAsync<UnbalancedEntry>(() => h.Db.PostAsync(journalEntry));
        Assert.Equal("Total Debit amounts do not match total Credit amounts", ex.Message);
    }

    [Fact]
    public async Task MultipleTaxErrorException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);
        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = mainAccount.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        journalEntry.Compound = true;
        journalEntry.MainAccountAmount = 10;

        var entryLine = Harness.Line(lineAccount, 30, 1);
        entryLine.AddTax(await h.TaxAsync(1));

        var ex = Assert.Throws<MultipleTaxError>(() => journalEntry.AddLine(entryLine));
        Assert.Equal("Compound Journal Entries cannot have Tax", ex.Message);
    }

    [Fact]
    public async Task MissingMainAccountAmountException()
    {
        await using var h = await Harness.CreateAsync();
        var mainAccount = await h.AccountAsync(AccountType.Bank);
        var journalEntry = Harness.NewEntry(EntryKind.Journal);
        journalEntry.AccountId = mainAccount.Id;
        journalEntry.EntryDate = DateTime.Now;
        journalEntry.Narration = "journal";
        journalEntry.Compound = true;
        h.Db.Entries.Add(journalEntry);

        var ex = await Assert.ThrowsAsync<MissingMainAccountAmount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Compund Journal Entries must have a Main Account Amount", ex.Message);
    }
}
