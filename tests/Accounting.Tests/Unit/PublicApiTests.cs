using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>The members that upstream exposes publicly are public here too. The test project can see internals, so this checks the modifiers.</summary>
public class PublicApiTests
{
    [Fact]
    public void UpstreamPublicMembersArePublic()
    {
        Assert.True(typeof(Assignment).GetField("Assignables")!.IsPublic);
        Assert.True(typeof(Assignment).GetField("Clearables")!.IsPublic);
        Assert.True(typeof(Account).GetField("Purchasables")!.IsPublic);
        Assert.True(typeof(AccountingPipeline).GetMethod("TransactionNumberAsync")!.IsPublic);
    }

    [Fact]
    public async Task TransactionNumberAsyncGivesTheNextNumber()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var first = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        first.AddLineItem(Harness.LineItem(revenue, 10));
        await h.Db.PostAsync(first);

        var next = await AccountingPipeline.TransactionNumberAsync(h.Db, TransactionType.JN, DateTime.Now);
        Assert.Equal(first.TransactionNo[..^4] + "0002", next);
    }
}
