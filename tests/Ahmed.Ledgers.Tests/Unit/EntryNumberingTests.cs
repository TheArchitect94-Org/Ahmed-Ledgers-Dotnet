using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntryNumberingTests
{
    private static Entry NewJournal(Account main, Account expense, DateTime date)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = main.Id;
        journal.EntryDate = date;
        journal.Narration = "journal";
        journal.Credited = true;
        journal.AddLine(Harness.Line(expense, 100m));
        return journal;
    }

    private static Entry NewInvoice(Account receivable, DateTime date)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = date;
        invoice.Narration = "invoice";
        return invoice;
    }

    [Fact]
    public async Task EntriesSavedTogetherInOneBatchGetDistinctSequentialNumbers()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);
        var prefix = $"JN0{h.Period.PeriodCount}/";

        var first = NewJournal(bank, expense, DateTime.Now);
        var second = NewJournal(bank, expense, DateTime.Now);
        var third = NewJournal(bank, expense, DateTime.Now);
        h.Db.Entries.AddRange(first, second, third);
        await h.Db.SaveChangesAsync();

        Assert.Equal(prefix + "0001", first.Number);
        Assert.Equal(prefix + "0002", second.Number);
        Assert.Equal(prefix + "0003", third.Number);
    }

    [Fact]
    public async Task EntryNumbersInABatchAreAllDistinct()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);

        var batch = Enumerable.Range(0, 5).Select(_ => NewJournal(bank, expense, DateTime.Now)).ToList();
        h.Db.Entries.AddRange(batch);
        await h.Db.SaveChangesAsync();

        var numbers = batch.Select(e => e.Number).ToList();
        Assert.All(numbers, n => Assert.False(string.IsNullOrEmpty(n)));
        Assert.Equal(numbers.Count, numbers.Distinct().Count());
    }

    [Fact]
    public async Task ASingleEntrySavedAloneContinuesFromEarlierSavedEntries()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);
        var prefix = $"JN0{h.Period.PeriodCount}/";

        var earlier = new[] { NewJournal(bank, expense, DateTime.Now), NewJournal(bank, expense, DateTime.Now) };
        h.Db.Entries.AddRange(earlier);
        await h.Db.SaveChangesAsync();

        var alone = NewJournal(bank, expense, DateTime.Now);
        h.Db.Entries.Add(alone);
        await h.Db.SaveChangesAsync();

        Assert.Equal(prefix + "0003", alone.Number);
    }

    [Fact]
    public async Task EntriesOfDifferentKindsSavedInOneBatchEachStartAtOne()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var period = h.Period.PeriodCount;

        var journal = NewJournal(bank, expense, DateTime.Now);
        var invoice = NewInvoice(receivable, DateTime.Now);
        h.Db.Entries.AddRange(journal, invoice);
        await h.Db.SaveChangesAsync();

        Assert.Equal($"JN0{period}/0001", journal.Number);
        Assert.Equal($"IN0{period}/0001", invoice.Number);
    }
}
