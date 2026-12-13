using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>A tax's rate, taxable base, output tax, input tax and net tax over a period, in the reporting currency.</summary>
public sealed record TaxSummaryRow(long TaxId, string Code, string Name, decimal Rate, decimal TaxableBase, decimal OutputTax, decimal InputTax,
    decimal NetTax);

/// <summary>The output, input and net tax of each tax of an entity over a period, from its postings.</summary>
public static class TaxSummary
{
    /// <summary>One row per tax of the entity: output and input tax from the tax account's postings, and the taxable base from the net of each line that carries the tax.</summary>
    public static async Task<IReadOnlyList<TaxSummaryRow>> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var taxes = await db.Unscoped<Tax>()
            .Where(t => t.EntityId == entity.Id)
            .OrderBy(t => t.Id)
            .ToListAsync(ct);

        var taxPostings = await TaxPostingsAsync(db, entity, first, last, ct);
        var baseByLine = await NetByLineAsync(db, entity, first, last, ct);
        var applied = await AppliedAsync(db, entity, ct);

        return taxes.Select(tax =>
        {
            var output = taxPostings
                .Where(p => p.TaxId == tax.Id && p.PostAccountId == tax.AccountId && p.Side == Side.Credit)
                .Sum(p => p.Amount);
            var input = taxPostings
                .Where(p => p.TaxId == tax.Id && p.PostAccountId == tax.AccountId && p.Side == Side.Debit)
                .Sum(p => p.Amount);
            var baseAmount = applied
                .Where(a => a.TaxId == tax.Id && baseByLine.ContainsKey(a.LineId))
                .Sum(a => baseByLine[a.LineId]);

            return new TaxSummaryRow(tax.Id, tax.Code, tax.Name, tax.Rate, baseAmount, output, input, output - input);
        }).ToList();
    }

    internal static async Task<List<TaxPosting>> TaxPostingsAsync(LedgerDbContext db, Entity entity, DateTime first, DateTime last,
        CancellationToken ct) =>
        await db.Unscoped<Posting>()
            .Where(p => p.EntityId == entity.Id && p.TaxId != null && p.PostingDate >= first && p.PostingDate <= last)
            .Select(p => new TaxPosting(p.TaxId, p.LineId, p.PostAccountId, p.Side, p.Amount))
            .ToListAsync(ct);

    internal static async Task<Dictionary<long, decimal>> NetByLineAsync(LedgerDbContext db, Entity entity, DateTime first, DateTime last,
        CancellationToken ct)
    {
        var lineRows = await (from p in db.Unscoped<Posting>()
                              join l in db.Unscoped<EntryLine>() on p.LineId equals l.Id
                              where p.EntityId == entity.Id && p.PostingDate >= first && p.PostingDate <= last && p.PostAccountId == l.AccountId
                              select new { LineId = l.Id, l.Credited, p.Side, p.Amount })
            .ToListAsync(ct);

        return lineRows
            .GroupBy(r => r.LineId)
            .ToDictionary(g => g.Key, g => g.Sum(r => (r.Credited ? 1m : -1m) * (r.Side == Side.Credit ? r.Amount : -r.Amount)));
    }

    internal static async Task<List<(long TaxId, long LineId)>> AppliedAsync(LedgerDbContext db, Entity entity, CancellationToken ct)
    {
        var applied = await (from a in db.Unscoped<AppliedTax>()
                             join l in db.Unscoped<EntryLine>() on a.LineId equals l.Id
                             where l.EntityId == entity.Id
                             select new { a.TaxId, a.LineId })
            .Distinct()
            .ToListAsync(ct);
        return applied.Select(a => (a.TaxId, a.LineId)).ToList();
    }
}

internal sealed record TaxPosting(long? TaxId, long? LineId, long PostAccountId, Side Side, decimal Amount);
