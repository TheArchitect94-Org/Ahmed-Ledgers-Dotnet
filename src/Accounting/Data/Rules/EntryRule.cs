using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class EntryRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Entry;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessEntryAsync(db, entry, (Entry)entry.Entity, ct);


    private static async Task ProcessEntryAsync(AccountingDbContext db, EntityEntry tracked, Entry entry, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(entry.EntityId, ct);

        var account = entry.AccountId == 0
            ? null
            : entry.Account is { } loadedAccount && loadedAccount.Id == entry.AccountId
                ? loadedAccount
                : await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == entry.AccountId, ct);
        Entries.Rules.CheckMain(options, entry.EntryKind, account);
        if (account is null)
        {
            throw new MissingAccount(Entries.Rules.TypeLabel(db.AccountingOptions, entry.EntryKind));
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

        // Exchange rate and currency.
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

        // Date and period.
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
            throw new AdjustingPeriod(Entries.Rules.TypeLabel(db.AccountingOptions, EntryKind.Journal));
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
            entry.Number = await NextEntryNumberAsync(db, entry.EntryKind, entry.EntryDate, period, entity, ct);
        }

        if (EntryKindRegistry.For(entry.EntryKind).AllowsCompound && entry.Compound && entry.MainAccountAmount == 0)
        {
            throw new MissingMainAccountAmount();
        }

        await LineRule.FlushLinesAsync(db, entry, ct);
    }

    internal static async Task<string> NextEntryNumberAsync(AccountingDbContext db, EntryKind type, DateTime date,
        Period period, Entity entity, CancellationToken ct)
    {
        var code = EntryKinds.Code(type);
        var start = entity.PeriodStartFor(date);
        var end = PeriodMath.EndOfDay(entity.PeriodEndFor(date));
        var count = await db.Entries.IgnoreQueryFilters()
            .Where(t => t.EntityId == entity.Id
                        && t.EntryKind == type
                        && t.EntryDate >= start
                        && t.EntryDate <= end)
            .CountAsync(ct);
        return $"{code}{period.PeriodCount:00}/{count + 1:0000}";
    }
}
