using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class SettlementRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Settlement;

    public Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessSettlementAsync(db, entry, (Settlement)entry.Entity, ct);


    private static async Task ProcessSettlementAsync(LedgerDbContext db, EntityEntry tracked, Settlement settlement, CancellationToken ct)
    {
        if (tracked.State != EntityState.Added)
        {
            return;
        }

        if (settlement.SettlementDate == default)
        {
            settlement.SettlementDate = PeriodMath.ToSecond(DateTime.Now);
        }

        var entry = settlement.Entry is { } loaded && loaded.Id == settlement.EntryId
            ? loaded
            : await db.Unscoped<Entry>().FirstAsync(t => t.Id == settlement.EntryId, ct);
        var entryRate = (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct)).Rate;
        var entryKind = entry.EntryKind;

        var cleared = await LoadClearableAsync(db, settlement.TargetType, settlement.TargetId, ct);
        var clearedRate = cleared.Rate;
        var clearedType = cleared.EntryKind;

        var entryCode = Entries.Rules.TypeLabel(db.LedgerOptions, entryKind);
        var clearedCode = Entries.Rules.TypeLabel(db.LedgerOptions, clearedType);

        if (!Settlement.Settleables.Contains(entryKind))
        {
            throw new UnsettleableEntry(entryCode, string.Join(", ", Settlement.Settleables.Select(t => Entries.Rules.TypeLabel(db.LedgerOptions, t))));
        }

        if (!Settlement.Clearables.Contains(clearedType))
        {
            throw new UnclearableEntry(clearedCode, string.Join(", ", Settlement.Clearables.Select(t => Entries.Rules.TypeLabel(db.LedgerOptions, t))));
        }

        if (settlement.Amount < 0)
        {
            throw new NegativeAmount("Settlement");
        }

        if (settlement.TargetId == settlement.EntryId && settlement.TargetType == SettlementTarget.Entry)
        {
            throw new SelfClearance();
        }

        var entryPosted = await db.IsPostedAsync(entry.Id, ct);
        if (!entryPosted || !cleared.IsPosted)
        {
            throw new UnpostedSettlement();
        }

        if (cleared.AccountId != entry.AccountId)
        {
            throw new InvalidClearanceAccount();
        }

        if (cleared.CurrencyId != entry.CurrencyId)
        {
            throw new InvalidClearanceCurrency();
        }

        if (cleared.IsCredited == entry.Credited)
        {
            throw new InvalidClearanceEntry();
        }

        if (settlement.TargetType == SettlementTarget.Entry && cleared.PartyId != entry.PartyId)
        {
            throw new InvalidSettlementParty();
        }

        var entryBalance = await db.GetBalanceAsync(entry, ct);
        if (Round4(entryBalance) < Round4(settlement.Amount))
        {
            throw new InsufficientBalance(entryCode, settlement.Amount, clearedCode);
        }

        var clearedAmount = await db.GetClearedAmountAsync(settlement.TargetType, settlement.TargetId, null, ct);
        if (Round4(cleared.Amount - clearedAmount) < Round4(settlement.Amount))
        {
            throw new OverClearance(clearedCode, settlement.Amount);
        }

        var scale = db.LedgerOptions.ForexScale;
        var ratesMatch = Math.Round(entryRate, scale, MidpointRounding.AwayFromZero)
                         == Math.Round(clearedRate, scale, MidpointRounding.AwayFromZero);
        if (!ratesMatch && settlement.ForexAccountId is null)
        {
            throw new MissingForexAccount(Entries.Rules.Label(db.LedgerOptions, AccountType.NonOperatingRevenue));
        }

        if (settlement.TargetType != SettlementTarget.Balance
            && await db.Settlements.AnyAsync(a => a.EntryId == settlement.TargetId, ct))
        {
            throw new MixedSettlement("Settled", "Cleared");
        }

        if (await db.Settlements.AnyAsync(a => a.TargetId == settlement.EntryId && a.TargetType == SettlementTarget.Entry, ct))
        {
            throw new MixedSettlement("Cleared", "Settled");
        }

        if (entry.Compound || cleared.Compound)
        {
            throw new InvalidEntry();
        }

        if (!ratesMatch)
        {
            var entity = await db.RequireEntityAsync(entry.EntityId, ct);
            var reportingCurrency = await db.ReportingCurrencyIdAsync(entity, ct);
            Poster.AddForexRows(db, settlement, entry, entity, reportingCurrency, entryRate, clearedRate);
        }
    }

    private static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static async Task<Clearable> LoadClearableAsync(LedgerDbContext db, string type, long id, CancellationToken ct)
    {
        if (type == SettlementTarget.Balance)
        {
            var balance = await db.Unscoped<Balance>().Include(b => b.ExchangeRate).FirstOrDefaultAsync(b => b.Id == id, ct)
                ?? throw new MissingAccount("Settlement cleared balance");
            var rate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == balance.ExchangeRateId, ct);
            return new Clearable(type, balance.Id, balance.AccountId, balance.CurrencyId, balance.BalanceType == Side.Credit, true,
                balance.Amount, rate.Rate, balance.EntryKind, false, null);
        }

        var entry = await db.Unscoped<Entry>().FirstOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new MissingAccount("Settlement cleared entry");
        var entryRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct);
        return new Clearable(type, entry.Id, entry.AccountId, entry.CurrencyId, entry.Credited,
            await db.IsPostedAsync(entry.Id, ct), await db.GetAmountAsync(entry, ct), entryRate.Rate,
            entry.EntryKind, entry.Compound, entry.PartyId);
    }

    private sealed record Clearable(string Type, long Id, long AccountId, long CurrencyId, bool IsCredited, bool IsPosted,
        decimal Amount, decimal Rate, EntryKind EntryKind, bool Compound, long? PartyId);
}
