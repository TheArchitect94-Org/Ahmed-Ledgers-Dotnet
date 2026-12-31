using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class SourceDocumentTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    private static async Task<SourceDocument> DocumentAsync(Harness h, string number = "SUP-1", DateTime? documentDate = null,
        long? entityId = null)
    {
        var document = new SourceDocument
        {
            Kind = DocumentKind.Invoice,
            Number = number,
            DocumentDate = documentDate ?? DateTime.Now,
            Location = $"file:///documents/{number}.pdf",
            EntityId = entityId ?? h.Entity.Id,
        };
        h.Db.SourceDocuments.Add(document);
        await h.Db.SaveChangesAsync();
        return document;
    }

    private static async Task<Entry> SavedJournalAsync(Harness h, string narration = "journal")
    {
        var bank = await h.AccountAsync(AccountType.Bank);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = bank.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = narration;
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 100m));
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();
        return entry;
    }

    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Fact]
    public async Task CreatesADocumentAndLinksItToAnEntry()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var entry = await SavedJournalAsync(h);

        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var linked = Assert.Single(await EntryDocuments.DocumentsOfAsync(h.Db, entry.Id, default));
        Assert.Equal(document.Id, linked.Id);
        Assert.Equal(DocumentKind.Invoice, linked.Kind);
        Assert.Equal("SUP-1", linked.Number);
    }

    [Fact]
    public async Task AnEntryWithNoDocumentsIsValid()
    {
        await using var h = await Harness.CreateAsync();
        var entry = await SavedJournalAsync(h);

        Assert.NotEqual(0, entry.Id);
        Assert.Empty(await EntryDocuments.DocumentsOfAsync(h.Db, entry.Id, default));
    }

    [Fact]
    public async Task TwoDocumentsCanBeLinkedAndAreOrderedByDocumentDate()
    {
        await using var h = await Harness.CreateAsync();
        var later = await DocumentAsync(h, "SUP-2", DateTime.Now.AddDays(-1));
        var earlier = await DocumentAsync(h, "SUP-3", DateTime.Now.AddDays(-30));
        var entry = await SavedJournalAsync(h);

        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = later.Id, EntityId = h.Entity.Id });
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = earlier.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var documents = await EntryDocuments.DocumentsOfAsync(h.Db, entry.Id, default);
        Assert.Equal(new[] { earlier.Id, later.Id }, documents.Select(d => d.Id).ToArray());
    }

    [Fact]
    public async Task DuplicateLinkIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var entry = await SavedJournalAsync(h);
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        var error = await Assert.ThrowsAsync<DuplicateDocumentLink>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Source Document Invoice SUP-1 is already linked to this Entry", error.Message);
    }

    [Fact]
    public async Task DuplicateLinkInTheSameSaveIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var entry = Harness.NewEntry(EntryKind.Journal);
        entry.AccountId = (await h.AccountAsync(AccountType.Bank)).Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "journal";
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingExpense), 100m));
        entry.Documents.Add(new EntryDocument { SourceDocument = document, EntityId = h.Entity.Id });
        entry.Documents.Add(new EntryDocument { SourceDocument = document, EntityId = h.Entity.Id });
        h.Db.Entries.Add(entry);

        await Assert.ThrowsAsync<DuplicateDocumentLink>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task LinkAcrossEntitiesIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);
        var foreign = await DocumentAsync(h, "FOREIGN", entityId: other.Id);
        var entry = await SavedJournalAsync(h);

        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = foreign.Id, EntityId = h.Entity.Id });
        var error = await Assert.ThrowsAsync<InvalidSourceDocument>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Source Document must belong to the same Entity as its Entry", error.Message);
    }

    [Theory]
    [InlineData("not-a-hash")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0g")]
    [InlineData("9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a0")]
    public async Task InvalidContentHashIsRefused(string hash)
    {
        await using var h = await Harness.CreateAsync();
        h.Db.SourceDocuments.Add(new SourceDocument
        {
            Kind = DocumentKind.Receipt,
            DocumentDate = DateTime.Now,
            Location = "file:///receipt.pdf",
            ContentHash = hash,
        });

        await Assert.ThrowsAsync<InvalidContentHash>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task UppercaseContentHashIsStoredLowercase()
    {
        await using var h = await Harness.CreateAsync();
        var document = new SourceDocument
        {
            Kind = DocumentKind.Receipt,
            DocumentDate = DateTime.Now,
            Location = "file:///receipt.pdf",
            ContentHash = Hash.ToUpperInvariant(),
        };
        h.Db.SourceDocuments.Add(document);
        await h.Db.SaveChangesAsync();

        Assert.Equal(Hash, document.ContentHash);
        await using var fresh = h.ContextFor(h.Entity.Id);
        Assert.Equal(Hash, (await fresh.SourceDocuments.AsNoTracking().FirstAsync(d => d.Id == document.Id)).ContentHash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankLocationIsRefused(string location)
    {
        await using var h = await Harness.CreateAsync();
        h.Db.SourceDocuments.Add(new SourceDocument { Kind = DocumentKind.Other, DocumentDate = DateTime.Now, Location = location });

        var error = await Assert.ThrowsAsync<InvalidSourceDocument>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Source Document location is required", error.Message);
    }

    [Fact]
    public async Task LocationLongerThanTheLimitIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        h.Db.SourceDocuments.Add(new SourceDocument
        {
            Kind = DocumentKind.Other,
            DocumentDate = DateTime.Now,
            Location = new string('a', SourceDocument.MaxLocationLength + 1),
        });

        await Assert.ThrowsAsync<InvalidSourceDocument>(() => h.Db.SaveChangesAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task UndefinedKindIsRefused(int kind)
    {
        await using var h = await Harness.CreateAsync();
        h.Db.SourceDocuments.Add(new SourceDocument { Kind = (DocumentKind)kind, DocumentDate = DateTime.Now, Location = "file:///x.pdf" });

        await Assert.ThrowsAsync<MissingDocumentKind>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task RemovingALinkFromAPostedEntryIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var entry = await SavedJournalAsync(h);
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();
        await h.Db.PostAsync(entry);

        var link = await h.Db.EntryDocuments.SingleAsync(l => l.EntryId == entry.Id);
        h.Db.EntryDocuments.Remove(link);
        var error = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Cannot remove documents from a posted Entry", error.Message);
    }

    [Fact]
    public async Task AddingALinkToAPostedEntryIsAllowed()
    {
        await using var h = await Harness.CreateAsync();
        var entry = await SavedJournalAsync(h);
        await h.Db.PostAsync(entry);
        var document = await DocumentAsync(h, "LATE-1");

        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        Assert.Single(await EntryDocuments.DocumentsOfAsync(h.Db, entry.Id, default));
    }

    [Fact]
    public async Task SoftDeletingALinkedDocumentIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var entry = await SavedJournalAsync(h);
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        h.Db.SourceDocuments.Remove(document);
        var error = await Assert.ThrowsAsync<DocumentInUse>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Source Document Invoice SUP-1 cannot be deleted because entries use it", error.Message);
    }

    [Fact]
    public async Task SoftDeletingAnUnlinkedDocumentSucceeds()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);

        h.Db.SourceDocuments.Remove(document);
        await h.Db.SaveChangesAsync();

        Assert.NotNull(document.DeletedAt);
        Assert.Null(await h.Db.SourceDocuments.FirstOrDefaultAsync(d => d.Id == document.Id));
        Assert.NotNull(await h.Db.SourceDocuments.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.Id == document.Id));
    }

    [Fact]
    public async Task HelpersReturnTheLinkedRowsAndTheEntriesWithoutDocuments()
    {
        await using var h = await Harness.CreateAsync();
        var document = await DocumentAsync(h);
        var documented = await SavedJournalAsync(h, "documented");
        var bare = await SavedJournalAsync(h, "bare");
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = documented.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var usingEntries = await EntryDocuments.EntriesUsingAsync(h.Db, document.Id, default);
        Assert.Equal(new[] { documented.Id }, usingEntries.Select(e => e.Id).ToArray());

        var missing = await EntryDocuments.EntriesWithoutDocumentsAsync(h.Db, h.Entity, DateTime.Today.AddDays(-1), DateTime.Today, default);
        Assert.Contains(missing, e => e.Id == bare.Id);
        Assert.DoesNotContain(missing, e => e.Id == documented.Id);
    }

    [Fact]
    public async Task DocumentsDoNotChangeTheLedgerHash()
    {
        await using var h = await Harness.CreateAsync();
        var entry = await SavedJournalAsync(h);
        await h.Db.PostAsync(entry);
        Assert.True(await h.Db.HasIntegrityAsync(entry.Id));

        var document = await DocumentAsync(h, "AFTER-POST");
        h.Db.EntryDocuments.Add(new EntryDocument { EntryId = entry.Id, SourceDocumentId = document.Id, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        Assert.True(await h.Db.HasIntegrityAsync(entry.Id));
    }
}
