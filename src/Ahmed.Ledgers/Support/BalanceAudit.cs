using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Support;

/// <summary>An entry or balance cleared by more than its amount.</summary>
public sealed record OverClearedFinding(long Id, string TargetType, decimal Amount, decimal Cleared);

/// <summary>Finds balances and clearances whose stored amounts disagree with the general ledger.</summary>
public static class BalanceAudit
{
    /// <summary>Foreign currency balances saved after they were created.</summary>
    public static async Task<List<Balance>> CompoundedCandidatesAsync(this LedgerDbContext db, Entity? entity = null,
        CancellationToken ct = default)
    {
        var query = db.Unscoped<Balance>()
            .Include(b => b.ExchangeRate)
            .Where(b => b.ExchangeRate!.Rate != 1 && b.UpdatedAt > b.CreatedAt);
        if (entity is not null)
        {
            query = query.Where(b => b.EntityId == entity.Id);
        }

        return await query.OrderBy(b => b.Id).ToListAsync(ct);
    }

    /// <summary>Entries and balances cleared by more than their amount.</summary>
    public static async Task<List<OverClearedFinding>> OverClearedAsync(this LedgerDbContext db, Entity? entity = null,
        CancellationToken ct = default)
    {
        var query = db.Unscoped<Settlement>().AsQueryable();
        if (entity is not null)
        {
            query = query.Where(a => a.EntityId == entity.Id);
        }

        var totals = await query
            .GroupBy(a => new { a.TargetType, a.TargetId })
            .Select(g => new { g.Key.TargetType, g.Key.TargetId, Cleared = g.Sum(a => a.Amount) })
            .ToListAsync(ct);

        var findings = new List<OverClearedFinding>();
        foreach (var total in totals)
        {
            var amount = await ClearedAmountAsync(db, total.TargetType, total.TargetId, ct);
            if (amount is { } value && Math.Round(total.Cleared, 4) > Math.Round(value, 4))
            {
                findings.Add(new OverClearedFinding(total.TargetId, total.TargetType, value, total.Cleared));
            }
        }

        return findings;
    }

    private static async Task<decimal?> ClearedAmountAsync(LedgerDbContext db, string clearedType, long targetId, CancellationToken ct)
    {
        if (clearedType == SettlementTarget.Balance)
        {
            var balance = await db.Unscoped<Balance>()
                .Include(b => b.ExchangeRate)
                .FirstOrDefaultAsync(b => b.Id == targetId, ct);
            return balance?.Amount;
        }

        var entry = await db.Unscoped<Entry>().FirstOrDefaultAsync(t => t.Id == targetId, ct);
        return entry is null ? null : await db.GetAmountAsync(entry, ct);
    }
}
