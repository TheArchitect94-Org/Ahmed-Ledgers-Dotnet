using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class StatementOfAccountTests
{
    private static readonly int Year = DateTime.Now.Year;

    private static async Task<Party> PartyAsync(Harness h, string code)
    {
        var party = new Party { Code = code, Name = "Party " + code, Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        await h.Db.SaveChangesAsync();
        return party;
    }

    private static Entry Invoice(Account receivable, Account revenue, decimal amount, Party party, DateTime date)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = date;
        invoice.Narration = "Invoice";
        invoice.PartyId = party.Id;
        invoice.AddLine(Harness.Line(revenue, amount));
        return invoice;
    }

    private static Entry Receipt(Account receivable, Account bank, decimal amount, Party party, DateTime date)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = date;
        receipt.Narration = "Receipt";
        receipt.PartyId = party.Id;
        receipt.AddLine(Harness.Line(bank, amount));
        return receipt;
    }

    [Fact]
    public async Task StatementShowsTheMovementsAndTheAgingOfWhatIsOwed()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var a = await PartyAsync(h, "A");
        var b = await PartyAsync(h, "B");

        var invoiceA = Invoice(receivable, revenue, 1000m, a, new DateTime(Year, 1, 10));
        var receiptA = Receipt(receivable, bank, 600m, a, new DateTime(Year, 1, 20));
        var invoiceB = Invoice(receivable, revenue, 300m, b, new DateTime(Year, 1, 12));
        foreach (var entry in new[] { invoiceA, receiptA, invoiceB })
        {
            await h.Db.PostAsync(entry);
        }

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = new DateTime(Year, 1, 20),
            EntryId = receiptA.Id,
            TargetId = invoiceA.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 600m,
        });
        await h.Db.SaveChangesAsync();

        var result = await StatementOfAccount.GetAsync(h.Db, a, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31), default, receivable);

        Assert.Equal(a.Id, result.Party.Id);
        Assert.Equal(0m, result.OpeningBalance);
        Assert.Equal(400m, result.ClosingBalance);
        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(1000m, result.Rows[0].Debit);
        Assert.Equal(600m, result.Rows[1].Credit);
        Assert.Equal(400m, result.Rows[1].RunningBalance);
        Assert.Equal(new PartyAgingBucket("current", 400m), result.Aging[0]);
        Assert.Equal(400m, result.Aging.Sum(bucket => bucket.Amount));
    }

    [Fact]
    public async Task OpeningBalanceIsTheBalanceBeforeTheStartAndTheAgingIsAtTheEnd()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var a = await PartyAsync(h, "A");
        var invoice = Invoice(receivable, revenue, 1000m, a, new DateTime(Year, 1, 10));
        await h.Db.PostAsync(invoice);

        var result = await StatementOfAccount.GetAsync(h.Db, a, new DateTime(Year, 2, 1), new DateTime(Year, 2, 28), default, receivable);

        Assert.Empty(result.Rows);
        Assert.Equal(1000m, result.OpeningBalance);
        Assert.Equal(1000m, result.ClosingBalance);
        Assert.Equal(1000m, result.Aging.Sum(bucket => bucket.Amount));
        Assert.Equal(new PartyAgingBucket("current", 0m), result.Aging[0]);
        Assert.Equal(new PartyAgingBucket("31 - 90 days", 1000m), result.Aging[1]);
    }
}
