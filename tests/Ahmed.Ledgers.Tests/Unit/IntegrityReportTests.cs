using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class IntegrityReportTests
{
    private static readonly int Year = DateTime.Now.Year;
    private static readonly DateTime Start = new(Year, 1, 1);
    private static readonly DateTime End = new(Year, 12, 31);

    private static Entry Journal(Account bank, Account expense, DateTime date, string? number = null)
    {
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = bank.Id;
        entry.EntryDate = date;
        entry.Narration = "Journal";
        if (number is not null)
        {
            entry.Number = number;
        }

        entry.AddLine(Harness.Line(expense, 50m));
        return entry;
    }

    private static async Task<(Account Bank, Account Expense)> AccountsAsync(Harness h) =>
        (await h.AccountAsync(AccountType.Bank, "Bank"), await h.AccountAsync(AccountType.OperatingExpense, "Expenses"));

    [Fact]
    public async Task ACleanPeriodHasNoGapsAndNoHashFailures()
    {
        await using var h = await Harness.CreateAsync();
        var (bank, expense) = await AccountsAsync(h);
        for (var day = 2; day <= 4; day++)
        {
            await h.Db.PostAsync(Journal(bank, expense, new DateTime(Year, 1, day)));
        }

        var result = await IntegrityReport.GetAsync(h.Db, h.Entity, Start, End);

        Assert.Empty(result.HashFailures);
        Assert.Empty(result.NumberGaps);
    }

    [Fact]
    public async Task DeletingAnEntryInTheMiddleLeavesAGapOfOne()
    {
        await using var h = await Harness.CreateAsync();
        var (bank, expense) = await AccountsAsync(h);
        var first = Journal(bank, expense, new DateTime(Year, 1, 2));
        var second = Journal(bank, expense, new DateTime(Year, 1, 3));
        var third = Journal(bank, expense, new DateTime(Year, 1, 4));
        foreach (var entry in new[] { first, second, third })
        {
            h.Db.Entries.Add(entry);
            await h.Db.SaveChangesAsync();
        }

        h.Db.Remove(second);
        await h.Db.SaveChangesAsync();

        var result = await IntegrityReport.GetAsync(h.Db, h.Entity, Start, End);

        var gap = Assert.Single(result.NumberGaps);
        Assert.Equal(EntryKind.Journal, gap.Kind);
        Assert.Equal(first.Number[..^4], gap.Prefix);
        Assert.Equal(2, gap.From);
        Assert.Equal(2, gap.To);
        Assert.False(gap.Duplicate);
    }

    [Fact]
    public async Task ANumberSetByTheCallerOnAnUnpostedEntrySavesThroughThePipelineAndIsReportedAsDuplicate()
    {
        await using var h = await Harness.CreateAsync();
        var (bank, expense) = await AccountsAsync(h);
        var first = Journal(bank, expense, new DateTime(Year, 1, 2));
        h.Db.Entries.Add(first);
        await h.Db.SaveChangesAsync();
        var second = Journal(bank, expense, new DateTime(Year, 1, 3), first.Number);
        h.Db.Entries.Add(second);
        await h.Db.SaveChangesAsync();

        var result = await IntegrityReport.GetAsync(h.Db, h.Entity, Start, End);

        Assert.Equal(first.Number, second.Number);
        var gap = Assert.Single(result.NumberGaps);
        Assert.True(gap.Duplicate);
        Assert.Equal(1, gap.From);
        Assert.Equal(1, gap.To);
    }

    [Fact]
    public async Task APostedEntryWithoutADocumentIsListed()
    {
        await using var h = await Harness.CreateAsync();
        var (bank, expense) = await AccountsAsync(h);
        var posted = Journal(bank, expense, new DateTime(Year, 1, 5));
        await h.Db.PostAsync(posted);

        var result = await IntegrityReport.GetAsync(h.Db, h.Entity, Start, End);

        Assert.Contains(result.EntriesWithoutDocuments, e => e.Id == posted.Id);
    }

    [Fact]
    public async Task APostingChangedOutsideTheLedgerIsListedAsAHashFailure()
    {
        await using var h = await Harness.CreateAsync();
        var (bank, expense) = await AccountsAsync(h);
        var posted = Journal(bank, expense, new DateTime(Year, 1, 5));
        await h.Db.PostAsync(posted);
        var posting = await h.Db.Postings.AsNoTracking().OrderBy(p => p.Id).FirstAsync(p => p.EntryId == posted.Id);

        await h.Db.Postings.Where(p => p.Id == posting.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Amount, 999m));

        var result = await IntegrityReport.GetAsync(h.Db, h.Entity, Start, End);

        Assert.Equal(new[] { posting.Id }, result.HashFailures);
    }
}
