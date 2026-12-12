using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Entries;

/// <summary>The fixed rules of every entry kind, which the entry classes and the save pipeline read.</summary>
public static class EntryKindRegistry
{
    private static readonly IReadOnlyList<EntryKindDefinition> Definitions =
    [
        new(EntryKind.CashSale, "CS", Side.Debit, [AccountType.Bank], [AccountType.OperatingRevenue],
            AllowsTax: true, AllowsCompound: false, CanSettle: false, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Invoice, "IN", Side.Debit, [AccountType.Receivable], [AccountType.OperatingRevenue],
            AllowsTax: true, AllowsCompound: false, CanSettle: false, CanBeSettled: true, PostingRule: PostingRule.Standard),
        new(EntryKind.CreditNote, "CN", Side.Credit, [AccountType.Receivable], [AccountType.OperatingRevenue],
            AllowsTax: true, AllowsCompound: false, CanSettle: true, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Receipt, "RC", Side.Credit, [AccountType.Receivable], [AccountType.Bank],
            AllowsTax: false, AllowsCompound: false, CanSettle: true, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.CashPurchase, "CP", Side.Credit, [AccountType.Bank], Account.Purchasables.ToArray(),
            AllowsTax: true, AllowsCompound: false, CanSettle: false, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Bill, "BL", Side.Credit, [AccountType.Payable], Account.Purchasables.ToArray(),
            AllowsTax: true, AllowsCompound: false, CanSettle: false, CanBeSettled: true, PostingRule: PostingRule.Standard),
        new(EntryKind.DebitNote, "DN", Side.Debit, [AccountType.Payable], Account.Purchasables.ToArray(),
            AllowsTax: true, AllowsCompound: false, CanSettle: true, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Payment, "PY", Side.Debit, [AccountType.Payable], [AccountType.Bank],
            AllowsTax: false, AllowsCompound: false, CanSettle: true, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Contra, "CE", Side.Debit, [AccountType.Bank], [AccountType.Bank],
            AllowsTax: false, AllowsCompound: false, CanSettle: false, CanBeSettled: false, PostingRule: PostingRule.Standard),
        new(EntryKind.Journal, "JN", null, [], [],
            AllowsTax: true, AllowsCompound: true, CanSettle: true, CanBeSettled: true, PostingRule: PostingRule.Compound),
    ];

    private static readonly Dictionary<EntryKind, EntryKindDefinition> ByKind = Definitions.ToDictionary(d => d.Kind);

    /// <summary>Every entry kind definition, in enum order.</summary>
    public static IReadOnlyList<EntryKindDefinition> All => Definitions;

    /// <summary>The definition of an entry kind.</summary>
    public static EntryKindDefinition For(EntryKind kind) =>
        ByKind.TryGetValue(kind, out var definition) ? definition : throw new UnknownEntryKind(kind);
}
