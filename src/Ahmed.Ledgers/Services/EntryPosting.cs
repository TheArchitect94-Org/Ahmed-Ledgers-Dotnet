using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>Posting entries to the general ledger, and clearing receivables and payables by settlement.</summary>
public static class EntryPosting
{
    /// <summary>Saves the entry and posts it to the general ledger, in one database transaction.</summary>
    public static async Task PostAsync(this LedgerDbContext db, Entry entry, CancellationToken ct = default)
    {
        if (entry.GetLines().Count == 0)
        {
            throw new MissingLine();
        }

        if (db.Entry(entry).State == EntityState.Detached)
        {
            db.Add(entry);
        }

        // A caller's own database transaction takes precedence; otherwise posting gets its own
        await using var scope = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        await db.SaveChangesAsync(ct);

        if (entry.Compound)
        {
            var (credit, debit) = entry.GetCompoundEntries();
            if (credit.Sum(e => e.Amount) != debit.Sum(e => e.Amount))
            {
                throw new UnbalancedEntry();
            }
        }

        await Poster.PostAsync(db, entry, ct);
        await db.SaveChangesAsync(ct);

        if (scope is not null)
        {
            await scope.CommitAsync(ct);
        }
    }

    /// <summary>Stages a settlement of part of a posted receivable or payable to this entry.</summary>
    public static async Task AddSettledAsync(this LedgerDbContext db, Entry entry, long targetId, decimal amount,
        CancellationToken ct = default)
    {
        var cleared = await db.Entries.FirstOrDefaultAsync(t => t.Id == targetId, ct);
        if (cleared is null || !await db.IsPostedAsync(cleared.Id, ct))
        {
            throw new UnpostedSettlement();
        }

        // The existing settlement is removed first, so the balance below no longer counts it
        var existing = await db.Settlements.FirstOrDefaultAsync(
            a => a.EntryId == entry.Id && a.TargetId == targetId && a.TargetType == SettlementTarget.Entry, ct);
        if (existing is not null)
        {
            db.Settlements.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        if (entry.Settled.Any(a => a.TargetId == targetId) || amount <= 0)
        {
            return;
        }

        var staged = entry.Settled.Sum(a => a.Amount);
        var remaining = await db.GetBalanceAsync(entry, ct) - staged;
        if (remaining > amount)
        {
            entry.StageClearance(targetId, amount);
        }
        else if (remaining > 0)
        {
            entry.StageClearance(targetId, remaining);
        }
    }

    /// <summary>Creates the settlements staged on the entry, then clears the staging.</summary>
    public static async Task ProcessSettledAsync(this LedgerDbContext db, Entry entry, long? forexAccountId = null,
        CancellationToken ct = default)
    {
        var now = DateTime.Now;
        foreach (var (targetId, amount) in entry.Settled)
        {
            db.Settlements.Add(new Settlement
            {
                EntityId = entry.EntityId,
                SettlementDate = now,
                EntryId = entry.Id,
                ForexAccountId = forexAccountId,
                TargetId = targetId,
                TargetType = SettlementTarget.Entry,
                Amount = amount,
            });
        }

        entry.ClearStagedClearances();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Clears as much of the entry's balance as the account allows, against its outstanding items oldest first.</summary>
    public static async Task BulkSettleAsync(this LedgerDbContext db, Entry entry, CancellationToken ct = default)
    {
        var balance = await db.GetBalanceAsync(entry, ct);
        var account = await db.Unscoped<Account>().FirstAsync(a => a.Id == entry.AccountId, ct);
        var schedule = new AccountSchedule(db, account, entry.CurrencyId);
        await schedule.GetEntriesAsync(ct);

        foreach (var outstanding in schedule.Entries)
        {
            if (Math.Round(balance, 4) <= 0)
            {
                break;
            }

            var amount = Math.Min(outstanding.UnclearedAmount, balance);
            db.Settlements.Add(new Settlement
            {
                EntityId = entry.EntityId,
                SettlementDate = PeriodMath.ToSecond(DateTime.Now),
                EntryId = entry.Id,
                TargetId = outstanding.Id,
                TargetType = outstanding.IsBalance ? SettlementTarget.Balance : SettlementTarget.Entry,
                Amount = amount,
            });
            await db.SaveChangesAsync(ct);
            balance -= amount;
        }
    }

    /// <summary>Whether a posted entry's posting rows still match their integrity hashes.</summary>
    public static Task<bool> HasIntegrityAsync(this LedgerDbContext db, long entryId, CancellationToken ct = default) =>
        Poster.HasIntegrityAsync(db, entryId, ct);

    /// <summary>The text that a posting row's integrity hash is computed from.</summary>
    public static async Task<string> PostingHashPayloadAsync(this LedgerDbContext db, Posting posting, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(posting);
        var previous = await Poster.PreviousAsync(db, posting.Id, new Dictionary<long, Posting>(), ct);
        return Poster.HashPayload(db.LedgerOptions, posting, previous.Found, previous.Hash);
    }

    /// <summary>Posts the realised exchange gain or loss of a settlement.</summary>
    public static async Task PostForexAsync(this LedgerDbContext db, Settlement settlement, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        if (settlement.ForexAccountId is null)
        {
            throw new MissingForexAccount(Ahmed.Ledgers.Support.Labels.AccountType(db.LedgerOptions, AccountType.NonOperatingRevenue));
        }

        var entry = await db.Unscoped<Entry>().FirstOrDefaultAsync(t => t.Id == settlement.EntryId, ct)
            ?? throw new MissingAccount("Settlement entry");
        var entryRate = await RateAsync(db, entry.ExchangeRateId, ct);

        var clearedRate = settlement.TargetType == SettlementTarget.Balance
            ? await BalanceRateAsync(db, settlement.TargetId, ct)
            : await EntryRateAsync(db, settlement.TargetId, ct);

        var entity = await db.RequireEntityAsync(entry.EntityId, ct);
        var reportingCurrency = await db.ReportingCurrencyIdAsync(entity, ct);
        Poster.AddForexRows(db, settlement, entry, entity, reportingCurrency, entryRate, clearedRate);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<decimal> RateAsync(LedgerDbContext db, long exchangeRateId, CancellationToken ct) =>
        (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == exchangeRateId, ct)).Rate;

    private static async Task<decimal> BalanceRateAsync(LedgerDbContext db, long balanceId, CancellationToken ct)
    {
        var balance = await db.Unscoped<Balance>().FirstOrDefaultAsync(b => b.Id == balanceId, ct)
            ?? throw new MissingAccount("Settlement cleared balance");
        return await RateAsync(db, balance.ExchangeRateId, ct);
    }

    private static async Task<decimal> EntryRateAsync(LedgerDbContext db, long entryId, CancellationToken ct)
    {
        var entry = await db.Unscoped<Entry>().FirstOrDefaultAsync(t => t.Id == entryId, ct)
            ?? throw new MissingAccount("Settlement cleared entry");
        return await RateAsync(db, entry.ExchangeRateId, ct);
    }
}
