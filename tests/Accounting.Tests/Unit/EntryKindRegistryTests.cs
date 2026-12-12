using Accounting;
using Accounting.Entries;
using Accounting.Exceptions;
using Accounting.Models;

namespace Accounting.Tests.Unit;

public class EntryKindRegistryTests
{
    public static IEnumerable<object[]> KindData => Enum.GetValues<EntryKind>().Select(k => new object[] { k });

    public static IEnumerable<object[]> FixedKindData => Enum.GetValues<EntryKind>()
        .Where(k => k != EntryKind.Journal)
        .Select(k => new object[] { k });

    private static Entry NewEntry(EntryKind kind) => kind switch
    {
        EntryKind.CashSale => new CashSale(),
        EntryKind.Invoice => new SalesInvoice(),
        EntryKind.CreditNote => new CreditNote(),
        EntryKind.Receipt => new SalesReceipt(),
        EntryKind.CashPurchase => new CashPurchase(),
        EntryKind.Bill => new PurchaseBill(),
        EntryKind.DebitNote => new DebitNote(),
        EntryKind.Payment => new PurchasePayment(),
        EntryKind.Contra => new BankTransfer(),
        EntryKind.Journal => new JournalEntry(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    [Fact]
    public void EveryEntryKindHasADefinition()
    {
        Assert.Equal(Enum.GetValues<EntryKind>().Length, EntryKindRegistry.All.Count);
        foreach (var kind in Enum.GetValues<EntryKind>())
        {
            Assert.Equal(kind, EntryKindRegistry.For(kind).Kind);
        }
    }

    [Theory]
    [MemberData(nameof(KindData))]
    public void RegistryCodeEqualsEntryKindsCode(EntryKind kind) =>
        Assert.Equal(EntryKinds.Code(kind), EntryKindRegistry.For(kind).Code);

    [Fact]
    public void UnknownEntryKindThrows() =>
        Assert.Throws<UnknownEntryKind>(() => EntryKindRegistry.For((EntryKind)999));

    [Theory]
    [MemberData(nameof(FixedKindData))]
    public void FixedSideMatchesTheCreditedValueOfTheEntry(EntryKind kind)
    {
        var definition = EntryKindRegistry.For(kind);
        var entry = NewEntry(kind);

        Assert.Equal(definition.MainSide == Side.Credit, entry.Credited);

        entry.Credited = !entry.Credited;
        Assert.Equal(definition.MainSide == Side.Credit, entry.Credited);
    }

    [Theory]
    [MemberData(nameof(KindData))]
    public void SettlementFlagsMatchTheSettlementLists(EntryKind kind)
    {
        var definition = EntryKindRegistry.For(kind);

        Assert.Equal(Settlement.Assignables.Contains(kind), definition.CanSettle);
        Assert.Equal(Settlement.Clearables.Contains(kind), definition.CanBeSettled);
    }
}
