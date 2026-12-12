using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>Source documents linked to entries, and the entries that have none.</summary>
public static class EntryDocuments
{
    /// <summary>The non-deleted documents linked to an entry, by document date then id.</summary>
    public static async Task<IReadOnlyList<SourceDocument>> DocumentsOfAsync(AccountingDbContext db, long entryId, CancellationToken ct)
    {
        return await (from link in db.EntryDocuments
                      join document in db.SourceDocuments on link.SourceDocumentId equals document.Id
                      where link.EntryId == entryId
                      orderby document.DocumentDate, document.Id
                      select document)
            .ToListAsync(ct);
    }

    /// <summary>The non-deleted entries that link to a document, by entry date then id.</summary>
    public static async Task<IReadOnlyList<Entry>> EntriesUsingAsync(AccountingDbContext db, long documentId, CancellationToken ct)
    {
        return await (from link in db.EntryDocuments
                      join entry in db.Entries on link.EntryId equals entry.Id
                      where link.SourceDocumentId == documentId
                      orderby entry.EntryDate, entry.Id
                      select entry)
            .ToListAsync(ct);
    }

    /// <summary>The non-deleted entries of the entity dated from <paramref name="start"/> to the end of <paramref name="end"/> that have no linked document.</summary>
    public static async Task<IReadOnlyList<Entry>> EntriesWithoutDocumentsAsync(AccountingDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var last = PeriodMath.EndOfDay(end);

        return await db.Entries
            .Where(e => e.EntityId == entity.Id && e.EntryDate >= start && e.EntryDate <= last && !e.Documents.Any())
            .OrderBy(e => e.EntryDate)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);
    }
}
