using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class TranslationTests
{
    private static async Task<Entry> JournalAsync(LedgerDbContext db, long entityId, long currencyId)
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

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.EntityId = entityId;
        db.Add(journal);
        await db.SaveChangesAsync();
        return journal;
    }

    [Fact]
    public async Task TranslationRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var journal = await JournalAsync(db, h.Entity.Id, h.Currency.Id);
        var period = new Period { CalendarYear = 2025, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(period);
        await db.SaveChangesAsync();

        var closing = new Translation { EntryId = journal.Id, PeriodId = period.Id, CurrencyId = currency.Id, EntityId = h.Entity.Id };
        db.Translations.Add(closing);
        await db.SaveChangesAsync();

        var loaded = await db.Translations
            .Include(c => c.Entry)
            .Include(c => c.Period)
            .Include(c => c.Currency)
            .SingleAsync(c => c.Id == closing.Id);

        Assert.Equal(journal.Id, loaded.Entry!.Id);
        Assert.Equal(journal.AccountId, loaded.Entry.AccountId);
        Assert.Equal(period.CalendarYear, loaded.Period!.CalendarYear);
        Assert.Equal(currency.CurrencyCode, loaded.Currency!.CurrencyCode);
    }

    [Fact]
    public async Task TranslationEntityScope()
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

        var period = new Period { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = newEntity.Id };
        otherDb.Periods.Add(period);
        await otherDb.SaveChangesAsync();
        var journal = await JournalAsync(otherDb, newEntity.Id, currency.Id);

        otherDb.Translations.Add(new Translation
        {
            EntryId = journal.Id,
            PeriodId = period.Id,
            CurrencyId = currency.Id,
            EntityId = newEntity.Id,
        });
        await otherDb.SaveChangesAsync();

        Assert.Equal(1, await otherDb.Translations.CountAsync());
        Assert.Equal(0, await h.Db.Translations.CountAsync());
    }

    [Fact]
    public async Task TranslationRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);
        var journal = await JournalAsync(db, h.Entity.Id, h.Currency.Id);
        var period = new Period { CalendarYear = 2025, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(period);
        await db.SaveChangesAsync();

        var closing = new Translation { EntryId = journal.Id, PeriodId = period.Id, CurrencyId = currency.Id, EntityId = h.Entity.Id };
        db.Translations.Add(closing);
        await db.SaveChangesAsync();

        db.Remove(closing);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(closing.Id, recycled.SubjectId);
        Assert.Equal(typeof(Translation).FullName, recycled.SubjectType);
    }
}
