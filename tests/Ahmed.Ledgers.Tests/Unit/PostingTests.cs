using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class PostingTests
{
    [Fact]
    public async Task PostingRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Main account");
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Line account");

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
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

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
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

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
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

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.ExchangeRateId = rate.Id;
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
        var second = Harness.NewEntry(EntryKind.Journal);
        second.AccountId = account.Id;
        second.EntryDate = DateTime.Now;
        second.Narration = "journal";
        second.ExchangeRateId = rate1.Id;
        second.AddLine(Harness.Line(lineAccount1, 75, 1));
        await h.Db.PostAsync(second);

        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -23272.50m },
            await h.Db.CurrentBalanceAsync(account));
        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -750m, [rate1.CurrencyId] = -75m },
            await h.Db.CurrentBalanceAsync(account, currencyId: rate1.CurrencyId));
    }

    [Fact]
    public async Task PostingHashUsesSeedWhenPreviousRowIsDeleted()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var first = Harness.NewEntry(EntryKind.Journal);
        first.AccountId = bank.Id;
        first.EntryDate = DateTime.Now;
        first.Narration = "first";
        first.AddLine(Harness.Line(revenue, 10));
        await h.Db.PostAsync(first);
        var firstRows = await h.Db.Postings.Where(l => l.EntryId == first.Id).OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, firstRows.Count);

        await h.Db.Postings.IgnoreQueryFilters()
            .Where(l => l.Id == firstRows[1].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, DateTime.Now));

        var second = Harness.NewEntry(EntryKind.Journal);
        second.AccountId = bank.Id;
        second.EntryDate = DateTime.Now;
        second.Narration = "second";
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
        var options = new LedgerOptions { HashSeed = "test-seed" };
        var postingDate = new DateTime(2026, 12, 8);

        Posting Row(long id, long? lineId, long? taxId, Side side, decimal amount, DateTime date, decimal rate = 1m, long? costCentreId = null) => new()
        {
            Id = id,
            EntityId = 1,
            EntryId = 7,
            CurrencyId = 1,
            TaxId = taxId,
            PostAccountId = 3,
            CounterAccountId = 4,
            LineId = lineId,
            PostingDate = date,
            Side = side,
            Amount = amount,
            Rate = rate,
            CostCentreId = costCentreId,
        };

        // A: whole-number amount, no previous row, so the seed is the previous hash
        var a = Row(1, 11, null, Side.Debit, 100m, postingDate);
        const string PayloadA = "accounting-chain/v2|test-seed|1|1|7|2026-12-08T00:00:00|1|11||3|4|D|100.0000|1.0000|";
        Assert.Equal(PayloadA, Poster.HashPayload(options, a, false, null));
        const string HashA = "6f4ac50265cfa90ffda140a08ec1f269000ef1de07900504a4c8f85087332143";
        Assert.Equal(HashA, Poster.ComputeHash(options, a, false, null));

        // B: a tax, a fractional amount, a time of day and a cost centre, chained to A
        var b = Row(2, 12, 5, Side.Credit, 12.5m, new DateTime(2026, 12, 8, 10, 15, 30), costCentreId: 9);
        const string PayloadB = "accounting-chain/v2|6f4ac50265cfa90ffda140a08ec1f269000ef1de07900504a4c8f85087332143|2|1|7|2026-12-08T10:15:30|1|12|5|3|4|C|12.5000|1.0000|9";
        Assert.Equal(PayloadB, Poster.HashPayload(options, b, true, HashA));
        const string HashB = "90f34612b16bb8cc6ec4e3a9cb03c424c677b302267196b780df0b593d0b9bc3";
        Assert.Equal(HashB, Poster.ComputeHash(options, b, true, HashA));

        // C: no tax, no line and no cost centre (all empty in the payload), a repeating decimal rounded to the forex scale, chained to B
        var c = Row(3, null, null, Side.Debit, 1m / 3m, postingDate);
        const string PayloadC = "accounting-chain/v2|90f34612b16bb8cc6ec4e3a9cb03c424c677b302267196b780df0b593d0b9bc3|3|1|7|2026-12-08T00:00:00|1|||3|4|D|0.3333|1.0000|";
        Assert.Equal(PayloadC, Poster.HashPayload(options, c, true, HashB));
        const string HashC = "b515f628c67bf643de9236698ec3654f6bb4b52b8877ca3237c348434f432712";
        Assert.Equal(HashC, Poster.ComputeHash(options, c, true, HashB));

        // D: four decimal places in the amount and a rate, a late time of day, chained to C
        var d = Row(4, 13, 5, Side.Credit, 1234.5678m, new DateTime(2026, 12, 9, 23, 59, 59), rate: 1.25m);
        const string PayloadD = "accounting-chain/v2|b515f628c67bf643de9236698ec3654f6bb4b52b8877ca3237c348434f432712|4|1|7|2026-12-09T23:59:59|1|13|5|3|4|C|1234.5678|1.2500|";
        Assert.Equal(PayloadD, Poster.HashPayload(options, d, true, HashC));
        const string HashD = "30a7f2baf0a4659f4030eb7d416f720cd6615830d1bc3fefd3c84fd3106af516";
        Assert.Equal(HashD, Poster.ComputeHash(options, d, true, HashC));

        // E: a very large amount is written in full, chained to D
        var e = Row(5, 14, null, Side.Debit, 10000000000000000000000000m, postingDate);
        const string PayloadE = "accounting-chain/v2|30a7f2baf0a4659f4030eb7d416f720cd6615830d1bc3fefd3c84fd3106af516|5|1|7|2026-12-08T00:00:00|1|14||3|4|D|10000000000000000000000000.0000|1.0000|";
        Assert.Equal(PayloadE, Poster.HashPayload(options, e, true, HashD));
        Assert.Equal("14c97fbcdd8fac971a2150fa132915ab9e72b9446edeb52e03ae0a6122fd5a59", Poster.ComputeHash(options, e, true, HashD));

        // F: a non ASCII seed, with no previous row
        var f = Row(6, 15, null, Side.Debit, 100m, postingDate);
        var seeded = new LedgerOptions { HashSeed = "sé-seed" };
        const string PayloadF = "accounting-chain/v2|sé-seed|6|1|7|2026-12-08T00:00:00|1|15||3|4|D|100.0000|1.0000|";
        Assert.Equal(PayloadF, Poster.HashPayload(seeded, f, false, null));
        Assert.Equal("9b5d3deba95401c23e186dbba66d82f5cd51a638b78e8af78637eebceb463fcf", Poster.ComputeHash(seeded, f, false, null));
    }

    [Fact]
    public void CostCentreChangesThePostingHash()
    {
        var options = new LedgerOptions { HashSeed = "test-seed" };
        Posting Row(long? costCentreId) => new()
        {
            Id = 1,
            EntityId = 1,
            EntryId = 7,
            CurrencyId = 1,
            PostAccountId = 3,
            CounterAccountId = 4,
            LineId = 11,
            PostingDate = new DateTime(2026, 12, 8),
            Side = Side.Debit,
            Amount = 100m,
            CostCentreId = costCentreId,
        };

        var none = Poster.ComputeHash(options, Row(null), false, null);
        var first = Poster.ComputeHash(options, Row(1), false, null);
        var second = Poster.ComputeHash(options, Row(2), false, null);

        Assert.NotEqual(none, first);
        Assert.NotEqual(first, second);
        Assert.Equal("accounting-chain/v2|test-seed|1|1|7|2026-12-08T00:00:00|1|11||3|4|D|100.0000|1.0000|1", Poster.HashPayload(options, Row(1), false, null));
    }

    [Fact]
    public async Task PreviousRowIsTheHashOfTheRowBeforeInTheSameEntity()
    {
        await using var h = await Harness.CreateAsync();
        var rows = await PostJournalAsync(h);

        Assert.Equal(rows[0].Id + 1, rows[1].Id);

        // The first row of the chain has no predecessor, so its previous field is the seed
        Assert.Equal("test-seed", PreviousField(await h.Db.PostingHashPayloadAsync(rows[0])));

        // A later row uses the stored hash of the row with the id one less
        Assert.Equal(rows[0].Hash, PreviousField(await h.Db.PostingHashPayloadAsync(rows[1])));
        Assert.True(await h.Db.HasIntegrityAsync(rows[0].EntryId));
    }

    [Fact]
    public async Task PreviousRowOfAnotherEntityCountsAsAbsent()
    {
        await using var h = await Harness.CreateAsync();
        var rows = await PostJournalAsync(h);

        var other = new Entity { Name = "Other entity" };
        await using (var anonymous = h.AnonymousDb())
        {
            anonymous.Entities.Add(other);
            await anonymous.SaveChangesAsync();
        }

        await h.Db.Unscoped<Posting>().Where(p => p.Id == rows[0].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.EntityId, other.Id));
        h.Db.ChangeTracker.Clear();

        // The signed in context does not see the predecessor, so the second row takes the seed
        var second = await h.Db.Postings.SingleAsync(p => p.Id == rows[1].Id);
        Assert.Equal("test-seed", PreviousField(await h.Db.PostingHashPayloadAsync(second)));

        // A context with no signed in entity applies no entity check, so the predecessor counts
        await using var anonymousReader = h.AnonymousDb();
        var anonymousSecond = await anonymousReader.Postings.SingleAsync(p => p.Id == rows[1].Id);
        Assert.Equal(rows[0].Hash, PreviousField(await anonymousReader.PostingHashPayloadAsync(anonymousSecond)));
    }

    [Fact]
    public async Task SoftDeletedPreviousRowCountsAsAbsent()
    {
        await using var h = await Harness.CreateAsync();
        var rows = await PostJournalAsync(h);
        Assert.True(await h.Db.HasIntegrityAsync(rows[0].EntryId));

        await h.Db.Unscoped<Posting>().Where(p => p.Id == rows[0].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.DeletedAt, (DateTime?)DateTime.Now));
        h.Db.ChangeTracker.Clear();

        // The soft deleted predecessor is absent, so the chain restarts from the seed
        var second = await h.Db.Postings.SingleAsync(p => p.Id == rows[1].Id);
        Assert.Equal("test-seed", PreviousField(await h.Db.PostingHashPayloadAsync(second)));

        // The stored hash of the second row was computed from the predecessor, so verification now fails
        Assert.False(await h.Db.HasIntegrityAsync(rows[0].EntryId));
    }

    private static async Task<List<Posting>> PostJournalAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Hash bank");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Hash revenue");
        var entry = Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.AccountId = bank.Id;
            e.EntryDate = DateTime.Now;
            e.Narration = "hash chain";
        });
        entry.AddLine(Harness.Line(revenue, 50));
        await h.Db.PostAsync(entry);

        return await h.Db.Postings.OrderBy(p => p.Id).ToListAsync();
    }

    private static string PreviousField(string payload) => payload.Split('|')[1];
}
