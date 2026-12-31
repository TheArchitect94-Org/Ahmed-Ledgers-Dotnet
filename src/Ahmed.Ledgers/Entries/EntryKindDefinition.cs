using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Entries;

/// <summary>How an entry kind posts its lines.</summary>
public enum PostingRule
{
    /// <summary>Lines post to the side opposite the main account.</summary>
    Standard,

    /// <summary>Each line posts to its own side.</summary>
    Compound,
}

/// <summary>
/// The fixed rules of one entry kind. An empty <c>MainAccountTypes</c> or <c>LineAccountTypes</c> means any type.
/// A null <c>MainSide</c> means the entry chooses its side.
/// </summary>
public sealed record EntryKindDefinition(
    EntryKind Kind,
    string Code,
    Side? MainSide,
    AccountType[] MainAccountTypes,
    AccountType[] LineAccountTypes,
    bool AllowsTax,
    bool AllowsCompound,
    bool CanSettle,
    bool CanBeSettled,
    PostingRule PostingRule);
