namespace Ahmed.Ledgers.Models;

/// <summary>A document that supports entries, such as a supplier's invoice. The library stores a reference to the file, never the file.</summary>
public class SourceDocument : SegregatedModel
{
    /// <summary>The longest <see cref="Location"/> accepted.</summary>
    public const int MaxLocationLength = 2048;

    public DocumentKind Kind { get; set; }

    /// <summary>The document's own number, for example the supplier's invoice number.</summary>
    public string? Number { get; set; }

    public DateTime DocumentDate { get; set; }

    /// <summary>A reference to the file, such as a URI or a file path. Required, and at most 2048 characters.</summary>
    public string Location { get; set; } = "";

    /// <summary>The SHA-256 digest of the file as 64 lowercase hexadecimal characters, when set.</summary>
    public string? ContentHash { get; set; }

    public string? Notes { get; set; }
}

/// <summary>Links a <see cref="SourceDocument"/> to an <see cref="Entry"/>. A document can support several entries once each.</summary>
public class EntryDocument : SegregatedModel
{
    public long EntryId { get; set; }
    public Entry? Entry { get; set; }

    public long SourceDocumentId { get; set; }
    public SourceDocument? SourceDocument { get; set; }

    /// <summary>When the link was saved.</summary>
    public DateTime AttachedAt { get; set; }
}
