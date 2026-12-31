using System.Security.Cryptography;
using System.Text;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class PublicAccessorTests
{
    [Fact]
    public async Task PostingHashPayloadHashesToTheStoredHash()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var expense = await h.AccountAsync(AccountType.OperatingExpense);

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.Credited = true;
        journal.CurrencyId = h.Currency.Id;
        journal.ExchangeRateId = (await h.ExchangeRateAsync(1m)).Id;
        journal.AddLine(Harness.Line(expense, 200));
        await h.Db.PostAsync(journal);

        var rows = await h.Db.Postings.AsNoTracking()
            .Where(l => l.EntryId == journal.Id)
            .OrderBy(l => l.Id)
            .ToListAsync();
        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            var payload = await h.Db.PostingHashPayloadAsync(row);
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

        // A receipt at 110 and an invoice at 100, so the rate difference is 10 per unit of the settlement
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
        var settlement = new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            ForexAccountId = forex.Id,
            Amount = 100,
        };
        h.Db.Settlements.Add(settlement);
        await h.Db.SaveChangesAsync();

        // Saving the settlement posted the difference once: 10 times 100
        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -1000m }, await h.Db.ClosingBalanceAsync(forex));
        var rowsBefore = await ForexRowsAsync(h, forex.Id);

        await h.Db.PostForexAsync(settlement);

        var rowsAfter = await ForexRowsAsync(h, forex.Id);
        Assert.Equal(rowsBefore.Count + 2, rowsAfter.Count);

        var added = rowsAfter.Skip(rowsBefore.Count).ToList();
        Assert.All(added, row => Assert.Equal(1000m, row.Amount));
        Assert.Equal(added[0].Side == Side.Debit ? Side.Credit : Side.Debit, added[1].Side);
        Assert.Equal(receipt.AccountId, added[0].PostAccountId);
        Assert.Equal(forex.Id, added[0].CounterAccountId);
        Assert.Equal(forex.Id, added[1].PostAccountId);

        Asserts.Balances(new Dictionary<long, decimal> { [h.ReportingCurrencyId] = -2000m }, await h.Db.ClosingBalanceAsync(forex));
    }

    private static async Task<List<Posting>> ForexRowsAsync(Harness h, long forexAccountId) =>
        await h.Db.Postings.AsNoTracking()
            .Where(l => l.PostAccountId == forexAccountId || l.CounterAccountId == forexAccountId)
            .OrderBy(l => l.Id)
            .ToListAsync();
}
