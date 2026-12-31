using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class PartyAgingTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<Party> PartyAsync(Harness h, string code)
    {
        var party = new Party { Code = code, Name = "Party " + code, Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
    }

    private static Entry Invoice(Account receivable, Account revenue, decimal amount, Party? party, DateTime date)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = date;
        invoice.Narration = "Invoice";
        invoice.PartyId = party?.Id;
        invoice.AddLine(Harness.Line(revenue, amount));
        return invoice;
    }

    [Fact]
    public async Task EachPartyIsAgedInItsBracketAndTheItemsWithNoPartyComeLast()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var a = await PartyAsync(h, "A");
        var b = await PartyAsync(h, "B");

        var invoices = new[]
        {
            Invoice(receivable, revenue, 1000m, a, new DateTime(Year, 1, 10)),
            Invoice(receivable, revenue, 400m, b, new DateTime(Year, 6, 1)),
            Invoice(receivable, revenue, 250m, null, new DateTime(Year, 5, 1)),
        };
        foreach (var invoice in invoices)
        {
            await h.Db.PostAsync(invoice);
        }

        var result = await PartyAging.GetAsync(h.Db, h.Entity, new DateTime(Year, 6, 30), AccountType.Receivable);

        Assert.Equal(3, result.Rows.Count);
        Assert.Equal("A", result.Rows[0].Party!.Code);
        Assert.Equal(1000m, result.Rows[0].Brackets["91 - 180 days"]);
        Assert.Equal(1000m, result.Rows[0].Total);
        Assert.Equal("B", result.Rows[1].Party!.Code);
        Assert.Equal(400m, result.Rows[1].Brackets["current"]);
        Assert.Null(result.Rows[2].Party);
        Assert.Equal(250m, result.Rows[2].Brackets["31 - 90 days"]);
        Assert.Equal(250m, result.Rows[2].Total);
        Assert.Equal(400m, result.Brackets["current"]);
        Assert.Equal(250m, result.Brackets["31 - 90 days"]);
        Assert.Equal(1000m, result.Brackets["91 - 180 days"]);
        Assert.Equal(0m, result.Brackets["365+ (bad debts)"]);
        Assert.Equal(1650m, result.Total);
    }
}
