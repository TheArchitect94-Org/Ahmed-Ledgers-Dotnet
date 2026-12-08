using System.Security.Cryptography;
using System.Text;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>The public accessors over the posting internals: the ledger hash payload and the forex posting.</summary>
public class PublicAccessorTests
{
    [Fact]
    public async Task LedgerHashPayloadHashesToTheStoredHash()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);

        var journal = new JournalEntry
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Credited = true,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id,
        };
        journal.AddLineItem(Harness.LineItem(expense, 200));
        await h.Db.PostAsync(journal);

        var rows = await h.Db.Ledgers.AsNoTracking()
            .Where(l => l.TransactionId == journal.Id)
            .OrderBy(l => l.Id)
            .ToListAsync();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var payload = await h.Db.LedgerHashPayloadAsync(row);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();

            Assert.Equal(row.Hash, hash);
        }
    }

    [Fact]
    public async Task PostForexPostsTheRealisedGainRows()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var currency = await h.CurrencyAsync();
        var bank = await h.AccountAsync(AccountType.Bank, "Bank", currency);

        // A receipt at 110 and an invoice at 100, so the rate difference is 10 per unit of the assignment
        var receipt = new ClientReceipt
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(110m)).Id,
            CurrencyId = currency.Id,
        };
        receipt.AddLineItem(Harness.LineItem(bank, 100));
        await h.Db.PostAsync(receipt);

        var invoice = new ClientInvoice
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            ExchangeRateId = (await h.ExchangeRateAsync(100m)).Id,
            CurrencyId = currency.Id,
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 100));
        await h.Db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex");
        var assignment = new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
            ForexAccountId = forex.Id,
            Amount = 100,
        };
        h.Db.Assignments.Add(assignment);
        await h.Db.SaveChangesAsync();

        // Saving the assignment posted the difference once: 10 times 100
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -1000m }, await h.Db.ClosingBalanceAsync(forex));
        var rowsBefore = await ForexRowsAsync(h, forex.Id);

        await h.Db.PostForexAsync(assignment);

        var rowsAfter = await ForexRowsAsync(h, forex.Id);
        Assert.Equal(rowsBefore.Count + 2, rowsAfter.Count);

        var added = rowsAfter.Skip(rowsBefore.Count).ToList();
        Assert.All(added, row => Assert.Equal(1000m, row.Amount));
        Assert.Equal(added[0].EntryType == EntryType.Debit ? EntryType.Credit : EntryType.Debit, added[1].EntryType);
        Assert.Equal(receipt.AccountId, added[0].PostAccountId);
        Assert.Equal(forex.Id, added[0].FolioAccountId);
        Assert.Equal(forex.Id, added[1].PostAccountId);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -2000m }, await h.Db.ClosingBalanceAsync(forex));
    }

    private static async Task<List<Ledger>> ForexRowsAsync(Harness h, long forexAccountId) =>
        await h.Db.Ledgers.AsNoTracking()
            .Where(l => l.PostAccountId == forexAccountId || l.FolioAccountId == forexAccountId)
            .OrderBy(l => l.Id)
            .ToListAsync();
}
