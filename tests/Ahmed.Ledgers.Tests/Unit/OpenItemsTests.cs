using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Tests.Unit;

public class OpenItemsTests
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

    private sealed record Ledger(Entry InvoiceA, Entry InvoiceB, Entry ReceiptA, Account Receivable);

    private static async Task<Ledger> SetUpAsync(Harness h, DateTime settledOn)
    {
        var receivable = await h.AccountAsync(AccountType.Receivable, "Debtors");
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Sales");
        var bank = await h.AccountAsync(AccountType.Bank, "Bank");
        var a = await PartyAsync(h, "A");
        var b = await PartyAsync(h, "B");

        var invoiceA = Invoice(receivable, revenue, 1000m, a, new DateTime(Year, 1, 10));
        var invoiceB = Invoice(receivable, revenue, 400m, b, new DateTime(Year, 1, 11));
        var receiptA = Receipt(receivable, bank, 600m, a, new DateTime(Year, 1, 20));
        foreach (var entry in new[] { invoiceA, invoiceB, receiptA })
        {
            await h.Db.PostAsync(entry);
        }

        h.Db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = settledOn,
            EntryId = receiptA.Id,
            TargetId = invoiceA.Id,
            TargetType = SettlementTarget.Entry,
            Amount = 600m,
        });
        await h.Db.SaveChangesAsync();

        return new Ledger(invoiceA, invoiceB, receiptA, receivable);
    }

    [Fact]
    public async Task OutstandingIsTheAmountLessWhatIsSettledByTheEndDate()
    {
        await using var h = await Harness.CreateAsync();
        var l = await SetUpAsync(h, new DateTime(Year, 1, 20));

        var result = await OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 31), AccountType.Receivable);

        Assert.Equal(2, result.Rows.Count);
        var first = result.Rows[0];
        Assert.Equal(l.InvoiceA.Id, first.Entry.Id);
        Assert.Equal("A", first.Party!.Code);
        Assert.Equal(new DateTime(Year, 2, 9), first.DueDate);
        Assert.Equal(1000m, first.Amount);
        Assert.Equal(600m, first.Settled);
        Assert.Equal(400m, first.Outstanding);
        Assert.Equal(0, first.DaysOverdue);
        var second = result.Rows[1];
        Assert.Equal(l.InvoiceB.Id, second.Entry.Id);
        Assert.Equal(400m, second.Outstanding);
        Assert.Equal(new DateTime(Year, 2, 10), second.DueDate);
        Assert.Equal(new OpenItemTotals(1400m, 600m, 800m), result.Totals);
    }

    [Fact]
    public async Task DaysOverdueCountsFromTheDueDate()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h, new DateTime(Year, 1, 20));

        var result = await OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 2, 19), AccountType.Receivable);

        Assert.Equal(10, result.Rows[0].DaysOverdue);
        Assert.Equal(9, result.Rows[1].DaysOverdue);
    }

    [Fact]
    public async Task SettlementsAndEntriesAfterTheEndDateAreIgnored()
    {
        await using var h = await Harness.CreateAsync();
        await SetUpAsync(h, new DateTime(Year, 1, 20));

        var result = await OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 1, 15), AccountType.Receivable);

        Assert.Equal(2, result.Rows.Count);
        Assert.Equal(new OpenItemTotals(1400m, 0m, 1400m), result.Totals);
    }

    [Fact]
    public async Task PayablesAreListedOnlyForTheirType()
    {
        await using var h = await Harness.CreateAsync();
        var payable = await h.AccountAsync(AccountType.Payable, "Creditors");
        var expense = await h.AccountAsync(AccountType.OperatingExpense, "Rent");
        var supplier = await PartyAsync(h, "S");
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = payable.Id;
        bill.EntryDate = new DateTime(Year, 3, 1);
        bill.Narration = "Bill";
        bill.PartyId = supplier.Id;
        bill.AddLine(Harness.Line(expense, 250m));
        await h.Db.PostAsync(bill);

        var payables = await OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 3, 31), AccountType.Payable);
        var receivables = await OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 3, 31), AccountType.Receivable);

        var row = Assert.Single(payables.Rows);
        Assert.Equal(250m, row.Outstanding);
        Assert.Empty(receivables.Rows);
        await Assert.ThrowsAsync<ArgumentException>(() => OpenItems.GetAsync(h.Db, h.Entity, new DateTime(Year, 3, 31), AccountType.Bank));
    }
}
