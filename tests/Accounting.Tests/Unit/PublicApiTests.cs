using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Entries;

namespace Accounting.Tests.Unit;

public class PublicApiTests
{
    [Fact]
    public void ExpectedMembersArePublic()
    {
        Assert.True(typeof(Settlement).GetField("Settleables")!.IsPublic);
        Assert.True(typeof(Settlement).GetField("Clearables")!.IsPublic);
        Assert.True(typeof(Account).GetField("Purchasables")!.IsPublic);
        Assert.True(typeof(AccountingPipeline).GetMethod("EntryNumberAsync")!.IsPublic);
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

        var next = await AccountingPipeline.EntryNumberAsync(h.Db, EntryKind.Journal, DateTime.Now);
        Assert.Equal(first.Number[..^4] + "0002", next);
    }
}
