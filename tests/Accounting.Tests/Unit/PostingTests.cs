using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Entries;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

public class PostingTests
{
    [Fact]
    public async Task PostingRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Main account");
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Line account");

        var entry = new JournalEntry { AccountId = account.Id, EntryDate = DateTime.Now, Narration = "journal" };
        var entryLine = Harness.Line(lineAccount, 50);
        entry.AddLine(entryLine);
        await h.Db.PostAsync(entry);

        var posting = await h.Db.Postings.Where(l => l.Side == Side.Credit).OrderBy(l => l.Id).FirstAsync();
        var loaded = await h.Db.Entries.FirstAsync(t => t.Id == posting.EntryId);
        Assert.Equal(entry.Number, loaded.Number);

        var postAccount = await h.Db.Accounts.FirstAsync(a => a.Id == posting.PostAccountId);
        var counterAccount = await h.Db.Accounts.FirstAsync(a => a.Id == posting.CounterAccountId);
        Assert.Equal(account.Name, postAccount.Name);
        Assert.Equal(lineAccount.Name, counterAccount.Name);
        Assert.Equal(entryLine.Id, posting.LineId);
    }

    [Fact]
    public async Task PostingZeroRatedTax()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);

        var entry = new JournalEntry { AccountId = account.Id, EntryDate = DateTime.Now, Narration = "journal" };
        var entryLine = Harness.Line(lineAccount, 50, 1);
        var zeroRated = await h.TaxAsync(0);
        entryLine.AddTax(zeroRated);
        entry.AddLine(entryLine);
        await h.Db.PostAsync(entry);

        Assert.Null(zeroRated.AccountId);
        Assert.Equal(2, await h.Db.Postings.CountAsync(l => l.EntryId == entry.Id));
        Assert.Equal(0, await h.Db.Postings.CountAsync(l => l.TaxId == zeroRated.Id));
        Assert.Equal(50m, await h.Db.GetAmountAsync(entry));
    }

    [Fact]
    public async Task PostingAccountContribution()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");

        var entry = new JournalEntry { AccountId = account.Id, EntryDate = DateTime.Now, Narration = "journal" };
        entry.AddLine(Harness.Line(lineAccount1, 75, 1));
        entry.AddLine(Harness.Line(lineAccount2, 120, 1));
        await h.Db.PostAsync(entry);

        Assert.Equal(195m, await h.Db.GetAmountAsync(entry));
        Assert.Equal(75m, await h.Db.ContributionAsync(lineAccount1, entry.Id));
        Assert.Equal(120m, await h.Db.ContributionAsync(lineAccount2, entry.Id));
    }

    [Fact]
    public async Task PostingAccountBalance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Inventory);
        var now = DateTime.Now;
        for (var i = 0; i < 3; i++)
        {
            await h.PostingAsync(account, Side.Debit, 50, now);
        }

        for (var i = 0; i < 2; i++)
        {
            await h.PostingAsync(account, Side.Credit, 95, now);
        }

        var local = await h.Db.CurrentBalanceAsync(account, new DateTime(now.Year, 1, 1), now);
        Assert.Equal(-40m, local[h.ReportingCurrencyId]);
    }

    [Fact]
    public async Task PostingForeignCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable, "Main");
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var rate = await h.ExchangeRateAsync(105);

        var entry = new JournalEntry { AccountId = account.Id, EntryDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate.Id };
        var entryLine1 = Harness.Line(lineAccount1, 75, 1);
        entryLine1.AddTax(await h.TaxAsync(10));
        entry.AddLine(entryLine1);
        var entryLine2 = Harness.Line(lineAccount2, 120, 1);
        entryLine2.AddTax(await h.TaxAsync(10));
        entry.AddLine(entryLine2);
        await h.Db.PostAsync(entry);

        Assert.Equal(214.50m, await h.Db.GetAmountAsync(entry));
        Assert.Equal(7875m, await h.Db.ContributionAsync(lineAccount1, entry.Id));
        Assert.Equal(12600m, await h.Db.ContributionAsync(lineAccount2, entry.Id));
        Assert.Equal(75m, await h.Db.ContributionAsync(lineAccount1, entry.Id, rate.CurrencyId));
        Assert.Equal(120m, await h.Db.ContributionAsync(lineAccount2, entry.Id, rate.CurrencyId));

        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22522.50m },
            await h.Db.CurrentBalanceAsync(account));
        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22522.50m, [rate.CurrencyId] = -214.50m },
            await h.Db.CurrentBalanceAsync(account, currencyId: rate.CurrencyId));

        var rate1 = await h.ExchangeRateAsync(10);
        var second = new JournalEntry { AccountId = account.Id, EntryDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate1.Id };
        second.AddLine(Harness.Line(lineAccount1, 75, 1));
        await h.Db.PostAsync(second);

        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -23272.50m },
            await h.Db.CurrentBalanceAsync(account));
        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -750m, [rate1.CurrencyId] = -75m },
            await h.Db.CurrentBalanceAsync(account, currencyId: rate1.CurrencyId));
    }

    private const string VectorA = "385b31bf787b605b38557d9b12489a7a036eddbf98ceb85f52aaaf3d42f25ec6";
    private const string VectorB = "2d4b0f8dc9787329e88435bb01b264893e4aa5db5cb8a90cefa001cdced20c98";
    private const string VectorC = "7d17c60dd27ad935c0a4d8cd960eb63613280786204fe129bec79b3a961d25a9";
    private const string VectorD = "51a9b5502128021063a2a154d9a9c74178aca6ec5f0d78ab6f914a776b088817";
    private const string VectorE = "bc30b09766dc5a8899cd967b14ffa5a3639afb2c640110664bd2d89d4a26d320";
    private const string VectorF = "9bbf227a74f364fe3c89f40a95e086edac59d55d11a693fe56f29ebefc035e18";

    [Fact]
    public async Task PostingHashUsesSeedWhenPreviousRowIsDeleted()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var first = new JournalEntry { AccountId = bank.Id, EntryDate = DateTime.Now, Narration = "first" };
        first.AddLine(Harness.Line(revenue, 10));
        await h.Db.PostAsync(first);
        var firstRows = await h.Db.Postings.Where(l => l.EntryId == first.Id).OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, firstRows.Count);

        await h.Db.Postings.IgnoreQueryFilters()
            .Where(l => l.Id == firstRows[1].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, DateTime.Now));

        var second = new JournalEntry { AccountId = bank.Id, EntryDate = DateTime.Now, Narration = "second" };
        second.AddLine(Harness.Line(revenue, 20));
        await h.Db.PostAsync(second);
        var rows = await h.Db.Postings.Where(l => l.EntryId == second.Id).OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, rows.Count);

        Assert.Equal(Poster.ComputeHash(h.Options, rows[0], false, null), rows[0].Hash);
        Assert.Equal(Poster.ComputeHash(h.Options, rows[1], true, rows[0].Hash), rows[1].Hash);
        Assert.True(await h.Db.HasIntegrityAsync(second.Id));
    }

    [Fact]
    public async Task PostingAddedDirectlyIsHashed()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var posting = await h.PostingAsync(account, Side.Debit, 10, DateTime.Now);

        Assert.False(string.IsNullOrEmpty(posting.Hash));
        Assert.True(await h.Db.HasIntegrityAsync(posting.EntryId));
    }

    [Fact]
    public void PostingHashMatchesKnownVectors()
    {
        var options = new AccountingOptions { HashSeed = "test-seed" };
        var postingDate = new DateTime(2026, 12, 8);
        var createdAt = new DateTime(2026, 12, 8, 10, 15, 30);

        Posting Row(long? taxId, long? lineId, Side side, decimal amount) => new()
        {
            EntityId = 1,
            EntryId = 7,
            CurrencyId = 1,
            TaxId = taxId,
            PostAccountId = 3,
            CounterAccountId = 4,
            LineId = lineId,
            PostingDate = postingDate,
            Side = side,
            Amount = amount,
            CreatedAt = createdAt,
        };

        // A: whole-number amount, no previous row, so the seed is the previous hash
        var a = Row(null, 11, Side.Debit, 100m);
        var hashA = Poster.ComputeHash(options, a, false, null);
        Assert.Equal(VectorA, hashA);

        // B: a tax, a fractional amount, chained to A
        var b = Row(5, 12, Side.Credit, 12.5m);
        var hashB = Poster.ComputeHash(options, b, true, hashA);
        Assert.Equal(VectorB, hashB);

        // C: no tax and no line (both empty in the payload), a repeating decimal, chained to B
        var c = Row(null, null, Side.Debit, 1m / 3m);
        var hashC = Poster.ComputeHash(options, c, true, hashB);
        Assert.Equal(VectorC, hashC);

        // D: four decimal places, chained to C
        var d = Row(5, 13, Side.Credit, 1234.5678m);
        Assert.Equal(VectorD, Poster.ComputeHash(options, d, true, hashC));

        var e = Row(null, 14, Side.Debit, 10000000000000000000000000m);
        Assert.Equal(VectorE, Poster.ComputeHash(options, e, true, VectorD));

        var f = Row(null, 15, Side.Debit, 100m);
        var seeded = new AccountingOptions { HashSeed = "sé-seed" };
        Assert.Equal(VectorF, Poster.ComputeHash(seeded, f, false, null));
    }
}
