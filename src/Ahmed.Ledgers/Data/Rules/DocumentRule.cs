using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data;

namespace Ahmed.Ledgers.Data.Rules;

internal sealed class DocumentRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && (entry.Entity is SourceDocument || entry.Entity is EntryDocument);

    public async Task ApplyAsync(LedgerDbContext db, EntityEntry entry, DateTime now, CancellationToken ct)
    {
        if (entry.Entity is SourceDocument document)
        {
            ProcessSourceDocument(document);
            return;
        }

        await ProcessEntryDocumentAsync(db, entry, (EntryDocument)entry.Entity, now, ct);
    }


    private static void ProcessSourceDocument(SourceDocument document)
    {
        if (!Enum.IsDefined(document.Kind))
        {
            throw new MissingDocumentKind();
        }

        document.Location = document.Location.Trim();
        if (document.Location.Length == 0)
        {
            throw new InvalidSourceDocument("location is required");
        }

        if (document.Location.Length > SourceDocument.MaxLocationLength)
        {
            throw new InvalidSourceDocument($"location is longer than {SourceDocument.MaxLocationLength} characters");
        }

        if (document.ContentHash is { } hash)
        {
            var normalised = hash.ToLowerInvariant();
            if (normalised.Length != 64 || !normalised.All(char.IsAsciiHexDigit))
            {
                throw new InvalidContentHash();
            }

            document.ContentHash = normalised;
        }

        document.DocumentDate = PeriodMath.ToSecond(document.DocumentDate);
    }

    private static async Task ProcessEntryDocumentAsync(LedgerDbContext db, EntityEntry tracked, EntryDocument link, DateTime now,
        CancellationToken ct)
    {
        var restored = tracked.State == EntityState.Modified && link.DeletedAt is null
            && tracked.OriginalValues.GetValue<DateTime?>(nameof(EntryDocument.DeletedAt)) is not null;
        if (tracked.State == EntityState.Modified && !restored)
        {
            if (tracked.Property(nameof(EntryDocument.EntryId)).IsModified || tracked.Property(nameof(EntryDocument.SourceDocumentId)).IsModified)
            {
                throw new InvalidSourceDocument("link cannot be moved to another Entry or document");
            }

            return;
        }

        var entry = link.Entry ?? (link.EntryId == 0 ? null : await db.Unscoped<Entry>().FirstOrDefaultAsync(e => e.Id == link.EntryId, ct))
            ?? throw new InvalidSourceDocument("requires an Entry");
        var document = link.SourceDocument ?? (link.SourceDocumentId == 0 ? null
            : await db.Unscoped<SourceDocument>().FirstOrDefaultAsync(d => d.Id == link.SourceDocumentId, ct))
            ?? throw new InvalidSourceDocument("requires a SourceDocument");

        if (link.EntryId == 0)
        {
            link.EntryId = entry.Id;
        }

        if (link.SourceDocumentId == 0)
        {
            link.SourceDocumentId = document.Id;
        }

        if (link.EntityId == 0)
        {
            link.EntityId = entry.EntityId;
        }

        if (link.EntityId != entry.EntityId || document.EntityId != entry.EntityId)
        {
            throw new InvalidSourceDocument("must belong to the same Entity as its Entry");
        }

        if (document.DeletedAt is not null)
        {
            throw new InvalidSourceDocument("is deleted");
        }

        await EnsureNotLinkedTwiceAsync(db, link, entry, document, ct);

        if (tracked.State == EntityState.Added)
        {
            link.AttachedAt = now;
        }
    }

    private static async Task EnsureNotLinkedTwiceAsync(LedgerDbContext db, EntryDocument link, Entry entry, SourceDocument document,
        CancellationToken ct)
    {
        var links = db.ChangeTracker.Entries<EntryDocument>()
            .Where(e => e.State is not (EntityState.Deleted or EntityState.Detached) && !ReferenceEquals(e.Entity, link))
            .Select(e => e.Entity)
            .Where(e => e.DeletedAt is null)
            .ToList();
        var sameEntry = links.Any(o => (ReferenceEquals(o.Entry, entry) || (entry.Id != 0 && o.EntryId == entry.Id))
            && (ReferenceEquals(o.SourceDocument, document) || (document.Id != 0 && o.SourceDocumentId == document.Id)));
        if (sameEntry)
        {
            throw new DuplicateDocumentLink(Labels.SourceDocument(document));
        }

        if (entry.Id == 0 || document.Id == 0)
        {
            return;
        }

        // Stored rows that are tracked are judged by their tracked copy above, so a link removed in this save does not count.
        var trackedIds = db.ChangeTracker.Entries<EntryDocument>().Select(e => e.Entity.Id).ToHashSet();
        var storedIds = await db.Unscoped<EntryDocument>()
            .Where(l => l.EntryId == entry.Id && l.SourceDocumentId == document.Id && l.DeletedAt == null)
            .Select(l => l.Id)
            .ToListAsync(ct);
        if (storedIds.Any(id => !trackedIds.Contains(id)))
        {
            throw new DuplicateDocumentLink(Labels.SourceDocument(document));
        }
    }

    internal static async Task<bool> IsLinkedAsync(LedgerDbContext db, SourceDocument document, CancellationToken ct)
    {
        var entries = db.ChangeTracker.Entries<EntryDocument>().Where(e => e.State != EntityState.Detached).ToList();
        if (entries.Any(e => e.State != EntityState.Deleted && e.Entity.DeletedAt is null
                             && (e.Entity.SourceDocumentId == document.Id || ReferenceEquals(e.Entity.SourceDocument, document))))
        {
            return true;
        }

        var trackedIds = entries.Select(e => e.Entity.Id).ToHashSet();
        var storedIds = await db.Unscoped<EntryDocument>()
            .Where(l => l.SourceDocumentId == document.Id && l.DeletedAt == null)
            .Select(l => l.Id)
            .ToListAsync(ct);
        return storedIds.Any(id => !trackedIds.Contains(id));
    }
}
