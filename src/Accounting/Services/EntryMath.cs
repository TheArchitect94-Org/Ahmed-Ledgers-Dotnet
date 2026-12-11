using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>The amounts of entries, balances and clearances.</summary>
public static class EntryMath
{
    /// <summary>Whether the entry has live posting rows, that is, whether it is posted.</summary>
    public static Task<bool> IsPostedAsync(this AccountingDbContext db, long entryId, CancellationToken ct = default) =>
        db.Postings.AnyAsync(l => l.EntryId == entryId, ct);

    /// <summary>The entry amount in its own currency.</summary>
    public static async Task<decimal> GetAmountAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        if (entry.Id != 0 && await db.IsPostedAsync(entry.Id, ct))
        {
            var side = entry.Credited ? Side.Credit : Side.Debit;
            var query = db.Postings.Where(l => l.EntryId == entry.Id && l.Side == side && l.CurrencyId == entry.CurrencyId);
            if (!entry.Compound)
            {
                query = query.Where(l => l.PostAccountId == entry.AccountId);
            }

            return await query.SumAsync(l => l.Amount / l.Rate, ct);
        }

        decimal amount = 0;
        foreach (var item in entry.GetLines())
        {
            if (item.Credited == entry.Credited)
            {
                continue;
            }

            amount += item.NetAmount;
            if (!item.TaxInclusive)
            {
                // Tax is computed from the taxes the line has, applied or staged, as posting will compute it.
                amount += TaxCalculator.Compute(item, item.GetTaxes()).Sum(v => v.Amount);
            }
        }

        return amount;
    }

    /// <summary>The entry's balance: its amount less what it has settled to other entries.</summary>
    public static async Task<decimal> GetBalanceAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        var amount = await db.GetAmountAsync(entry, ct);
        var settled = await db.Settlements
            .Where(a => a.EntryId == entry.Id)
            .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
        return amount - settled;
    }

    /// <summary>The amount cleared against an entry or balance (the sum of settlements that clear it).</summary>
    public static async Task<decimal> GetClearedAmountAsync(this AccountingDbContext db, string clearedType, long targetId,
        DateTime? asAt = null, CancellationToken ct = default)
    {
        var query = db.Settlements.Where(a => a.TargetId == targetId && a.TargetType == clearedType);
        if (asAt is { } date)
        {
            var end = PeriodMath.EndOfDay(date);
            query = query.Where(a => a.SettlementDate <= end);
        }

        return await query.SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
    }

    /// <summary>The tax of an entry.</summary>
    public static async Task<Dictionary<string, decimal>> GetTaxAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        var lineIds = await db.Lines.Where(l => l.EntryId == entry.Id).Select(l => l.Id).ToListAsync(ct);
        var applied = await db.AppliedTaxes.Include(a => a.Tax)
            .Where(a => lineIds.Contains(a.LineId))
            .ToListAsync(ct);

        var taxes = new Dictionary<string, decimal> { ["total"] = 0m };
        foreach (var tax in applied)
        {
            var code = tax.Tax!.Code;
            taxes["total"] += tax.Amount;
            taxes[code] = taxes.GetValueOrDefault(code) + tax.Amount;
        }

        return taxes;
    }

    /// <summary>Whether an entry can be settled.</summary>
    public static async Task<bool> IsAssignableAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        if (!Settlement.Assignables.Contains(entry.EntryKind))
        {
            return false;
        }

        return !await db.Settlements.AnyAsync(a => a.TargetId == entry.Id && a.TargetType == SettlementTarget.Entry, ct);
    }

    /// <summary>Whether an entry can be cleared: its type is one that clears, and it has not settled anything.</summary>
    public static async Task<bool> IsClearableAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        if (!Settlement.Clearables.Contains(entry.EntryKind))
        {
            return false;
        }

        return !await db.Settlements.AnyAsync(a => a.EntryId == entry.Id, ct);
    }

    /// <summary>The record an attachment names (its type is the full name of its class, and its id is the record's).</summary>
    public static async Task<object?> GetAttachmentAsync(this AccountingDbContext db, Entry entry, CancellationToken ct = default)
    {
        if (entry.AttachmentType is null || entry.AttachmentId is not { } id)
        {
            return null;
        }

        var type = Type.GetType(entry.AttachmentType)
            ?? throw new InvalidOperationException($"The attachment type {entry.AttachmentType} is not known.");
        return await db.FindAsync(type, [id], ct);
    }
}
