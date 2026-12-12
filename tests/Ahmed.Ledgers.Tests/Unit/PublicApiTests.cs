using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class PublicApiTests
{
    [Fact]
    public void ExpectedMembersArePublic()
    {
        Assert.True(typeof(Settlement).GetField("Settleables")!.IsPublic);
        Assert.True(typeof(Settlement).GetField("Clearables")!.IsPublic);
        Assert.True(typeof(Account).GetField("Purchasables")!.IsPublic);
        Assert.True(typeof(LedgerPipeline).GetMethod("EntryNumberAsync")!.IsPublic);
    }

    [Fact]
    public async Task EntryNumberAsyncGivesTheNextNumber()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var first = Harness.NewEntry(EntryKind.Journal);
        first.AccountId = bank.Id;
        first.EntryDate = DateTime.Now;
        first.Narration = "journal";
        first.AddLine(Harness.Line(revenue, 10));
        await h.Db.PostAsync(first);

        var next = await LedgerPipeline.EntryNumberAsync(h.Db, EntryKind.Journal, DateTime.Now);
        Assert.Equal(first.Number[..^4] + "0002", next);
    }
}
