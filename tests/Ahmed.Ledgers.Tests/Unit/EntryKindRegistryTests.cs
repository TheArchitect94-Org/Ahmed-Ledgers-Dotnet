using Ahmed.Ledgers;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntryKindRegistryTests
{
    public static IEnumerable<object[]> KindData => Enum.GetValues<EntryKind>().Select(k => new object[] { k });

    public static IEnumerable<object[]> FixedKindData => Enum.GetValues<EntryKind>()
        .Where(k => k != EntryKind.Journal)
        .Select(k => new object[] { k });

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
        var entry = Harness.NewEntry(kind);

        Assert.Equal(definition.MainSide == Side.Credit, entry.Credited);

        entry.Credited = !entry.Credited;
        Assert.Equal(definition.MainSide == Side.Credit, entry.Credited);
    }

    [Theory]
    [MemberData(nameof(FixedKindData))]
    public void OnlyJournalEntriesCanBeCompound(EntryKind kind)
    {
        var entry = Harness.NewEntry(kind);

        Assert.Throws<CompoundNotAllowed>(() => entry.Compound = true);
        Assert.False(entry.Compound);
    }

    [Fact]
    public void JournalEntriesCanBeCompound()
    {
        var entry = Harness.NewEntry(EntryKind.Journal);

        entry.Compound = true;
        Assert.True(entry.Compound);
    }

    [Theory]
    [MemberData(nameof(KindData))]
    public void SettlementFlagsMatchTheSettlementLists(EntryKind kind)
    {
        var definition = EntryKindRegistry.For(kind);

        Assert.Equal(Settlement.Settleables.Contains(kind), definition.CanSettle);
        Assert.Equal(Settlement.Clearables.Contains(kind), definition.CanBeSettled);
    }
}
