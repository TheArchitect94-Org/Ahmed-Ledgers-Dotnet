using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>One entry line carrying one tax: its net amount, the tax amount on it, and whether the tax is output or input.</summary>
public sealed record TaxDetailRow(DateTime EntryDate, string EntryNumber, string TaxCode, string TaxName, decimal Rate, string LineAccountName,
    decimal LineNetAmount, decimal TaxAmount, string Direction);

/// <summary>The taxable base, output tax and input tax of a tax over a period, as in the tax summary.</summary>
public sealed record TaxDetailTotal(Tax Tax, decimal Base, decimal OutputTax, decimal InputTax);

/// <summary>The line rows of the taxes over a period, and the totals of each tax.</summary>
public sealed record TaxDetailResult(IReadOnlyList<TaxDetailRow> Rows, IReadOnlyList<TaxDetailTotal> Totals);

/// <summary>The entry lines that carry a tax over a period, one row for each line and tax.</summary>
public static class TaxDetail
{
    private sealed record LineInfo(long LineId, DateTime EntryDate, string EntryNumber, string AccountName, bool Credited);

    /// <summary>The rows of the lines that carry a tax in the period, by date then entry number, optionally for one tax, with the totals of each tax.</summary>
    public static async Task<TaxDetailResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end, long? taxId = null,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var first = start.Date;
        var last = PeriodMath.EndOfDay(end);

        var taxes = await db.Unscoped<Tax>()
            .Where(t => t.EntityId == entity.Id && (taxId == null || t.Id == taxId))
            .ToDictionaryAsync(t => t.Id, ct);
        var taxPostings = await TaxSummary.TaxPostingsAsync(db, entity, first, last, ct);
        var baseByLine = await TaxSummary.NetByLineAsync(db, entity, first, last, ct);
        var applied = await TaxSummary.AppliedAsync(db, entity, ct);
        var lines = (await (from l in db.Unscoped<EntryLine>()
                            join e in db.Unscoped<Entry>() on l.EntryId equals e.Id
                            join a in db.Accounts.IgnoreQueryFilters() on l.AccountId equals a.Id
                            where l.EntityId == entity.Id
                            select new LineInfo(l.Id, e.EntryDate, e.Number, a.Name, l.Credited))
            .ToListAsync(ct))
            .ToDictionary(l => l.LineId);

        var rows = applied
            .Where(a => taxes.ContainsKey(a.TaxId) && lines.ContainsKey(a.LineId) && baseByLine.ContainsKey(a.LineId))
            .Select(a => (a.LineId, a.TaxId))
            .OrderBy(a => lines[a.LineId].EntryDate)
            .ThenBy(a => lines[a.LineId].EntryNumber, StringComparer.Ordinal)
            .ThenBy(a => a.LineId)
            .ThenBy(a => taxes[a.TaxId].Code, StringComparer.Ordinal)
            .Select(a => Row(taxes[a.TaxId], lines[a.LineId], baseByLine[a.LineId], taxPostings))
            .ToList();

        var summary = await TaxSummary.GetAsync(db, entity, start, end, ct);
        var totals = summary
            .Where(s => taxes.ContainsKey(s.TaxId))
            .Select(s => new TaxDetailTotal(taxes[s.TaxId], s.TaxableBase, s.OutputTax, s.InputTax))
            .ToList();

        return new TaxDetailResult(rows, totals);
    }

    private static TaxDetailRow Row(Tax tax, LineInfo line, decimal lineNet, List<TaxPosting> taxPostings)
    {
        var net = taxPostings
            .Where(p => p.TaxId == tax.Id && p.LineId == line.LineId && p.PostAccountId == tax.AccountId)
            .Sum(p => p.Side == Side.Credit ? p.Amount : -p.Amount);
        var output = net > 0m || (net == 0m && line.Credited);

        return new TaxDetailRow(line.EntryDate, line.EntryNumber, tax.Code, tax.Name, tax.Rate, line.AccountName, lineNet,
            Math.Abs(net), output ? "Output" : "Input");
    }
}
