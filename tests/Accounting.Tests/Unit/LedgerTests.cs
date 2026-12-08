using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/LedgerTest.php.</summary>
public class LedgerTests
{
    [Fact]
    public async Task LedgerRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Main account");
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue, "Line account");

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        var lineItem = Harness.LineItem(lineAccount, 50);
        transaction.AddLineItem(lineItem);
        await h.Db.PostAsync(transaction);

        var ledger = await h.Db.Ledgers.Where(l => l.EntryType == EntryType.Credit).OrderBy(l => l.Id).FirstAsync();
        var loaded = await h.Db.Transactions.FirstAsync(t => t.Id == ledger.TransactionId);
        Assert.Equal(transaction.TransactionNo, loaded.TransactionNo);

        var postAccount = await h.Db.Accounts.FirstAsync(a => a.Id == ledger.PostAccountId);
        var folioAccount = await h.Db.Accounts.FirstAsync(a => a.Id == ledger.FolioAccountId);
        Assert.Equal(account.Name, postAccount.Name);
        Assert.Equal(lineAccount.Name, folioAccount.Name);
        Assert.Equal(lineItem.Id, ledger.LineItemId);
    }

    [Fact]
    public async Task LedgerZeroRatedVat()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var lineAccount = await h.AccountAsync(AccountType.OperatingRevenue);

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        var lineItem = Harness.LineItem(lineAccount, 50, 1);
        var zeroRated = await h.VatAsync(0);
        lineItem.AddVat(zeroRated);
        transaction.AddLineItem(lineItem);
        await h.Db.PostAsync(transaction);

        Assert.Null(zeroRated.AccountId);
        Assert.Equal(2, await h.Db.Ledgers.CountAsync(l => l.TransactionId == transaction.Id));
        Assert.Equal(0, await h.Db.Ledgers.CountAsync(l => l.VatId == zeroRated.Id));
        Assert.Equal(50m, await h.Db.GetAmountAsync(transaction));
    }

    [Fact]
    public async Task LedgerAccountContribution()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        transaction.AddLineItem(Harness.LineItem(lineAccount1, 75, 1));
        transaction.AddLineItem(Harness.LineItem(lineAccount2, 120, 1));
        await h.Db.PostAsync(transaction);

        Assert.Equal(195m, await h.Db.GetAmountAsync(transaction));
        Assert.Equal(75m, await h.Db.ContributionAsync(lineAccount1, transaction.Id));
        Assert.Equal(120m, await h.Db.ContributionAsync(lineAccount2, transaction.Id));
    }

    [Fact]
    public async Task LedgerAccountBalance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Inventory);
        var now = DateTime.Now;
        for (var i = 0; i < 3; i++)
        {
            await h.LedgerAsync(account, EntryType.Debit, 50, now);
        }

        for (var i = 0; i < 2; i++)
        {
            await h.LedgerAsync(account, EntryType.Credit, 95, now);
        }

        var local = await h.Db.CurrentBalanceAsync(account, new DateTime(now.Year, 1, 1), now);
        Assert.Equal(-40m, local[h.ReportingCurrencyId]);
    }

    [Fact]
    public async Task LedgerForeignCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable, "Main");
        var lineAccount1 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 1");
        var lineAccount2 = await h.AccountAsync(AccountType.OperatingRevenue, "Line 2");
        var rate = await h.ExchangeRateAsync(105);

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate.Id };
        var lineItem1 = Harness.LineItem(lineAccount1, 75, 1);
        lineItem1.AddVat(await h.VatAsync(10));
        transaction.AddLineItem(lineItem1);
        var lineItem2 = Harness.LineItem(lineAccount2, 120, 1);
        lineItem2.AddVat(await h.VatAsync(10));
        transaction.AddLineItem(lineItem2);
        await h.Db.PostAsync(transaction);

        Assert.Equal(214.50m, await h.Db.GetAmountAsync(transaction));
        Assert.Equal(7875m, await h.Db.ContributionAsync(lineAccount1, transaction.Id));
        Assert.Equal(12600m, await h.Db.ContributionAsync(lineAccount2, transaction.Id));
        Assert.Equal(75m, await h.Db.ContributionAsync(lineAccount1, transaction.Id, rate.CurrencyId));
        Assert.Equal(120m, await h.Db.ContributionAsync(lineAccount2, transaction.Id, rate.CurrencyId));

        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22522.50m },
            await h.Db.CurrentBalanceAsync(account));
        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -22522.50m, [rate.CurrencyId] = -214.50m },
            await h.Db.CurrentBalanceAsync(account, currencyId: rate.CurrencyId));

        var rate1 = await h.ExchangeRateAsync(10);
        var second = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", ExchangeRateId = rate1.Id };
        second.AddLineItem(Harness.LineItem(lineAccount1, 75, 1));
        await h.Db.PostAsync(second);

        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -23272.50m },
            await h.Db.CurrentBalanceAsync(account));
        Asserts.Balances(
            new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -750m, [rate1.CurrencyId] = -75m },
            await h.Db.CurrentBalanceAsync(account, currencyId: rate1.CurrencyId));
    }

    // Vectors computed from upstream's Ledger::hashed() and hash() with PHP 8.4: the fields of each row imploded with no
    // separator (floats as PHP prints them), the previous hash (or the seed "test-seed" for the first row), utf8_encode, and
    // sha256. Row A is the first row; B to E chain to the row before them; F has a non-ASCII seed.
    private const string VectorA = "385b31bf787b605b38557d9b12489a7a036eddbf98ceb85f52aaaf3d42f25ec6";
    private const string VectorB = "2d4b0f8dc9787329e88435bb01b264893e4aa5db5cb8a90cefa001cdced20c98";
    private const string VectorC = "7d17c60dd27ad935c0a4d8cd960eb63613280786204fe129bec79b3a961d25a9";
    private const string VectorD = "51a9b5502128021063a2a154d9a9c74178aca6ec5f0d78ab6f914a776b088817";
    private const string VectorE = "bc30b09766dc5a8899cd967b14ffa5a3639afb2c640110664bd2d89d4a26d320";
    private const string VectorF = "9bbf227a74f364fe3c89f40a95e086edac59d55d11a693fe56f29ebefc035e18";

    [Fact]
    public async Task LedgerHashUsesSeedWhenPreviousRowIsDeleted()
    {
        // Upstream finds the row with id minus one through its soft delete scope, so a deleted predecessor counts as absent.
        // Each posting makes two rows (post and folio): the second row of the first posting is deleted, so the first row of
        // the second posting has no visible predecessor and chains to the seed, and its folio row chains to it.
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var first = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "first" };
        first.AddLineItem(Harness.LineItem(revenue, 10));
        await h.Db.PostAsync(first);
        var firstRows = await h.Db.Ledgers.Where(l => l.TransactionId == first.Id).OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, firstRows.Count);

        await h.Db.Ledgers.IgnoreQueryFilters()
            .Where(l => l.Id == firstRows[1].Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.DeletedAt, DateTime.Now));

        var second = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "second" };
        second.AddLineItem(Harness.LineItem(revenue, 20));
        await h.Db.PostAsync(second);
        var rows = await h.Db.Ledgers.Where(l => l.TransactionId == second.Id).OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, rows.Count);

        Assert.Equal(LedgerPoster.ComputeHash(h.Options, rows[0], false, null), rows[0].Hash);
        Assert.Equal(LedgerPoster.ComputeHash(h.Options, rows[1], true, rows[0].Hash), rows[1].Hash);
        Assert.True(await h.Db.HasIntegrityAsync(second.Id));
    }

    [Fact]
    public async Task LedgerAddedDirectlyIsHashed()
    {
        // As upstream's Ledger::save hashes every row it saves, a row added without posting also gets its hash and verifies
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var ledger = await h.LedgerAsync(account, EntryType.Debit, 10, DateTime.Now);

        Assert.False(string.IsNullOrEmpty(ledger.Hash));
        Assert.True(await h.Db.HasIntegrityAsync(ledger.TransactionId));
    }

    [Fact]
    public void LedgerHashMatchesUpstreamVectors()
    {
        var options = new AccountingOptions { HashSeed = "test-seed" };
        var postingDate = new DateTime(2026, 12, 8);
        var createdAt = new DateTime(2026, 12, 8, 10, 15, 30);

        Ledger Row(long? vatId, long? lineItemId, EntryType entryType, decimal amount) => new()
        {
            EntityId = 1,
            TransactionId = 7,
            CurrencyId = 1,
            VatId = vatId,
            PostAccountId = 3,
            FolioAccountId = 4,
            LineItemId = lineItemId,
            PostingDate = postingDate,
            EntryType = entryType,
            Amount = amount,
            CreatedAt = createdAt,
        };

        // A: whole-number amount, no previous row, so the seed is the previous hash
        var a = Row(null, 11, EntryType.Debit, 100m);
        var hashA = LedgerPoster.ComputeHash(options, a, false, null);
        Assert.Equal(VectorA, hashA);

        // B: a VAT, a fractional amount, chained to A
        var b = Row(5, 12, EntryType.Credit, 12.5m);
        var hashB = LedgerPoster.ComputeHash(options, b, true, hashA);
        Assert.Equal(VectorB, hashB);

        // C: no VAT and no line item (both empty in the payload), a repeating decimal, chained to B
        var c = Row(null, null, EntryType.Debit, 1m / 3m);
        var hashC = LedgerPoster.ComputeHash(options, c, true, hashB);
        Assert.Equal(VectorC, hashC);

        // D: four decimal places, chained to C
        var d = Row(5, 13, EntryType.Credit, 1234.5678m);
        Assert.Equal(VectorD, LedgerPoster.ComputeHash(options, d, true, hashC));

        // E: an amount that PHP prints in exponent form, chained to D
        var e = Row(null, 14, EntryType.Debit, 10000000000000000000000000m);
        Assert.Equal(VectorE, LedgerPoster.ComputeHash(options, e, true, VectorD));

        // F: a non-ASCII seed, which upstream's utf8_encode encodes a second time
        var f = Row(null, 15, EntryType.Debit, 100m);
        var seeded = new AccountingOptions { HashSeed = "sé-seed" };
        Assert.Equal(VectorF, LedgerPoster.ComputeHash(seeded, f, false, null));
    }
}
