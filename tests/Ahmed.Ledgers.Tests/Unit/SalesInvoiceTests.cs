using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class SalesInvoiceTests
{
    [Fact]
    public async Task CreateSalesInvoiceEntry()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = clientAccount.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        h.Db.Entries.Add(invoice);
        await h.Db.SaveChangesAsync();

        Assert.Equal(clientAccount.Id, invoice.AccountId);
        Assert.Equal($"IN0{h.Period.PeriodCount}/0001", invoice.Number);
    }

    [Fact]
    public async Task PostSalesInvoiceEntry()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var tax = await h.TaxAsync(16);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = clientAccount.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        var entryLine = Harness.Line(revenue, 100);
        entryLine.AddTax(tax);
        invoice.AddLine(entryLine);

        await h.Db.PostAsync(invoice);

        var postings = await h.Db.Postings.OrderBy(l => l.Id).ToListAsync();
        var debits = postings.Where(l => l.Side == Side.Debit).ToList();
        var credits = postings.Where(l => l.Side == Side.Credit).ToList();

        var debit = debits[0];
        var credit = credits[0];
        Assert.Equal(clientAccount.Id, debit.PostAccountId);
        Assert.Equal(revenue.Id, debit.CounterAccountId);
        Assert.Equal(clientAccount.Id, credit.CounterAccountId);
        Assert.Equal(revenue.Id, credit.PostAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);

        var taxDebit = debits[1];
        var taxCredit = credits[1];
        Assert.Equal(clientAccount.Id, taxDebit.PostAccountId);
        Assert.Equal(tax.AccountId, taxDebit.CounterAccountId);
        Assert.Equal(clientAccount.Id, taxCredit.CounterAccountId);
        Assert.Equal(tax.AccountId, taxCredit.PostAccountId);
        Assert.Equal(16m, taxDebit.Amount);
        Assert.Equal(16m, taxCredit.Amount);

        Assert.Equal(116m, await h.Db.GetAmountAsync(invoice));
    }

    [Fact]
    public async Task SalesInvoiceLineAccount()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var tax = await h.TaxAsync(16);

        var ex = await Assert.ThrowsAsync<LineAccount>(async () =>
        {
            var invoice = Harness.NewEntry(EntryKind.Invoice);
            invoice.AccountId = clientAccount.Id;
            invoice.EntryDate = DateTime.Now;
            invoice.Narration = "invoice";
            var entryLine = Harness.Line(reconciliation, 100);
            entryLine.AddTax(tax);
            invoice.AddLine(entryLine);
            await h.Db.PostAsync(invoice);
        });

        Assert.Equal("Client Invoice Line Account must be of type Operating Revenue", ex.Message);
    }

    [Fact]
    public async Task SalesInvoiceMainAccount()
    {
        await using var h = await Harness.CreateAsync();
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var tax = await h.TaxAsync(16);

        var ex = await Assert.ThrowsAsync<MainAccount>(async () =>
        {
            var invoice = Harness.NewEntry(EntryKind.Invoice);
            invoice.AccountId = reconciliation.Id;
            invoice.EntryDate = DateTime.Now;
            invoice.Narration = "invoice";
            var entryLine = Harness.Line(revenue, 100);
            entryLine.AddTax(tax);
            invoice.AddLine(entryLine);
            await h.Db.PostAsync(invoice);
        });

        Assert.Equal("Client Invoice Main Account must be of type Receivable", ex.Message);
    }

    [Fact]
    public async Task SalesInvoiceFind()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        var entry = Harness.NewEntry(EntryKind.Invoice);
        entry.AccountId = account.Id;
        entry.EntryDate = DateTime.Now;
        entry.Narration = "invoice";
        h.Db.Entries.Add(entry);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Entries.FirstAsync(t => t.Id == entry.Id);
        Assert.Equal(EntryKind.Invoice, found.EntryKind);
        Assert.Equal(entry.Number, found.Number);
    }
}
