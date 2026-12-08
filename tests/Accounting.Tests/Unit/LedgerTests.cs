using Accounting;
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
}
