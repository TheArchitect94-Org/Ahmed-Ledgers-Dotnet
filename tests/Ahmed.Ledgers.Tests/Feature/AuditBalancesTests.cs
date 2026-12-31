using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class AuditBalancesTests
{
    private static async Task<Balance> BalanceAsync(Harness h, LedgerDbContext db, decimal rate)
    {
        var currency = await h.CurrencyAsync(context: db);
        var account = await h.AccountAsync(AccountType.Receivable, currency: currency, context: db);
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = currency.Id,
            ExchangeRateId = exchangeRate.Id,
            PeriodId = h.Period.Id,
            EntryDate = new DateTime(DateTime.Now.Year, 1, 1),
            Reference = "opening",
            BalanceType = Side.Debit,
            BalanceValue = 10m,
        };
        db.Balances.Add(balance);
        await db.SaveChangesAsync();
        return balance;
    }

    private static async Task SaveLaterAsync(LedgerDbContext db, Balance balance) =>
        await db.Unscoped<Balance>()
            .Where(b => b.Id == balance.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.CreatedAt, new DateTime(2025, 3, 10, 9, 0, 0))
                .SetProperty(b => b.UpdatedAt, new DateTime(2025, 4, 10, 9, 0, 0)));

    private static async Task<Entry> ClearInvoiceAsync(Harness h, LedgerDbContext db, decimal overBy)
    {
        var client = await h.AccountAsync(AccountType.Receivable, context: db);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 100m));
        await db.PostAsync(invoice);

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = client.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.AddLine(Harness.Line(await h.AccountAsync(AccountType.Bank, context: db), 200m));
        await db.PostAsync(receipt);

        var settlement = new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = receipt.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 100m,
        };
        db.Settlements.Add(settlement);
        await db.SaveChangesAsync();

        await db.Unscoped<Settlement>()
            .Where(a => a.Id == settlement.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Amount, 100m + overBy));

        return await db.Unscoped<Entry>().FirstAsync(t => t.Id == invoice.Id);
    }

    [Fact]
    public async Task CompoundedCandidates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var balance = await BalanceAsync(h, db, 110m);
        await SaveLaterAsync(db, balance);

        var candidates = await db.CompoundedCandidatesAsync();

        Assert.Single(candidates);
        Assert.Equal(balance.Id, candidates[0].Id);
    }

    [Fact]
    public async Task BalancesThatAreNotCandidates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        // Never saved again
        await BalanceAsync(h, db, 110m);

        // A rate of 1 leaves the amount the same
        await SaveLaterAsync(db, await BalanceAsync(h, db, 1m));

        Assert.Empty(await db.CompoundedCandidatesAsync());
    }

    [Fact]
    public async Task OverCleared()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var invoice = await ClearInvoiceAsync(h, db, 0.9m);

        var findings = await db.OverClearedAsync();

        Assert.Single(findings);
        Assert.Equal(invoice.Id, findings[0].Id);
        Assert.Equal(100m, findings[0].Amount);
        Assert.Equal(100.9m, findings[0].Cleared);
    }

    [Fact]
    public async Task FullyClearedIsNotFound()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await ClearInvoiceAsync(h, db, 0m);

        Assert.Empty(await db.OverClearedAsync());
    }

    [Fact]
    public async Task CommandChangesNothing()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var balance = await BalanceAsync(h, db, 110m);
        await SaveLaterAsync(db, balance);
        var invoice = await ClearInvoiceAsync(h, db, 0.9m);

        Assert.Single(await db.CompoundedCandidatesAsync());
        Assert.Single(await db.OverClearedAsync());

        var stored = await db.Unscoped<Balance>().AsNoTracking().FirstAsync(b => b.Id == balance.Id);
        Assert.Equal(1100m, stored.BalanceValue);
        Assert.Equal(100.9m, await db.GetClearedAmountAsync(SettlementTarget.Entry, invoice.Id));
    }

    [Fact]
    public async Task CommandOptions()
    {
        await using var h = await Harness.CreateAsync();

        Assert.Empty(await h.Db.CompoundedCandidatesAsync());
        Assert.Empty(await h.Db.OverClearedAsync());
        await Assert.ThrowsAsync<MissingEntity>(() => h.Db.RequireEntityAsync(999999));

        var balance = await BalanceAsync(h, h.Db, 110m);
        await SaveLaterAsync(h.Db, balance);

        var anonymous = h.AnonymousDb();
        var candidates = await anonymous.CompoundedCandidatesAsync();

        Assert.Single(candidates);
        Assert.Equal(balance.Id, candidates[0].Id);
        Assert.Equal(1100m, (await anonymous.Unscoped<Balance>().AsNoTracking().FirstAsync(b => b.Id == balance.Id)).BalanceValue);
    }
}
