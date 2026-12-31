using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>An entry of a receivable or payable that is not fully settled at a date, with what has been settled and how long it is overdue.</summary>
public sealed record OpenItemRow(Entry Entry, Party? Party, DateTime DueDate, decimal Amount, decimal Settled, decimal Outstanding,
    int DaysOverdue);

/// <summary>The totals of the open items of a listing.</summary>
public sealed record OpenItemTotals(decimal Amount, decimal Settled, decimal Outstanding);

/// <summary>The open items of a listing, with their totals.</summary>
public sealed record OpenItemsResult(IReadOnlyList<OpenItemRow> Rows, OpenItemTotals Totals);

/// <summary>The entries of the receivable or payable accounts of an entity that are not fully settled at an end date.</summary>
public static class OpenItems
{
    /// <summary>The open items of a type, in entry date then id order. Amounts are in the reporting currency.</summary>
    public static async Task<OpenItemsResult> GetAsync(LedgerDbContext db, Entity entity, DateTime endDate, AccountType type,
        CancellationToken ct = default)
    {
        if (type is not (AccountType.Receivable or AccountType.Payable))
        {
            throw new ArgumentException("Open items are listed for receivable or payable accounts only.", nameof(type));
        }

        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(endDate);

        var accountIds = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id && a.DeletedAt == null && a.AccountType == type)
            .Select(a => a.Id)
            .ToListAsync(ct);
        var entries = await db.Unscoped<Entry>()
            .Where(e => e.EntityId == entity.Id && e.DeletedAt == null && e.EntryDate <= last && accountIds.Contains(e.AccountId))
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);
        var parties = await db.Unscoped<Party>()
            .Where(p => p.EntityId == entity.Id)
            .ToDictionaryAsync(p => p.Id, ct);

        var rows = new List<OpenItemRow>();
        foreach (var entry in entries)
        {
            if (!Settlement.Clearables.Contains(entry.EntryKind))
            {
                continue;
            }

            if (entry.EntryKind == EntryKind.Journal
                && ((type == AccountType.Receivable && entry.Credited) || (type == AccountType.Payable && !entry.Credited)))
            {
                continue;
            }

            var rate = (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct)).Rate;
            var amount = await db.GetAmountAsync(entry, ct) * rate;
            var settled = await db.GetClearedAmountAsync(SettlementTarget.Entry, entry.Id, endDate, ct) * rate;
            var outstanding = amount - settled;
            if (outstanding == 0m)
            {
                continue;
            }

            var dueDate = entry.EntryDate.AddDays(db.LedgerOptions.DefaultCreditTermDays);
            var party = entry.PartyId is { } partyId && parties.TryGetValue(partyId, out var found) ? found : null;
            var daysOverdue = Math.Max(0, (int)(endDate.Date - dueDate.Date).TotalDays);
            rows.Add(new OpenItemRow(entry, party, dueDate, amount, settled, outstanding, daysOverdue));
        }

        var totals = new OpenItemTotals(rows.Sum(r => r.Amount), rows.Sum(r => r.Settled), rows.Sum(r => r.Outstanding));
        return new OpenItemsResult(rows, totals);
    }
}
