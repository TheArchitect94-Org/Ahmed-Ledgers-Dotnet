using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>
/// The amounts of transactions, balances and clearances. These are the database-backed equivalents of Transaction's
/// <c>amount</c>, <c>balance</c>, <c>cleared_amount</c> and Assignment's clearance queries.
/// </summary>
public static class TransactionMath
{
    /// <summary>Whether the transaction has live ledger rows, that is, whether it is posted.</summary>
    public static Task<bool> IsPostedAsync(this AccountingDbContext db, long transactionId, CancellationToken ct = default) =>
        db.Ledgers.AnyAsync(l => l.TransactionId == transactionId, ct);

    /// <summary>
    /// The transaction amount in its own currency. A posted transaction reports the amount on its main side. An unposted one
    /// computes it from its line items, adding VAT that is not included in the line amount.
    /// </summary>
    public static async Task<decimal> GetAmountAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        if (transaction.Id != 0 && await db.IsPostedAsync(transaction.Id, ct))
        {
            var side = transaction.Credited ? EntryType.Credit : EntryType.Debit;
            var query = db.Ledgers.Where(l => l.TransactionId == transaction.Id && l.EntryType == side && l.CurrencyId == transaction.CurrencyId);
            if (!transaction.Compound)
            {
                query = query.Where(l => l.PostAccountId == transaction.AccountId);
            }

            return await query.SumAsync(l => l.Amount / l.Rate, ct);
        }

        decimal amount = 0;
        foreach (var item in transaction.GetLineItems())
        {
            if (item.Credited == transaction.Credited)
            {
                continue;
            }

            amount += item.NetAmount;
            if (!item.VatInclusive)
            {
                // VAT is computed from the VATs the line has, applied or staged, as posting will compute it.
                amount += VatCalculator.Compute(item, item.GetVats()).Sum(v => v.Amount);
            }
        }

        return amount;
    }

    /// <summary>The transaction's balance: its amount less what it has assigned to other transactions.</summary>
    public static async Task<decimal> GetBalanceAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        var amount = await db.GetAmountAsync(transaction, ct);
        var assigned = await db.Assignments
            .Where(a => a.TransactionId == transaction.Id)
            .SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
        return amount - assigned;
    }

    /// <summary>The amount cleared against a transaction or balance (the sum of assignments that clear it), optionally as at a date.</summary>
    public static async Task<decimal> GetClearedAmountAsync(this AccountingDbContext db, string clearedType, long clearedId,
        DateTime? asAt = null, CancellationToken ct = default)
    {
        var query = db.Assignments.Where(a => a.ClearedId == clearedId && a.ClearedType == clearedType);
        if (asAt is { } date)
        {
            var end = Periods.EndOfDay(date);
            query = query.Where(a => a.AssignmentDate <= end);
        }

        return await query.SumAsync(a => (decimal?)a.Amount, ct) ?? 0m;
    }

    /// <summary>
    /// The VAT of a transaction: the total of its line items' VAT, and the total for each VAT code (keyed by the code, with
    /// <c>total</c> for the sum of all of them). This is the Laravel package's <c>vat</c> attribute.
    /// </summary>
    public static async Task<Dictionary<string, decimal>> GetVatAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        var lineItemIds = await db.LineItems.Where(l => l.TransactionId == transaction.Id).Select(l => l.Id).ToListAsync(ct);
        var applied = await db.AppliedVats.Include(a => a.Vat)
            .Where(a => lineItemIds.Contains(a.LineItemId))
            .ToListAsync(ct);

        var vats = new Dictionary<string, decimal> { ["total"] = 0m };
        foreach (var vat in applied)
        {
            var code = vat.Vat!.Code;
            vats["total"] += vat.Amount;
            vats[code] = vats.GetValueOrDefault(code) + vat.Amount;
        }

        return vats;
    }

    /// <summary>
    /// Whether a transaction can be assigned: its type is one that assigns, and no transaction has been cleared by it. This is
    /// the Laravel package's <c>assignable</c> predicate.
    /// </summary>
    public static async Task<bool> IsAssignableAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        if (!AccountingPipeline.Assignables.Contains(transaction.TransactionType))
        {
            return false;
        }

        return !await db.Assignments.AnyAsync(a => a.ClearedId == transaction.Id && a.ClearedType == ClearableType.Transaction, ct);
    }

    /// <summary>
    /// Whether a transaction can be cleared: its type is one that clears, and it has not assigned anything. This is
    /// the Laravel package's <c>clearable</c> predicate.
    /// </summary>
    public static async Task<bool> IsClearableAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        if (!AccountingPipeline.Clearables.Contains(transaction.TransactionType))
        {
            return false;
        }

        return !await db.Assignments.AnyAsync(a => a.TransactionId == transaction.Id, ct);
    }

    /// <summary>
    /// The record an attachment names (its type is the full name of its class, and its id is the record's). Null when the
    /// transaction has no attachment. This is the Laravel package's <c>attachment</c> relation.
    /// </summary>
    public static async Task<object?> GetAttachmentAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        if (transaction.AttachmentType is null || transaction.AttachmentId is not { } id)
        {
            return null;
        }

        var type = Type.GetType(transaction.AttachmentType)
            ?? throw new InvalidOperationException($"The attachment type {transaction.AttachmentType} is not known.");
        return await db.FindAsync(type, [id], ct);
    }
}
