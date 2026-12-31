using Ahmed.Ledgers;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class JournalListingTests
{
    private static readonly int Year = DateTime.Now.Year;

    private sealed record Ledger(Account Bank, Account Debtors, Account Sales, Party Party, CostCentre CostCentre);

    private static async Task<Ledger> SetUpAsync(Harness h)
    {
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var debtors = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var sales = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var party = new Party { Code = "P1", Name = "Acme", Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        var costCentre = new CostCentre { Code = "CC1", Name = "North", IsActive = true, EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        h.Db.CostCentres.Add(costCentre);
        await h.Db.SaveChangesAsync();
        return new Ledger(bank, debtors, sales, party, costCentre);
    }

    private static Entry Invoice(Ledger l, decimal amount, DateTime date, string reference, Party? party = null, CostCentre? costCentre = null)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = l.Debtors.Id;
            e.EntryDate = date;
            e.Reference = reference;
            e.Narration = "Invoice " + reference;
            e.PartyId = party?.Id;
        });
        var line = Harness.Line(l.Sales, amount);
        line.CostCentreId = costCentre?.Id;
        invoice.AddLine(line);
        return invoice;
    }

    private static Entry Receipt(Ledger l, decimal amount, DateTime date)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt, e =>
        {
            e.AccountId = l.Debtors.Id;
            e.EntryDate = date;
            e.Narration = "Receipt";
        });
        receipt.AddLine(Harness.Line(l.Bank, amount));
        return receipt;
    }

    [Fact]
    public async Task ListsTheEntriesOfThePeriodInNumberOrderWithBalancedPostings()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);
        var invoice = Invoice(l, 100m, new DateTime(Year, 1, 10), "INV-1", l.Party);
        var receipt = Receipt(l, 40m, new DateTime(Year, 1, 12));
        await h.Db.PostAsync(invoice);
        await h.Db.PostAsync(receipt);
        await h.Db.PostAsync(Invoice(l, 300m, new DateTime(Year, 2, 5), "INV-2", costCentre: l.CostCentre));

        var rows = await JournalListing.GetEntriesAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 1, 31));

        Assert.Equal(2, rows.Count);
        var numbers = rows.Select(r => r.Number).ToList();
        Assert.Equal(numbers.OrderBy(n => n, StringComparer.Ordinal), numbers);

        var invoiceRow = rows.Single(r => r.Id == invoice.Id);
        Assert.Equal(EntryKind.Invoice, invoiceRow.EntryKind);
        Assert.Equal("INV-1", invoiceRow.Reference);
        Assert.Equal("Invoice INV-1", invoiceRow.Narration);
        Assert.Equal(l.Party.Id, invoiceRow.PartyId);
        Assert.Equal("P1", invoiceRow.PartyCode);
        Assert.Equal(100m, invoiceRow.Debit);
        Assert.Equal(100m, invoiceRow.Credit);
        Assert.Contains(invoiceRow.Lines, x => x.AccountName == "Debtors" && x.Side == Side.Debit && x.Amount == 100m);
        Assert.Contains(invoiceRow.Lines, x => x.AccountName == "Sales" && x.Side == Side.Credit && x.Amount == 100m);
        Assert.All(invoiceRow.Lines, x => Assert.Null(x.CostCentreCode));

        var receiptRow = rows.Single(r => r.Id == receipt.Id);
        Assert.Null(receiptRow.PartyId);
        Assert.Null(receiptRow.PartyCode);
        Assert.Equal(40m, receiptRow.Debit);
        Assert.Equal(40m, receiptRow.Credit);
    }

    [Fact]
    public async Task DayBookKeepsOnlyTheKindAndCarriesCostCentres()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);
        await h.Db.PostAsync(Invoice(l, 100m, new DateTime(Year, 1, 10), "INV-1"));
        await h.Db.PostAsync(Receipt(l, 40m, new DateTime(Year, 1, 12)));
        var second = Invoice(l, 300m, new DateTime(Year, 2, 5), "INV-2", costCentre: l.CostCentre);
        await h.Db.PostAsync(second);

        var rows = await JournalListing.DayBookAsync(h.Db, h.Entity, EntryKind.Invoice, new DateTime(Year, 1, 1), new DateTime(Year, 2, 28));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(EntryKind.Invoice, r.EntryKind));
        var sales = rows.Single(r => r.Id == second.Id).Lines.Single(x => x.AccountName == "Sales");
        Assert.Equal("CC1", sales.CostCentreCode);
        Assert.Equal(300m, sales.Amount);
        Assert.Equal(300m, rows.Single(r => r.Id == second.Id).Credit);
    }

    [Fact]
    public async Task TotalsOfTheListingMatch()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h);
        await h.Db.PostAsync(Invoice(l, 100m, new DateTime(Year, 1, 10), "INV-1"));
        await h.Db.PostAsync(Receipt(l, 40m, new DateTime(Year, 1, 12)));
        await h.Db.PostAsync(Invoice(l, 300m, new DateTime(Year, 2, 5), "INV-2"));

        var rows = await JournalListing.GetEntriesAsync(h.Db, h.Entity, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31));
        var totals = JournalListing.TotalsOf(rows);

        Assert.Equal(3, rows.Count);
        Assert.Equal(440m, totals.Debit);
        Assert.Equal(440m, totals.Credit);
    }

    [Fact]
    public async Task AnotherEntityIsRefused()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h);
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        await Assert.ThrowsAsync<EntityMismatch>(() =>
            JournalListing.GetEntriesAsync(h.Db, other, new DateTime(Year, 1, 1), new DateTime(Year, 12, 31)));
    }
}
