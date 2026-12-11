using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Support;

/// <summary>A transaction or balance cleared by more than its amount.</summary>
public sealed record OverClearedFinding(long Id, string ClearedType, decimal Amount, decimal Cleared);

/// <summary>Finds balances and clearances whose stored amounts disagree with the ledger.</summary>
public static class BalanceAudit
{
    /// <summary>Foreign currency balances saved after they were created.</summary>
    public static async Task<List<Balance>> CompoundedCandidatesAsync(this AccountingDbContext db, Entity? entity = null,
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

    /// <summary>Transactions and balances cleared by more than their amount.</summary>
    public static async Task<List<OverClearedFinding>> OverClearedAsync(this AccountingDbContext db, Entity? entity = null,
        CancellationToken ct = default)
    {
        var query = db.Unscoped<Assignment>().AsQueryable();
        if (entity is not null)
        {
            query = query.Where(a => a.EntityId == entity.Id);
        }

        var totals = await query
            .GroupBy(a => new { a.ClearedType, a.ClearedId })
            .Select(g => new { g.Key.ClearedType, g.Key.ClearedId, Cleared = g.Sum(a => a.Amount) })
            .ToListAsync(ct);

        var findings = new List<OverClearedFinding>();
        foreach (var total in totals)
        {
            var amount = await ClearedAmountAsync(db, total.ClearedType, total.ClearedId, ct);
            if (amount is { } value && Math.Round(total.Cleared, 4) > Math.Round(value, 4))
            {
                findings.Add(new OverClearedFinding(total.ClearedId, total.ClearedType, value, total.Cleared));
            }
        }

        return findings;
    }

    private static async Task<decimal?> ClearedAmountAsync(AccountingDbContext db, string clearedType, long clearedId, CancellationToken ct)
    {
        if (clearedType == ClearableType.Balance)
        {
            var balance = await db.Unscoped<Balance>()
                .Include(b => b.ExchangeRate)
                .FirstOrDefaultAsync(b => b.Id == clearedId, ct);
            return balance?.Amount;
        }

        var transaction = await db.Unscoped<Transaction>().FirstOrDefaultAsync(t => t.Id == clearedId, ct);
        return transaction is null ? null : await db.GetAmountAsync(transaction, ct);
    }
}
