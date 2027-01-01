using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntryTests
{
    private static async Task<Entry> JournalAsync(Harness h, Account account, decimal amount, bool credited = true, bool post = true)
    {
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.Credited = credited;
        journal.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), amount));
        if (post)
        {
            await h.Db.PostAsync(journal);
        }
        else
        {
            h.Db.Entries.Add(journal);
            await h.Db.SaveChangesAsync();
        }

        return journal;
    }

    private static async Task<Tax> NamedTaxAsync(Harness h, decimal rate, string code, string name)
    {
        var control = await h.AccountAsync(AccountType.Control);
        var tax = new Tax { Name = name, Code = code, Rate = rate, AccountId = control.Id };
        h.Db.Taxes.Add(tax);
        await h.Db.SaveChangesAsync();
        return tax;
    }

    private static async Task SettleAsync(Harness h, Entry entry, Entry cleared, decimal amount)
    {
        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = entry.Id,
            TargetId = cleared.Id,
            TargetType = SettlementTarget.Entry,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();

        anonymous.Periods.Add(new Period { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = other.Id });
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Fact]
    public async Task EntryRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(1m, currency);
        var account = await h.AccountAsync(AccountType.OperatingExpense);

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.CurrencyId = currency.Id;
        entry.ExchangeRateId = rate.Id;
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 100m));
        await h.Db.PostAsync(entry);

        var cleared = Harness.NewEntry(EntryKind.Journal);
        cleared.AccountId = account.Id;
        cleared.EntryDate = DateTime.Now;
        cleared.Narration = "cleared";
        cleared.Credited = false;
        cleared.CurrencyId = currency.Id;
        cleared.ExchangeRateId = rate.Id;
        cleared.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 50m));
        await h.Db.PostAsync(cleared);

        for (var i = 0; i < 5; i++)
        {
            await SettleAsync(h, entry, cleared, 10m);
        }

        var loaded = await h.Db.Entries
            .Include(t => t.Currency)
            .Include(t => t.Account)
            .Include(t => t.ExchangeRate)
            .SingleAsync(t => t.Id == entry.Id);
        Assert.Equal(currency.Name, loaded.Currency!.Name);
        Assert.Equal(account.Name, loaded.Account!.Name);
        Assert.Equal(rate.Rate, loaded.ExchangeRate!.Rate);
        Assert.Equal(account.Id, (await h.Db.Postings.Where(l => l.EntryId == entry.Id).OrderBy(l => l.Id).FirstAsync()).PostAccountId);
        Assert.Equal(5, await h.Db.Settlements.CountAsync(a => a.EntryId == entry.Id));

        var amount = await h.Db.GetAmountAsync(entry);
        Assert.Equal($"Journal Entry: {entry.Number} for 100.00", Labels.Entry(h.Options, loaded, amount, withType: true));
        Assert.Equal($"{entry.Number} for 100.00", Labels.Entry(h.Options, loaded, amount));
    }

    [Fact]
    public async Task EntryEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        // Three journal entries saved for the other entity, which has its own account in its own currency
        await using var otherDb = h.ContextFor(other.Id);
        var account = new Account { Name = "Other bank", AccountType = AccountType.Bank, CurrencyId = other.CurrencyId!.Value, EntityId = other.Id };
        otherDb.Accounts.Add(account);
        await otherDb.SaveChangesAsync();
        for (var i = 0; i < 3; i++)
        {
            otherDb.Entries.Add(Harness.NewEntry(EntryKind.Journal, e =>
            {
                e.AccountId = account.Id;
                e.EntryDate = DateTime.Now;
                e.Narration = "journal";
                e.EntityId = other.Id;
            }));
        }

        await otherDb.SaveChangesAsync();

        Assert.Equal(3, await otherDb.Entries.CountAsync());
        Assert.Equal(0, await h.Db.Entries.CountAsync());
    }

    [Fact]
    public async Task EntryRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Bank);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        var line = Harness.Line(await h.AccountAsync(AccountType.Control), 50m);
        line.AddTax(await h.TaxAsync(0m));
        entry.AddLine(line);
        db.Entries.Add(entry);
        await db.SaveChangesAsync();

        db.Remove(entry);
        await db.SaveChangesAsync();

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(entry.Id, recycled.SubjectId);
        Assert.Equal(typeof(Entry).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(entry));
        Assert.Empty(await db.Tombstones.ToListAsync());
        Assert.Null(entry.DeletedAt);

        // Force delete: the entry is destroyed, and cannot be restored
        await db.ForceDeleteAsync(entry);
        Assert.Empty(await db.Entries.ToListAsync());
        Assert.Equal(1, await db.Entries.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(entry.DeletedAt);
        Assert.NotNull(entry.DestroyedAt);
        Assert.False(await db.RestoreAsync(entry));

        // A posted entry cannot be deleted
        var posted = await JournalAsync(h, account, 50m);
        db.Remove(posted);
        var error = await Assert.ThrowsAsync<PostedEntry>(() => db.SaveChangesAsync());
        Assert.Equal("Cannot delete a posted Entry", error.Message);
    }

    [Fact]
    public async Task AChangeToThePostedFieldsOfAnEntryIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var posted = await JournalAsync(h, account, 50m);
        var other = await h.AccountAsync(AccountType.CurrentAsset);

        var changes = new (string Field, Action<Entry> Change)[]
        {
            (nameof(Entry.AccountId), e => e.AccountId = other.Id),
            (nameof(Entry.EntryDate), e => e.EntryDate = e.EntryDate.AddHours(-1)),
            (nameof(Entry.MainAccountAmount), e => e.MainAccountAmount += 1m),
            (nameof(Entry.Credited), e => e.Credited = !e.Credited),
            (nameof(Entry.Number), e => e.Number = "JN01/9999"),
            (nameof(Entry.PartyId), e => e.PartyId = 987654),
            (nameof(Entry.CostCentreId), e => e.CostCentreId = 987654),
            (nameof(Entry.CurrencyId), e => e.CurrencyId += 1),
            (nameof(Entry.ExchangeRateId), e => e.ExchangeRateId += 1),
        };

        foreach (var (field, change) in changes)
        {
            h.Db.ChangeTracker.Clear();
            var entry = await h.Db.Entries.SingleAsync(e => e.Id == posted.Id);
            change(entry);

            var error = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.SaveChangesAsync());
            Assert.True(error.Message == "Cannot change a posted Entry", field);
        }
    }

    [Fact]
    public async Task TheNarrationAndReferenceOfAPostedEntryCanStillBeChanged()
    {
        await using var h = await Harness.CreateAsync();
        var posted = await JournalAsync(h, await h.AccountAsync(AccountType.Bank), 50m);

        h.Db.ChangeTracker.Clear();
        var entry = await h.Db.Entries.SingleAsync(e => e.Id == posted.Id);
        entry.Narration = "corrected wording";
        entry.Reference = "REF-1";
        await h.Db.SaveChangesAsync();

        h.Db.ChangeTracker.Clear();
        var saved = await h.Db.Entries.SingleAsync(e => e.Id == posted.Id);
        Assert.Equal("corrected wording", saved.Narration);
        Assert.Equal("REF-1", saved.Reference);
    }

    [Fact]
    public async Task AnUnpostedEntryCanStillBeChanged()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank);
        var draft = await JournalAsync(h, account, 50m, post: false);
        var other = await h.AccountAsync(AccountType.CurrentAsset);

        draft.AccountId = other.Id;
        draft.EntryDate = draft.EntryDate.AddHours(-1);
        await h.Db.SaveChangesAsync();

        h.Db.ChangeTracker.Clear();
        var saved = await h.Db.Entries.SingleAsync(e => e.Id == draft.Id);
        Assert.Equal(other.Id, saved.AccountId);
    }

    [Fact]
    public async Task EntryDestroying()
    {
        await using var h = await Harness.CreateAsync();
        var posted = await JournalAsync(h, await h.AccountAsync(AccountType.Bank), 50m);

        var error = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.ForceDeleteAsync(posted));
        Assert.Equal("Cannot delete a posted Entry", error.Message);
    }

    [Fact]
    public async Task EntryKindIsAColumnOfTheEntriesTable()
    {
        await using var h = await Harness.CreateAsync();
        var entryType = h.Db.Model.FindEntityType(typeof(Entry))!;

        // The kind is stored as its code in one column of the entries table
        var column = entryType.FindProperty(nameof(Entry.EntryKind))!;
        Assert.Equal("entry_kind", column.GetColumnName());
        Assert.Equal(5, column.GetMaxLength());
        Assert.False(column.IsNullable);
        Assert.Empty(entryType.GetDirectlyDerivedTypes());
    }

    [Fact]
    public async Task EntryNumbers()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);

        var first = Harness.NewEntry(EntryKind.Invoice);
        first.AccountId = receivable.Id;
        first.EntryDate = DateTime.Now;
        first.Narration = "invoice";
        h.Db.Entries.Add(first);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{h.Period.PeriodCount}/0001", first.Number);

        var second = Harness.NewEntry(EntryKind.Invoice);
        second.AccountId = receivable.Id;
        second.EntryDate = DateTime.Now;
        second.Narration = "invoice";
        h.Db.Entries.Add(second);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{h.Period.PeriodCount}/0002", second.Number);

        // An entry in the next year is numbered in that year's period
        var next = new Period { CalendarYear = DateTime.Now.Year + 1, PeriodCount = 2, EntityId = h.Entity.Id };
        h.Db.Periods.Add(next);
        await h.Db.SaveChangesAsync();

        var third = Harness.NewEntry(EntryKind.Invoice);
        third.AccountId = receivable.Id;
        third.EntryDate = DateTime.Now.AddYears(1);
        third.Narration = "invoice";
        h.Db.Entries.Add(third);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{next.PeriodCount}/0001", third.Number);
    }

    [Fact]
    public async Task EntryLines()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Receivable)).Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        Assert.Empty(entry.GetLines());

        var entryLine = Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 50m);
        db.Lines.Add(entryLine);
        await db.SaveChangesAsync();

        // A line is added once
        Assert.True(entry.AddLine(entryLine));
        Assert.False(entry.AddLine(entryLine));
        Assert.Equal(new[] { entryLine.Id }, entry.GetLines().Select(l => l.Id).ToArray());

        db.Entries.Add(entry);
        await db.SaveChangesAsync();
        var saved = await db.Entries.Include(t => t.Lines).SingleAsync(t => t.Id == entry.Id);
        Assert.Equal(entryLine.Id, saved.GetLines()[0].Id);

        Assert.False(saved.AddLine(entryLine));
        await db.SaveChangesAsync();
        saved = await db.Entries.Include(t => t.Lines).SingleAsync(t => t.Id == entry.Id);
        Assert.Equal(entryLine.Id, saved.GetLines()[0].Id);

        saved.RemoveLine(entryLine);
        Assert.Empty(saved.GetLines());

        // A line of a posted entry cannot be removed
        saved.AddLine(entryLine);
        await db.PostAsync(saved);
        var posted = await db.Lines.Include(l => l.Postings).SingleAsync(l => l.Id == entryLine.Id);
        var error = Assert.Throws<PostedEntry>(() => saved.RemoveLine(posted));
        Assert.Equal("Cannot remove Lines from a posted Entry", error.Message);
    }

    [Fact]
    public async Task Tax()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var export = await NamedTaxAsync(h, 10m, "E", "Export 10%");
        var local = await NamedTaxAsync(h, 5m, "L", "Local 5%");

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";

        var first = Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 20m);
        first.AddTax(export);
        h.Db.Lines.Add(first);
        await h.Db.SaveChangesAsync();
        entry.AddLine(first);

        var second = Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 100m);
        second.AddTax(local);
        h.Db.Lines.Add(second);
        await h.Db.SaveChangesAsync();
        entry.AddLine(second);

        await h.Db.PostAsync(entry);

        var tax = await h.Db.GetTaxAsync(entry);
        Assert.Equal(3, tax.Count);
        Assert.Equal(7m, tax["total"]);
        Assert.Equal(2m, tax["E"]);
        Assert.Equal(5m, tax["L"]);
    }

    [Fact]
    public async Task UnpostedEntrySettled()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 125m, credited: false, post: false);
        var cleared = await JournalAsync(h, account, 100m, post: false);

        var error = await Assert.ThrowsAsync<UnpostedSettlement>(() => h.Db.AddSettledAsync(entry, cleared.Id, 100m));
        Assert.Equal("An Unposted Entry cannot be Settled or Cleared", error.Message);
    }

    [Fact]
    public async Task SettledEntries()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 125m, credited: false);
        var cleared = await JournalAsync(h, account, 100m);
        var cleared2 = await JournalAsync(h, account, 100m);

        Assert.Empty(entry.Settled);
        await h.Db.AddSettledAsync(entry, cleared.Id, 50m);
        await h.Db.AddSettledAsync(entry, cleared.Id, 100m);
        await h.Db.AddSettledAsync(entry, cleared2.Id, 15m);
        Assert.Equal(new[] { (cleared.Id, 50m), (cleared2.Id, 15m) }, entry.Settled);

        await h.Db.ProcessSettledAsync(entry);

        Assert.Equal(60m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));
        Assert.Equal(15m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared2.Id));
    }

    [Fact]
    public async Task SettledEntriesUnderclearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 125m, credited: false);
        var cleared = await JournalAsync(h, account, 100m);
        var cleared2 = await JournalAsync(h, account, 100m);
        var cleared3 = await JournalAsync(h, account, 100m);

        await h.Db.AddSettledAsync(entry, cleared.Id, 100m);
        await h.Db.AddSettledAsync(entry, cleared2.Id, 100m);
        await h.Db.AddSettledAsync(entry, cleared3.Id, 100m);

        // The second is capped at what is left of the entry, and the third is not staged at all
        Assert.Equal(new[] { (cleared.Id, 100m), (cleared2.Id, 25m) }, entry.Settled);
    }

    [Fact]
    public async Task MissingEntryLines()
    {
        await using var h = await Harness.CreateAsync();
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Bank)).Id;
        entry.EntryDate = DateTime.Now;

        var error = await Assert.ThrowsAsync<MissingLine>(() => h.Db.PostAsync(entry));
        Assert.Equal("An Entry must have at least one EntryLine to be posted", error.Message);
    }

    [Fact]
    public async Task ClosedPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var date = DateTime.Now.AddYears(-5);
        h.Db.Periods.Add(new Period { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Closed, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Bank)).Id;
        entry.EntryDate = date;
        h.Db.Entries.Add(entry);

        var error = await Assert.ThrowsAsync<ClosedPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal($"Entry cannot be saved because the Period for {date.Year} is closed", error.Message);
    }

    [Fact]
    public async Task AdjustingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var date = DateTime.Now.AddYears(-3);
        h.Db.Periods.Add(new Period { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Adjusting, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        // Only journal entries can be saved to an adjusting period. The message names the journal entry kind by its configured label.
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = (await h.AccountAsync(AccountType.Receivable)).Id;
        invoice.EntryDate = date;
        h.Db.Entries.Add(invoice);

        var error = await Assert.ThrowsAsync<AdjustingPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Only Journal Entry Entries can be posted to a period whose status is ADJUSTING", error.Message);
    }

    [Fact]
    public void EntrySideIsFixedByTheEntryKindExceptForJournalEntries()
    {
        Assert.False(Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.Credited = true;
        }).Credited);
        Assert.True(Harness.NewEntry(EntryKind.CreditNote, e =>
        {
            e.Credited = false;
        }).Credited);
        Assert.False(Harness.NewEntry(EntryKind.CashSale, e =>
        {
            e.Credited = true;
        }).Credited);
        Assert.True(Harness.NewEntry(EntryKind.Bill, e =>
        {
            e.Credited = false;
        }).Credited);

        // A journal entry chooses its side
        Assert.True(Harness.NewEntry(EntryKind.Journal).Credited);
        Assert.False(Harness.NewEntry(EntryKind.Journal, e =>
        {
            e.Credited = false;
        }).Credited);
    }

    [Fact]
    public async Task AdjustingPeriodNamesTheConfiguredJournalEntryLabel()
    {
        await using var h = await Harness.CreateAsync(options => options.EntryNames[EntryKind.Journal] = "Adjusting Journal");
        var date = DateTime.Now.AddYears(-3);
        h.Db.Periods.Add(new Period { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Adjusting, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var receivable = await h.AccountAsync(AccountType.Receivable);
        h.Db.Entries.Add(Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = receivable.Id;
            e.EntryDate = date;
        }));

        var error = await Assert.ThrowsAsync<AdjustingPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Only Adjusting Journal Entries can be posted to a period whose status is ADJUSTING", error.Message);
    }

    [Fact]
    public async Task PostedEntryRemoveOrAddLine()
    {
        await using var h = await Harness.CreateAsync();
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Reconciliation)).Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";

        var entryLine = Harness.Line(reconciliation, 100m);
        entryLine.AddTax(await h.TaxAsync(16m));
        h.Db.Lines.Add(entryLine);
        await h.Db.SaveChangesAsync();
        entry.AddLine(entryLine);
        await h.Db.PostAsync(entry);

        var loaded = await h.Db.Lines.Include(l => l.Postings).SingleAsync(l => l.Id == entryLine.Id);
        var removeError = Assert.Throws<PostedEntry>(() => entry.RemoveLine(loaded));
        Assert.Equal("Cannot remove Lines from a posted Entry", removeError.Message);

        // A line added to a posted entry is rejected when it is saved
        var added = Harness.Line(reconciliation, 100m);
        h.Db.Lines.Add(added);
        await h.Db.SaveChangesAsync();
        entry.AddLine(added);
        var addError = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Cannot add EntryLine to a posted Entry", addError.Message);
    }

    [Fact]
    public async Task RedundantEntry()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Reconciliation);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";

        var entryLine = Harness.Line(account, 100m);
        entryLine.AddTax(await h.TaxAsync(16m));
        h.Db.Lines.Add(entryLine);
        await h.Db.SaveChangesAsync();
        h.Db.Entries.Add(entry);
        entry.AddLine(entryLine);

        // The main account cannot also be a line account. The check runs when the entry is saved.
        var error = await Assert.ThrowsAsync<RedundantEntry>(() => h.Db.SaveChangesAsync());
        Assert.Equal("An Entry Main Account cannot be one of the Line Accounts", error.Message);
    }

    [Fact]
    public async Task HangingClearances()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 50m);
        var cleared = await JournalAsync(h, account, 50m, credited: false);
        await SettleAsync(h, entry, cleared, 50m);

        // The entry that clears another cannot be deleted while the clearance stands
        h.Db.Remove(entry);

        var error = await Assert.ThrowsAsync<HangingClearances>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Entry cannot be deleted because it has been used to to Clear other Entries", error.Message);
    }

    [Fact]
    public async Task ResetSettlement()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 125m);
        var cleared = await JournalAsync(h, account, 100m, credited: false);

        var settlement = new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = entry.Id,
            TargetId = cleared.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 50m,
        };
        h.Db.Settlements.Add(settlement);
        await h.Db.SaveChangesAsync();

        Assert.Equal(75m, await h.Db.GetBalanceAsync(entry));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(SettlementTarget.Entry, cleared.Id));

        h.Db.Remove(settlement);
        await h.Db.SaveChangesAsync();

        Assert.Equal(125m, await h.Db.GetBalanceAsync(entry));
    }

    [Fact]
    public async Task IntegrityCheck()
    {
        await using var h = await Harness.CreateAsync();
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = (await h.AccountAsync(AccountType.Receivable)).Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 125m));
        await h.Db.PostAsync(invoice);

        Assert.Equal(125m, await h.Db.GetAmountAsync(invoice));
        Assert.True(await h.Db.HasIntegrityAsync(invoice.Id));

        // Change the amounts of the entry's posting rows behind the library's back
        await h.Db.Postings.Where(l => l.EntryId == invoice.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Amount, 100m));

        Assert.Equal(100m, await h.Db.GetAmountAsync(invoice));
        Assert.False(await h.Db.HasIntegrityAsync(invoice.Id));
    }

    [Fact]
    public Task EntryKindNames()
    {
        var options = new LedgerOptions();
        Assert.Equal(new[] { "Client Invoice", "Cash Sale" }, new[] { EntryKind.Invoice, EntryKind.CashSale }.Select(t => Labels.EntryKind(options, t)));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task EntryPredicates()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var entry = await JournalAsync(h, account, 125m);
        var cleared = await JournalAsync(h, account, 100m, credited: false);

        Assert.True(await h.Db.IsSettleableAsync(entry));
        Assert.True(await h.Db.IsClearableAsync(entry));
        Assert.True(await h.Db.IsSettleableAsync(cleared));
        Assert.True(await h.Db.IsClearableAsync(cleared));

        await SettleAsync(h, entry, cleared, 50m);

        Assert.True(await h.Db.IsSettleableAsync(entry));
        Assert.False(await h.Db.IsClearableAsync(entry));
        Assert.False(await h.Db.IsSettleableAsync(cleared));
        Assert.True(await h.Db.IsClearableAsync(cleared));
    }

    [Fact]
    public async Task InvalidEntryDate()
    {
        await using var h = await Harness.CreateAsync();
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Bank)).Id;
        entry.EntryDate = new DateTime(DateTime.Now.Year, 1, 1);
        h.Db.Entries.Add(entry);

        var error = await Assert.ThrowsAsync<InvalidEntryDate>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Entry date cannot be at the beginning of the first day of the Period. Use a Balance object instead", error.Message);
    }

    [Fact]
    public async Task InvalidEntryCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var euros = await h.CurrencyAsync("EUR");
        var account = await h.AccountAsync(AccountType.Bank, "Test Savings and Loan", currency: euros);
        var dollars = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(1m, dollars);

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.CurrencyId = dollars.Id;
        journal.ExchangeRateId = rate.Id;
        h.Db.Entries.Add(journal);

        var error = await Assert.ThrowsAsync<InvalidCurrency>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Entry Currency must be the same as the Bank: Test Savings and Loan Account Currency", error.Message);
    }

    [Fact]
    public Task InvalidEntryKind()
    {
        // The kind is set by the constructor and has no setter, so there is no attribute to edit. The rule is checked
        // as the model has it: the kind is read only.
        var property = typeof(Entry).GetProperty(nameof(Entry.EntryKind));
        Assert.NotNull(property);
        Assert.Null(property.SetMethod);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task EntryLinksSourceDocument()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var document = new SourceDocument
        {
            Kind = DocumentKind.Invoice,
            Number = "SUP-1",
            DocumentDate = DateTime.Now,
            Location = "file:///invoices/sup-1.pdf",
            EntityId = h.Entity.Id,
        };
        h.Db.SourceDocuments.Add(document);
        await h.Db.SaveChangesAsync();

        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 125m));
        entry.Documents.Add(new EntryDocument { SourceDocument = document, EntityId = h.Entity.Id });
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();
        await h.Db.Entry(entry).ReloadAsync();

        var linked = Assert.Single(await EntryDocuments.DocumentsOfAsync(h.Db, entry.Id, default));
        Assert.Equal(document.Id, linked.Id);
        Assert.Equal(document.Location, linked.Location);
    }
}
