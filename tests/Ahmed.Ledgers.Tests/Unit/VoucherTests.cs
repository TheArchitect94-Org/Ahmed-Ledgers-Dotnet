using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class VoucherTests
{
    [Fact]
    public async Task VoucherLaysOutThePostingsWithTheCostCentreAndTheTax()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var tax = await h.TaxAsync(10m);
        var party = new Party { Code = "A", Name = "Party A", Kind = PartyKind.Organisation, EntityId = h.Entity.Id };
        var costCentre = new CostCentre { Code = "CC1", Name = "Head office", EntityId = h.Entity.Id };
        h.Db.Parties.Add(party);
        h.Db.CostCentres.Add(costCentre);
        await h.Db.SaveChangesAsync();

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = new DateTime(DateTime.Now.Year, 1, 10);
        invoice.Narration = "Invoice";
        invoice.PartyId = party.Id;
        invoice.CostCentreId = costCentre.Id;
        var line = Harness.Line(revenue, 1000m);
        line.AddTax(tax);
        invoice.AddLine(line);
        await h.Db.PostAsync(invoice);

        var voucher = await Voucher.GetAsync(h.Db, h.Entity, invoice.Id);

        Assert.Equal(invoice.Id, voucher.Entry.Id);
        Assert.Equal("Party A", voucher.PartyName);
        Assert.Equal("A", voucher.PartyCode);
        Assert.Equal(4, voucher.Lines.Count);
        Assert.Empty(voucher.Documents);
        Assert.Equal(1100m, voucher.Debit);
        Assert.Equal(voucher.Debit, voucher.Credit);

        var sales = Assert.Single(voucher.Lines, l => l.AccountName == "Sales");
        Assert.Equal(Side.Credit, sales.Side);
        Assert.Equal(1000m, sales.Amount);
        Assert.Null(sales.CostCentreCode);
        Assert.Null(sales.TaxCode);
        Assert.Null(sales.TaxAmount);

        var debtorsNet = Assert.Single(voucher.Lines, l => l.AccountName == "Debtors" && l.TaxCode is null);
        Assert.Equal(Side.Debit, debtorsNet.Side);
        Assert.Equal(1000m, debtorsNet.Amount);
        Assert.Equal("CC1", debtorsNet.CostCentreCode);

        var taxed = voucher.Lines.Where(l => l.TaxCode is not null).ToList();
        Assert.Equal(2, taxed.Count);
        Assert.All(taxed, l => Assert.Equal(("V10", 100m), (l.TaxCode, l.TaxAmount)));
    }

    [Fact]
    public async Task AnEntryThatIsNotInTheEntityIsNotFound()
    {
        await using var h = await Harness.CreateAsync();

        await Assert.ThrowsAsync<EntryNotFound>(() => Voucher.GetAsync(h.Db, h.Entity, 999999));
    }
}
