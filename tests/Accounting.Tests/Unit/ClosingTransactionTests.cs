using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/ClosingTransactionTest.php. The upstream toString assertions are not ported, as the C# models
/// have no such members.
/// </summary>
public class ClosingTransactionTests
{
    /// <summary>An unposted journal entry against a new bank account of the context's entity.</summary>
    private static async Task<JournalEntry> JournalAsync(AccountingDbContext db, long entityId, long currencyId)
    {
        var account = new Account
        {
            Name = "Journal bank " + Guid.NewGuid().ToString("N")[..6],
            AccountType = AccountType.Bank,
            CurrencyId = currencyId,
            EntityId = entityId,
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            EntityId = entityId,
        };
        db.Add(journal);
        await db.SaveChangesAsync();
        return journal;
    }

    [Fact]
    public async Task ClosingTransactionRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var journal = await JournalAsync(db, h.Entity.Id, h.Currency.Id);
        var period = new ReportingPeriod { CalendarYear = 2025, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(period);
        await db.SaveChangesAsync();

        var closing = new ClosingTransaction { TransactionId = journal.Id, ReportingPeriodId = period.Id, CurrencyId = currency.Id, EntityId = h.Entity.Id };
        db.ClosingTransactions.Add(closing);
        await db.SaveChangesAsync();

        var loaded = await db.ClosingTransactions
            .Include(c => c.Transaction)
            .Include(c => c.ReportingPeriod)
            .Include(c => c.Currency)
            .SingleAsync(c => c.Id == closing.Id);

        Assert.Equal(journal.Id, loaded.Transaction!.Id);
        Assert.Equal(journal.AccountId, loaded.Transaction.AccountId);
        Assert.Equal(period.CalendarYear, loaded.ReportingPeriod!.CalendarYear);
        Assert.Equal(currency.CurrencyCode, loaded.Currency!.CurrencyCode);
    }

    [Fact]
    public async Task ClosingTransactionEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var newEntity = new Entity { Name = "Other entity" };
        h.Db.Entities.Add(newEntity);
        await h.Db.SaveChangesAsync();

        await using var otherDb = h.ContextFor(newEntity.Id);
        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = newEntity.Id };
        otherDb.Currencies.Add(currency);
        await otherDb.SaveChangesAsync();

        // The new entity needs a reporting currency before it can hold accounts
        (await otherDb.Entities.FirstAsync(e => e.Id == newEntity.Id)).CurrencyId = currency.Id;
        await otherDb.SaveChangesAsync();

        var period = new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = newEntity.Id };
        otherDb.ReportingPeriods.Add(period);
        await otherDb.SaveChangesAsync();
        var journal = await JournalAsync(otherDb, newEntity.Id, currency.Id);

        otherDb.ClosingTransactions.Add(new ClosingTransaction
        {
            TransactionId = journal.Id,
            ReportingPeriodId = period.Id,
            CurrencyId = currency.Id,
            EntityId = newEntity.Id,
        });
        await otherDb.SaveChangesAsync();

        Assert.Equal(1, await otherDb.ClosingTransactions.CountAsync());
        Assert.Equal(0, await h.Db.ClosingTransactions.CountAsync());
    }

    [Fact]
    public async Task ClosingTransactionRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var journal = await JournalAsync(db, h.Entity.Id, h.Currency.Id);
        var period = new ReportingPeriod { CalendarYear = 2025, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(period);
        await db.SaveChangesAsync();

        var closing = new ClosingTransaction { TransactionId = journal.Id, ReportingPeriodId = period.Id, CurrencyId = currency.Id, EntityId = h.Entity.Id };
        db.ClosingTransactions.Add(closing);
        await db.SaveChangesAsync();

        db.Remove(closing);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(closing.Id, recycled.RecyclableId);
        Assert.Equal(typeof(ClosingTransaction).FullName, recycled.RecyclableType);
    }
}
