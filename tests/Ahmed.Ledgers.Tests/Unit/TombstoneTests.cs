using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class TombstoneTests
{
    [Fact]
    public async Task TombstoneRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var currency = await h.CurrencyAsync(context: db);

        db.Remove(currency);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(currency.Id, recycled.SubjectId);
        Assert.Equal(typeof(Currency).FullName, recycled.SubjectType);
        Assert.Equal("test-user", recycled.UserId);

        // The recyclable is soft deleted, so only a query that ignores the soft delete filter finds it
        var recyclable = await db.Currencies.IgnoreQueryFilters().SingleAsync(c => c.Id == recycled.SubjectId);
        Assert.Equal(currency.Id, recyclable.Id);
    }

    [Fact]
    public async Task TombstoneEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = new Entity { Name = "Other entity" };

        await using (var anonymous = h.AnonymousDb())
        {
            anonymous.Entities.Add(other);
            await anonymous.SaveChangesAsync();

            for (var i = 1; i <= 3; i++)
            {
                anonymous.Tombstones.Add(new Tombstone
                {
                    EntityId = other.Id,
                    SubjectId = i,
                    SubjectType = typeof(Account).FullName ?? "",
                });
            }

            await anonymous.SaveChangesAsync();
        }

        Assert.Equal(0, await h.Db.Tombstones.CountAsync());

        await using var otherDb = h.ContextFor(other.Id);
        Assert.Equal(3, await otherDb.Tombstones.CountAsync());
    }

    [Fact]
    public async Task ObjectRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable, context: db);

        // Soft delete
        db.Remove(account);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(account.Id, recycled.SubjectId);
        Assert.Equal(typeof(Account).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(account.DeletedAt);

        // Force delete: the record is destroyed, and is not recycled
        await db.ForceDeleteAsync(account);

        Assert.Equal(0, await db.Accounts.CountAsync());
        Assert.Equal(1, await db.Accounts.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
        Assert.Empty(await db.Tombstones.ToListAsync());

        // A destroyed record cannot be restored
        Assert.False(await db.RestoreAsync(account));
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
    }

    [Fact]
    public async Task RestoreFindsATombstoneWrittenWithTheLegacyName()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable, context: db);
        db.Remove(account);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        recycled.SubjectType = "Accounting.Models.Account";
        await db.SaveChangesAsync();

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(account.DeletedAt);
    }

    [Fact]
    public async Task RestoreFindsAnEntryTombstoneWrittenWithTheLegacyName()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Bank, context: db);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        db.Entries.Add(entry);
        await db.SaveChangesAsync();

        db.Remove(entry);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        recycled.SubjectType = "Accounting.Models.Entry";
        await db.SaveChangesAsync();

        Assert.True(await db.RestoreAsync(entry));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(entry.DeletedAt);
    }

    [Fact]
    public async Task RestoreIgnoresATombstoneWithAnUnrelatedName()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable, context: db);
        db.Remove(account);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        recycled.SubjectType = "Other.Models.Account";
        await db.SaveChangesAsync();

        await db.RestoreAsync(account);

        var remaining = await db.Tombstones.SingleAsync();
        Assert.Equal(recycled.Id, remaining.Id);
        Assert.Equal("Other.Models.Account", remaining.SubjectType);
    }

    [Fact]
    public async Task LegacySubjectTypesAreRewrittenInACustomPrefixTable()
    {
        await using var h = await Harness.CreateAsync(o => o.TablePrefix = "ledger_");
        h.Db.Tombstones.AddRange(
            new Tombstone { EntityId = h.Entity.Id, SubjectId = 1, SubjectType = "Accounting.Entries.SalesInvoice" },
            new Tombstone { EntityId = h.Entity.Id, SubjectId = 2, SubjectType = "Accounting.Entries.JournalEntry" },
            new Tombstone { EntityId = h.Entity.Id, SubjectId = 3, SubjectType = typeof(Account).FullName ?? "" });
        await h.Db.SaveChangesAsync();

        var changed = await Tombstones.RewriteLegacySubjectTypesAsync(h.Db);

        Assert.Equal(2, changed);
        await using var reader = h.ContextFor(h.Entity.Id);
        var rows = await reader.Tombstones.AsNoTracking().OrderBy(t => t.SubjectId).ToListAsync();
        Assert.Equal(new[] { "Accounting.Models.Entry", "Accounting.Models.Entry", typeof(Account).FullName }, rows.Select(t => t.SubjectType));

        await using var command = h.Db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'accounting_tombstones'";
        Assert.Equal(0L, (long)(await command.ExecuteScalarAsync())!);
    }
}
