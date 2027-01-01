using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class EntryRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Entry;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessEntryAsync(db, entry, (Entry)entry.Entity, ct);


    private static async Task ProcessEntryAsync(LedgerDbContext db, EntityEntry tracked, Entry entry, CancellationToken ct)
    {
        await RefuseChangesToPostedEntryAsync(db, tracked, entry, ct);

        var options = db.LedgerOptions;
        var entity = await db.RequireEntityAsync(entry.EntityId, ct);

        var account = entry.AccountId == 0
            ? null
            : entry.Account is { } loadedAccount && loadedAccount.Id == entry.AccountId
                ? loadedAccount
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entry.AccountId, ct);
        Entries.Rules.CheckMain(options, entry.EntryKind, account);
        if (account is null)
        {
            throw new MissingAccount(Entries.Rules.TypeLabel(db.LedgerOptions, entry.EntryKind));
        }

        if (await AccountRule.HasChildrenAsync(db, account.Id, ct))
        {
            throw new GroupAccount(Labels.Account(options, account, true));
        }

        entry.Account = account;

        if (entry.CostCentre is { Id: not 0 } navigatedCostCentre)
        {
            entry.CostCentreId = navigatedCostCentre.Id;
        }

        var checkCostCentre = tracked.State == EntityState.Added
            || tracked.Property(nameof(Entry.AccountId)).IsModified
            || tracked.Property(nameof(Entry.CostCentreId)).IsModified;
        entry.CostCentre = await CostCentreRule.CheckCostCentreUseAsync(db, account, entry.EntityId, entry.CostCentreId, entry.CostCentre,
            checkCostCentre, ct);

        if (entry.Party is { Id: not 0 } navigatedParty)
        {
            entry.PartyId = navigatedParty.Id;
        }

        var checkParty = tracked.State == EntityState.Added || tracked.Property(nameof(Entry.PartyId)).IsModified;
        var checkRequiredParty = checkParty || tracked.Property(nameof(Entry.AccountId)).IsModified;
        entry.Party = await PartyRule.CheckEntryPartyAsync(db, entry, account, checkParty, checkRequiredParty, ct);

        if (entry.ExchangeRateId == 0 && entry.ExchangeRate is null)
        {
            entry.ExchangeRate = await db.FindOrAddDefaultRateAsync(entity, ct);
        }
        else if (entry.ExchangeRate is null)
        {
            entry.ExchangeRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct);
        }

        if (entry.CurrencyId == 0)
        {
            entry.CurrencyId = entry.ExchangeRate!.CurrencyId;
        }

        entry.EntryDate = PeriodMath.ToSecond(entry.EntryDate);
        var period = await db.GetPeriodAsync(entry.EntryDate, entity, ct);
        if (entity.PeriodStartFor(entry.EntryDate) == entry.EntryDate)
        {
            throw new InvalidEntryDate();
        }

        if (period.Status == PeriodStatus.Closed)
        {
            throw new ClosedPeriod(period.CalendarYear);
        }

        if (period.Status == PeriodStatus.Adjusting && entry.EntryKind != EntryKind.Journal)
        {
            throw new AdjustingPeriod(Entries.Rules.TypeLabel(db.LedgerOptions, EntryKind.Journal));
        }

        var reportingCurrency = entity.CurrencyId ?? 0;
        if (options.SingleCurrency.Contains(account.AccountType)
            && account.CurrencyId != entry.CurrencyId
            && entry.CurrencyId != reportingCurrency)
        {
            throw new InvalidCurrency("Entry", Labels.Account(options, account, true));
        }

        if (entry.CurrencyId == 0)
        {
            entry.CurrencyId = account.CurrencyId;
        }

        if (string.IsNullOrEmpty(entry.Number))
        {
            entry.Number = await NextEntryNumberAsync(db, entry.EntryKind, entry.EntryDate, period, entity, entry, ct);
        }

        if (EntryKindRegistry.For(entry.EntryKind).AllowsCompound && entry.Compound && entry.MainAccountAmount == 0)
        {
            throw new MissingMainAccountAmount();
        }

        await LineRule.FlushLinesAsync(db, entry, ct);
    }

    // Narration and Reference stay editable: the posting rows and their hashes do not depend on them
    private static readonly HashSet<string> PostedImmutable =
    [
        nameof(Entry.AccountId), nameof(Entry.CostCentreId), nameof(Entry.PartyId), nameof(Entry.CurrencyId),
        nameof(Entry.ExchangeRateId), nameof(Entry.EntryDate), nameof(Entry.Number), nameof(Entry.Credited),
        nameof(Entry.Compound), nameof(Entry.MainAccountAmount), nameof(Entry.EntryKind),
    ];

    private static async Task RefuseChangesToPostedEntryAsync(LedgerDbContext db, EntityEntry tracked, Entry entry, CancellationToken ct)
    {
        if (tracked.State != EntityState.Modified)
        {
            return;
        }

        var changed = tracked.Properties.Any(p => PostedImmutable.Contains(p.Metadata.Name)
                                                   && !Equals(p.OriginalValue, p.CurrentValue));
        if (changed && await db.IsPostedAsync(entry.Id, ct))
        {
            throw new PostedEntry("change");
        }
    }

    internal static async Task<string> NextEntryNumberAsync(LedgerDbContext db, EntryKind type, DateTime date,
        Period period, Entity entity, Entry? self, CancellationToken ct)
    {
        var code = EntryKinds.Code(type);
        var start = entity.PeriodStartFor(date);
        var end = PeriodMath.EndOfDay(entity.PeriodEndFor(date));
        var stored = await db.Entries.IgnoreQueryFilters()
            .Where(t => t.EntityId == entity.Id
                        && t.EntryKind == type
                        && t.EntryDate >= start
                        && t.EntryDate <= end)
            .CountAsync(ct);
        var pending = db.ChangeTracker.Entries<Entry>()
            .Count(e => e.State == EntityState.Added
                        && !ReferenceEquals(e.Entity, self)
                        && e.Entity.EntityId == entity.Id
                        && e.Entity.EntryKind == type
                        && !string.IsNullOrEmpty(e.Entity.Number)
                        && e.Entity.EntryDate >= start
                        && e.Entity.EntryDate <= end);
        return $"{code}{period.PeriodCount:00}/{stored + pending + 1:0000}";
    }
}
