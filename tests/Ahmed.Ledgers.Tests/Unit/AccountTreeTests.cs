using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class AccountTreeTests
{
    private static async Task<Account> ChildAsync(Harness h, Account parent, AccountType type, string name, Currency? currency = null)
    {
        var child = new Account
        {
            Name = name,
            AccountType = type,
            CurrencyId = (currency ?? h.Currency).Id,
            EntityId = h.Entity.Id,
            ParentAccountId = parent.Id,
        };
        h.Db.Accounts.Add(child);
        await h.Db.SaveChangesAsync();
        return child;
    }

    private static async Task BalanceAsync(Harness h, Account account, decimal value, Side side)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            BalanceType = side,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task ChildAccountIsSaved()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await h.AccountAsync(AccountType.Bank, "Bank group");

        var child = await ChildAsync(h, parent, AccountType.Bank, "Bank child");

        var saved = await h.Db.Accounts.IgnoreQueryFilters().AsNoTracking().FirstAsync(a => a.Id == child.Id);
        Assert.Equal(parent.Id, saved.ParentAccountId);
    }

    [Fact]
    public async Task ParentOfDifferentTypeIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await h.AccountAsync(AccountType.Bank, "Bank group");

        var error = await Assert.ThrowsAsync<InvalidParentAccount>(() => ChildAsync(h, parent, AccountType.Receivable, "Receivable child"));
        Assert.Equal("Parent Account must be of Type " + Labels.AccountType(h.Options, AccountType.Bank), error.Message);
    }

    [Fact]
    public async Task ParentOfDifferentCurrencyIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await h.AccountAsync(AccountType.Bank, "Bank group");
        var other = await h.CurrencyAsync("EUR");

        var error = await Assert.ThrowsAsync<InvalidParentAccount>(() => ChildAsync(h, parent, AccountType.Bank, "Bank child", other));
        Assert.Equal("Parent Account must have the same Currency", error.Message);
    }

    [Fact]
    public async Task SelfParentIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Bank, "Loop");
        account.ParentAccountId = account.Id;

        await Assert.ThrowsAsync<InvalidParentAccount>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task TwoAccountCycleIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var first = await h.AccountAsync(AccountType.Bank, "First");
        var second = await ChildAsync(h, first, AccountType.Bank, "Second");

        first.ParentAccountId = second.Id;

        await Assert.ThrowsAsync<AccountCycle>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task ParentWithPostingsCannotGainChild()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await h.AccountAsync(AccountType.Bank, "Posted");
        await h.PostingAsync(parent, Side.Debit, 10m, DateTime.Now);

        var error = await Assert.ThrowsAsync<InvalidParentAccount>(() => ChildAsync(h, parent, AccountType.Bank, "Late child"));
        Assert.Equal("Parent Account already has postings, balances or entries, so it cannot gain a child Account", error.Message);
    }

    [Fact]
    public async Task GroupCannotBeMainAccountOfEntry()
    {
        await using var h = await Harness.CreateAsync();
        var group = await h.AccountAsync(AccountType.Bank, "Group");
        await ChildAsync(h, group, AccountType.Bank, "Group child");

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = group.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "group main";
        var line = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        journal.AddLine(Harness.Line(line, 100, 1));

        await Assert.ThrowsAsync<GroupAccount>(() => h.Db.PostAsync(journal));
    }

    [Fact]
    public async Task GroupCannotBeLineAccountOfEntry()
    {
        await using var h = await Harness.CreateAsync();
        var main = await h.AccountAsync(AccountType.Bank, "Main");
        var group = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue group");
        await ChildAsync(h, group, AccountType.OperatingRevenue, "Revenue child");

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = main.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "group line";
        journal.AddLine(Harness.Line(group, 100, 1));

        var error = await Assert.ThrowsAsync<GroupAccount>(() => h.Db.PostAsync(journal));
        Assert.Equal(Labels.AccountType(h.Options, AccountType.OperatingRevenue) + ": Revenue group is a group account with child accounts and cannot be used in an entry or balance", error.Message);
    }

    [Fact]
    public async Task GroupCannotReceiveBalance()
    {
        await using var h = await Harness.CreateAsync();
        var group = await h.AccountAsync(AccountType.Bank, "Group");
        await ChildAsync(h, group, AccountType.Bank, "Group child");

        await Assert.ThrowsAsync<GroupAccount>(() => BalanceAsync(h, group, 100m, Side.Debit));
    }

    [Fact]
    public async Task ChartRollsLeavesUpIntoGroups()
    {
        await using var h = await Harness.CreateAsync();
        var group = await h.AccountAsync(AccountType.Bank, "Group");
        var leafA = await ChildAsync(h, group, AccountType.Bank, "Leaf A");
        var leafB = await ChildAsync(h, group, AccountType.Bank, "Leaf B");
        await BalanceAsync(h, leafA, 100m, Side.Debit);
        await BalanceAsync(h, leafB, 50m, Side.Debit);

        var now = DateTime.Now;
        var chart = await AccountTree.ChartAsync(h.Db, h.Entity, now, default);

        var a = await AccountBalances.ClosingBalanceAsync(h.Db, leafA, now, null);
        var b = await AccountBalances.ClosingBalanceAsync(h.Db, leafB, now, null);
        Assert.NotEqual(0m, a[h.Currency.Id]);
        Assert.Equal(a[h.Currency.Id] + b[h.Currency.Id], chart.Single(n => n.Account.Id == group.Id).ClosingByCurrency[h.Currency.Id]);
        Assert.Equal(a[h.Currency.Id], chart.Single(n => n.Account.Id == leafA.Id).ClosingByCurrency[h.Currency.Id]);

        var indexOfGroup = chart.ToList().FindIndex(n => n.Account.Id == group.Id);
        Assert.True(chart[indexOfGroup].IsGroup);
        Assert.Equal(0, chart[indexOfGroup].Depth);
        Assert.Equal(1, chart.Single(n => n.Account.Id == leafB.Id).Depth);
        Assert.True(chart.ToList().FindIndex(n => n.Account.Id == leafA.Id) > indexOfGroup);
    }

    [Fact]
    public async Task SoftDeleteOfGroupIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var group = await h.AccountAsync(AccountType.Bank, "Group");
        await ChildAsync(h, group, AccountType.Bank, "Group child");

        h.Db.Accounts.Remove(group);

        await Assert.ThrowsAsync<HangingChildAccounts>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task DescendantIdsCoverEveryLevelBelowTheAccount()
    {
        await using var h = await Harness.CreateAsync();
        var root = await h.AccountAsync(AccountType.Bank, "Root");
        var middle = await ChildAsync(h, root, AccountType.Bank, "Middle");
        var leaf = await ChildAsync(h, middle, AccountType.Bank, "Leaf");

        var descendants = await AccountTree.DescendantIdsAsync(h.Db, root.Id, default);

        Assert.Equal(new[] { middle.Id, leaf.Id }.OrderBy(id => id), descendants.OrderBy(id => id));
        Assert.Empty(await AccountTree.DescendantIdsAsync(h.Db, leaf.Id, default));
    }

    [Fact]
    public async Task ParentGivenByNavigationOfDifferentTypeIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var parent = await h.AccountAsync(AccountType.Bank, "Bank group");
        h.Db.Accounts.Add(new Account
        {
            Name = "Receivable child",
            AccountType = AccountType.Receivable,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
            ParentAccount = parent,
        });

        var error = await Assert.ThrowsAsync<InvalidParentAccount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Parent Account must be of Type " + Labels.AccountType(h.Options, AccountType.Bank), error.Message);
    }

    [Fact]
    public async Task NewParentGivenByNavigationOfDifferentTypeIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        var parent = new Account
        {
            Name = "New bank group",
            AccountType = AccountType.Bank,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        h.Db.Accounts.Add(new Account
        {
            Name = "Receivable child",
            AccountType = AccountType.Receivable,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
            ParentAccount = parent,
        });

        var error = await Assert.ThrowsAsync<InvalidParentAccount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Parent Account must be of Type " + Labels.AccountType(h.Options, AccountType.Bank), error.Message);
    }

    [Fact]
    public async Task NewParentGivenByNavigationIsSavedWithChild()
    {
        await using var h = await Harness.CreateAsync();
        var parent = new Account
        {
            Name = "New bank group",
            AccountType = AccountType.Bank,
            EntityId = h.Entity.Id,
        };
        var child = new Account
        {
            Name = "New bank child",
            AccountType = AccountType.Bank,
            EntityId = h.Entity.Id,
            ParentAccount = parent,
        };
        h.Db.Accounts.Add(child);
        h.Db.Accounts.Add(parent);

        await h.Db.SaveChangesAsync();

        Assert.Equal(h.Currency.Id, parent.CurrencyId);
        Assert.Equal(parent.Id, child.ParentAccountId);
        Assert.Equal(h.Currency.Id, child.CurrencyId);
    }
}
