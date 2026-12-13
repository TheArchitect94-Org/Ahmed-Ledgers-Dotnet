using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>A posting of a voucher: its account, side and amount in the reporting currency, its cost centre code, and its tax code and amount when it carries a tax.</summary>
public sealed record VoucherLine(string AccountCode, string AccountName, Side Side, decimal Amount, string? CostCentreCode, string? TaxCode,
    decimal? TaxAmount);

/// <summary>An entry laid out as a voucher: its header, its postings, its source documents and the debit and credit totals of its postings.</summary>
public sealed record VoucherResult(Entry Entry, string? PartyName, string? PartyCode, IReadOnlyList<VoucherLine> Lines,
    IReadOnlyList<SourceDocument> Documents, decimal Debit, decimal Credit);

/// <summary>Lays out one entry of an entity as a voucher.</summary>
public static class Voucher
{
    /// <summary>The non-deleted entry with its postings in the reporting currency, in posting order. Throws <see cref="EntryNotFound"/> when the entity has no such entry.</summary>
    public static async Task<VoucherResult> GetAsync(LedgerDbContext db, Entity entity, long entryId, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var entry = await db.Unscoped<Entry>()
                        .FirstOrDefaultAsync(e => e.Id == entryId && e.EntityId == entity.Id && e.DeletedAt == null, ct)
                    ?? throw new EntryNotFound(entryId);

        var postings = await db.Unscoped<Posting>()
            .Where(p => p.EntryId == entry.Id)
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        var accounts = await db.Accounts.IgnoreQueryFilters()
            .Where(a => a.EntityId == entity.Id)
            .ToDictionaryAsync(a => a.Id, a => (a.Name, a.Code), ct);
        var costCentres = await db.CostCentres.IgnoreQueryFilters()
            .Where(c => c.EntityId == entity.Id)
            .ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var taxes = await db.Taxes.IgnoreQueryFilters()
            .Where(t => t.EntityId == entity.Id)
            .ToDictionaryAsync(t => t.Id, t => t.Code, ct);
        var party = entry.PartyId is { } partyId
            ? await db.Unscoped<Party>().FirstOrDefaultAsync(p => p.Id == partyId && p.EntityId == entity.Id, ct)
            : null;

        var lines = postings.Select(p =>
        {
            var (name, code) = accounts[p.PostAccountId];
            return new VoucherLine(
                code.ToString(CultureInfo.InvariantCulture),
                name,
                p.Side,
                p.Amount,
                p.CostCentreId is { } costCentreId ? costCentres[costCentreId] : null,
                p.TaxId is { } taxId ? taxes[taxId] : null,
                p.TaxId is null ? null : (decimal?)p.Amount);
        }).ToList();

        var documents = await EntryDocuments.DocumentsOfAsync(db, entry.Id, ct);
        return new VoucherResult(entry, party?.Name, party?.Code, lines, documents,
            lines.Where(l => l.Side == Side.Debit).Sum(l => l.Amount),
            lines.Where(l => l.Side == Side.Credit).Sum(l => l.Amount));
    }
}
