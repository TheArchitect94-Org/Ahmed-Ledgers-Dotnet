namespace Ahmed.Ledgers.Models;

/// <summary>A party: a person or organisation that entries and postings can be tagged with.</summary>
public class Party : SegregatedModel
{
    /// <summary>Unique among the non-deleted parties of the entity, ignoring case.</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public PartyKind Kind { get; set; } = PartyKind.Person;

    public string? TaxNumber { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    /// <summary>Inactive parties are refused on new entries.</summary>
    public bool IsActive { get; set; } = true;
}
