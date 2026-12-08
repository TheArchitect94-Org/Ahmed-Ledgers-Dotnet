using Accounting;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/ClientInvoiceTest.php.</summary>
public class ClientInvoiceTests
{
    [Fact]
    public async Task CreateClientInvoiceTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);

        var invoice = new ClientInvoice { AccountId = clientAccount.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        h.Db.Transactions.Add(invoice);
        await h.Db.SaveChangesAsync();

        Assert.Equal(clientAccount.Id, invoice.AccountId);
        Assert.Equal($"IN0{h.Period.PeriodCount}/0001", invoice.TransactionNo);
    }

    [Fact]
    public async Task PostClientInvoiceTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var vat = await h.VatAsync(16);

        var invoice = new ClientInvoice { AccountId = clientAccount.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        var lineItem = Harness.LineItem(revenue, 100);
        lineItem.AddVat(vat);
        invoice.AddLineItem(lineItem);

        await h.Db.PostAsync(invoice);

        var ledgers = await h.Db.Ledgers.OrderBy(l => l.Id).ToListAsync();
        var debits = ledgers.Where(l => l.EntryType == EntryType.Debit).ToList();
        var credits = ledgers.Where(l => l.EntryType == EntryType.Credit).ToList();

        var debit = debits[0];
        var credit = credits[0];
        Assert.Equal(clientAccount.Id, debit.PostAccountId);
        Assert.Equal(revenue.Id, debit.FolioAccountId);
        Assert.Equal(clientAccount.Id, credit.FolioAccountId);
        Assert.Equal(revenue.Id, credit.PostAccountId);
        Assert.Equal(100m, debit.Amount);
        Assert.Equal(100m, credit.Amount);

        var vatDebit = debits[1];
        var vatCredit = credits[1];
        Assert.Equal(clientAccount.Id, vatDebit.PostAccountId);
        Assert.Equal(vat.AccountId, vatDebit.FolioAccountId);
        Assert.Equal(clientAccount.Id, vatCredit.FolioAccountId);
        Assert.Equal(vat.AccountId, vatCredit.PostAccountId);
        Assert.Equal(16m, vatDebit.Amount);
        Assert.Equal(16m, vatCredit.Amount);

        Assert.Equal(116m, await h.Db.GetAmountAsync(invoice));
    }

    [Fact]
    public async Task ClientInvoiceLineItemAccount()
    {
        await using var h = await Harness.CreateAsync();
        var clientAccount = await h.AccountAsync(AccountType.Receivable);
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var vat = await h.VatAsync(16);

        var ex = await Assert.ThrowsAsync<LineItemAccount>(async () =>
        {
            var invoice = new ClientInvoice { AccountId = clientAccount.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
            var lineItem = Harness.LineItem(reconciliation, 100);
            lineItem.AddVat(vat);
            invoice.AddLineItem(lineItem);
            await h.Db.PostAsync(invoice);
        });

        Assert.Equal("Client Invoice LineItem Account must be of type Operating Revenue", ex.Message);
    }

    [Fact]
    public async Task ClientInvoiceMainAccount()
    {
        await using var h = await Harness.CreateAsync();
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var vat = await h.VatAsync(16);

        var ex = await Assert.ThrowsAsync<MainAccount>(async () =>
        {
            var invoice = new ClientInvoice { AccountId = reconciliation.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
            var lineItem = Harness.LineItem(revenue, 100);
            lineItem.AddVat(vat);
            invoice.AddLineItem(lineItem);
            await h.Db.PostAsync(invoice);
        });

        Assert.Equal("Client Invoice Main Account must be of type Receivable", ex.Message);
    }

    [Fact]
    public async Task ClientInvoiceFind()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);

        var transaction = new ClientInvoice { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        h.Db.Transactions.Add(transaction);
        await h.Db.SaveChangesAsync();

        var found = await h.Db.Transactions.OfType<ClientInvoice>().FirstAsync(t => t.Id == transaction.Id);
        Assert.Equal(transaction.TransactionNo, found.TransactionNo);
    }
}
