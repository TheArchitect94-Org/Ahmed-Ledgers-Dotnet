using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class SubLedgerTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<Party> PartyAsync(Harness h, string code)
    {
        var party = new Party
        {
            Code = code,
            Name = "Party " + code,
            IsActive = true,
            Kind = PartyKind.Organisation,
            EntityId = h.Entity.Id,
        };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
    }

    private static Entry Document(EntryKind kind, Account account, Account counter, decimal amount, Party? party, DateTime date)
    {
        var entry = Harness.NewEntry(kind);
        entry.AccountId = account.Id;
        entry.EntryDate = date;
        entry.Narration = kind.ToString();
        entry.PartyId = party?.Id;
        entry.AddLine(Harness.Line(counter, amount));
        return entry;
    }

    [Theory]
    [InlineData(AccountType.Receivable, AccountType.OperatingRevenue, EntryKind.Invoice, EntryKind.Receipt, 450)]
    [InlineData(AccountType.Payable, AccountType.OperatingExpense, EntryKind.Bill, EntryKind.Payment, -450)]
    public async Task ControlTotalEqualsTheControlAccountClosingBalance(AccountType controlType, AccountType counterType, EntryKind documentKind,
        EntryKind settlementKind, decimal expected)
    {
        await using var h = await Harness.CreateAsync();
        var control = await h.AccountAsync(controlType, "Control");
        var counter = await h.AccountAsync(counterType, "Counter");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var acme = await PartyAsync(h, "ACME");
        var beta = await PartyAsync(h, "BETA");
        await h.Db.PostAsync(Document(documentKind, control, counter, 300m, acme, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(Document(documentKind, control, counter, 200m, beta, new DateTime(Year, 1, 15)));
        await h.Db.PostAsync(Document(documentKind, control, counter, 50m, null, new DateTime(Year, 1, 20)));
        await h.Db.PostAsync(Document(settlementKind, control, bank, 100m, acme, new DateTime(Year, 2, 5)));

        var end = new DateTime(Year, 12, 31);
        var result = await SubLedger.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), end, controlType);
        var closing = (await h.Db.ClosingBalanceAsync(control, end))[h.Currency.Id];

        Assert.Equal(expected, closing);
        Assert.Equal(expected, result.ControlTotal);
        var codes = result.Groups.Select(g => g.Party?.Code).ToList();
        Assert.Equal(new string?[] { "ACME", "BETA", null }, codes);
    }

    [Fact]
    public async Task EachGroupHasItsOwnRowsAndTotals()
    {
        await using var h = await Harness.CreateAsync();
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var acme = await PartyAsync(h, "ACME");
        var beta = await PartyAsync(h, "BETA");
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 300m, acme, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 200m, beta, new DateTime(Year, 1, 15)));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 50m, null, new DateTime(Year, 1, 20)));
        await h.Db.PostAsync(Document(EntryKind.Receipt, debtors, bank, 100m, acme, new DateTime(Year, 2, 5)));

        var start = new DateTime(Year, 1, 1);
        var end = new DateTime(Year, 12, 31);
        var result = await SubLedger.GetAsync(h.Db, h.Entity, start, end, AccountType.Receivable);

        Assert.Equal(AccountType.Receivable, result.Type);
        var acmeGroup = result.Groups[0];
        Assert.Equal((0m, 300m, 100m, 200m), (acmeGroup.OpeningBalance, acmeGroup.DebitTotal, acmeGroup.CreditTotal, acmeGroup.ClosingBalance));
        Assert.Equal(2, acmeGroup.Rows.Count);
        Assert.Equal((100m, 200m), (acmeGroup.Rows[1].Credit, acmeGroup.Rows[1].RunningBalance));
        var statement = await PartyReport.StatementAsync(h.Db, acme, start, end, default, debtors);
        Assert.Equal(statement.ClosingBalance, acmeGroup.ClosingBalance);

        var betaGroup = result.Groups[1];
        Assert.Equal((0m, 200m, 0m, 200m), (betaGroup.OpeningBalance, betaGroup.DebitTotal, betaGroup.CreditTotal, betaGroup.ClosingBalance));
        Assert.Single(betaGroup.Rows);

        var partyless = result.Groups[2];
        Assert.Null(partyless.Party);
        Assert.Equal((0m, 50m, 0m, 50m), (partyless.OpeningBalance, partyless.DebitTotal, partyless.CreditTotal, partyless.ClosingBalance));
        Assert.Equal(450m, result.ControlTotal);
    }

    [Fact]
    public async Task OpeningBalanceIsTheBalanceBeforeThePeriodStart()
    {
        await using var h = await Harness.CreateAsync();
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var acme = await PartyAsync(h, "ACME");
        var beta = await PartyAsync(h, "BETA");
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 300m, acme, new DateTime(Year, 1, 10)));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 200m, beta, new DateTime(Year, 1, 15)));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 50m, null, new DateTime(Year, 1, 20)));
        await h.Db.PostAsync(Document(EntryKind.Receipt, debtors, bank, 100m, acme, new DateTime(Year, 2, 5)));

        var result = await SubLedger.GetAsync(h.Db, h.Entity, new DateTime(Year, 2, 1), new DateTime(Year, 12, 31), AccountType.Receivable);

        var acmeGroup = result.Groups[0];
        Assert.Equal((300m, 0m, 100m, 200m), (acmeGroup.OpeningBalance, acmeGroup.DebitTotal, acmeGroup.CreditTotal, acmeGroup.ClosingBalance));
        Assert.Single(acmeGroup.Rows);
        Assert.Empty(result.Groups[1].Rows);
        Assert.Equal(200m, result.Groups[1].OpeningBalance);
        Assert.Equal(450m, result.ControlTotal);
    }

    [Fact]
    public async Task ATypeOtherThanReceivableOrPayableIsRefused()
    {
        await using var h = await Harness.CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SubLedger.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31), AccountType.Bank));
    }
}
