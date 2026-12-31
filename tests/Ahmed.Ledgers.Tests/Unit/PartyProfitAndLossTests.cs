using Ahmed.Ledgers;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class PartyProfitAndLossTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<Party> PartyAsync(Harness h, string code)
    {
        var party = new Party { Code = code, Name = "Party " + code, IsActive = true, Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
    }

    private static Entry Document(EntryKind kind, Account main, Account line, decimal amount, Party? party, DateTime date)
    {
        var entry = Harness.NewEntry(kind);
        entry.AccountId = main.Id;
        entry.EntryDate = date;
        entry.Narration = kind.ToString();
        entry.PartyId = party?.Id;
        entry.AddLine(Harness.Line(line, amount));
        return entry;
    }

    [Fact]
    public async Task RanksCustomersByRevenueAndListsPartylessRowLast()
    {
        await using var h = await Harness.CreateAsync();
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var creditors = await h.AccountAsync(AccountType.Payable, "Creditors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var rent = await h.AccountAsync(AccountType.OperatingExpense, "Rent");
        var acme = await PartyAsync(h, "ACME");
        var bolt = await PartyAsync(h, "BOLT");
        var supplier = await PartyAsync(h, "SUPPLY");
        var day = new DateTime(Year, 4, 1);

        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 1000m, acme, day));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 400m, bolt, day));
        await h.Db.PostAsync(Document(EntryKind.Bill, creditors, rent, 250m, supplier, day));
        await h.Db.PostAsync(Document(EntryKind.Invoice, debtors, sales, 300m, null, day));

        var result = await PartyProfitAndLoss.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31), default);

        Assert.Equal(new[] { "ACME", "BOLT", "SUPPLY", null }, result.Rows.Select(r => r.Party?.Code).ToArray());

        var first = result.Rows[0];
        Assert.Equal((1000m, 0m, 1000m, 1), (first.Revenue, first.Expense, first.Result, first.Rank));

        var second = result.Rows[1];
        Assert.Equal((400m, 0m, 400m, 2), (second.Revenue, second.Expense, second.Result, second.Rank));

        var third = result.Rows[2];
        Assert.Equal((0m, 250m, -250m, (int?)null), (third.Revenue, third.Expense, third.Result, third.Rank));

        var partyless = result.Rows[3];
        Assert.Equal((300m, 0m, 300m, (int?)null), (partyless.Revenue, partyless.Expense, partyless.Result, partyless.Rank));
        Assert.Null(partyless.Party);

        Assert.Equal(1700m, result.TotalRevenue);
        Assert.Equal(250m, result.TotalExpense);
        Assert.Equal(1450m, result.TotalResult);
    }
}
