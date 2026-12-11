using Accounting;
using Accounting.Exceptions;
using Microsoft.EntityFrameworkCore;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>Adding a line item or VAT is checked at the call, as upstream's addLineItem and addVat check it, not at save.</summary>
public class AddLineItemTests
{
    [Fact]
    public async Task RedundantAccountIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var ex = await Assert.ThrowsAsync<RedundantTransaction>(() => h.Db.AddLineItemAsync(journal, Harness.LineItem(bank, 50)));
        Assert.Equal("A Transaction Main Account cannot be one of the Line Item Accounts", ex.Message);
        Assert.Empty(journal.StagedLineItems);
    }

    [Fact]
    public async Task VatChargeIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank);
        var vat = await h.VatAsync(16);
        var receipt = new ClientReceipt { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "receipt" };
        var line = Harness.LineItem(bank, 100);
        line.AddVat(vat);

        var ex = await Assert.ThrowsAsync<VatCharge>(() => h.Db.AddLineItemAsync(receipt, line));
        Assert.Equal("Client Receipt LineItems cannot be Charged VAT", ex.Message);
        Assert.Empty(receipt.StagedLineItems);
    }

    [Fact]
    public async Task LineItemAccountIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank, "Bank line");
        var invoice = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice" };

        var ex = await Assert.ThrowsAsync<LineItemAccount>(() => h.Db.AddLineItemAsync(invoice, Harness.LineItem(bank, 50)));
        Assert.Equal("Client Invoice LineItem Account must be of type Operating Revenue", ex.Message);
        Assert.Empty(invoice.StagedLineItems);
    }

    [Fact]
    public async Task ForeignCurrencyIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable");
        var usd = await h.CurrencyAsync("USD");
        var usdBank = await h.AccountAsync(AccountType.Bank, "USD bank", usd);
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var ex = await Assert.ThrowsAsync<InvalidCurrency>(() => h.Db.AddLineItemAsync(journal, Harness.LineItem(usdBank, 50)));
        Assert.Equal("Transaction Currency must be the same as the Bank: USD bank Account Currency", ex.Message);
        Assert.Empty(journal.StagedLineItems);
    }

    [Fact]
    public async Task LineItemAccountIsCheckedBeforeCurrency()
    {
        // As upstream's ClientInvoice::addLineItem: the type's account rule runs before the transaction's currency check
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var usd = await h.CurrencyAsync("USD");
        var usdBank = await h.AccountAsync(AccountType.Bank, "USD bank", usd);
        var invoice = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice" };

        var ex = await Assert.ThrowsAsync<LineItemAccount>(() => h.Db.AddLineItemAsync(invoice, Harness.LineItem(usdBank, 50)));
        Assert.Equal("Client Invoice LineItem Account must be of type Operating Revenue", ex.Message);
        Assert.Empty(invoice.StagedLineItems);
    }

    [Fact]
    public async Task PostedTransactionIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var other = await h.AccountAsync(AccountType.OperatingRevenue, "Other revenue");
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        journal.AddLineItem(Harness.LineItem(revenue, 50));
        await h.Db.PostAsync(journal);

        var ex = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.AddLineItemAsync(journal, Harness.LineItem(other, 20)));
        Assert.Equal("Cannot add LineItem to a posted Transaction", ex.Message);
        Assert.Empty(journal.StagedLineItems);
    }

    [Fact]
    public async Task ValidLineItemIsStaged()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        var item = Harness.LineItem(revenue, 75);

        Assert.True(await h.Db.AddLineItemAsync(journal, item));
        Assert.Single(journal.StagedLineItems);
        Assert.False(await h.Db.AddLineItemAsync(journal, item));

        await h.Db.PostAsync(journal);
        Assert.Equal(75m, await h.Db.GetAmountAsync(journal));
    }

    [Fact]
    public async Task VatIsRefusedOnAPostedLineAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        var item = Harness.LineItem(revenue, 50);
        journal.AddLineItem(item);
        await h.Db.PostAsync(journal);
        var vat = await h.VatAsync(10);

        var ex = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.AddVatAsync(item, vat));
        Assert.Equal("Cannot add Vat to a posted Transaction", ex.Message);
        Assert.Empty(item.GetVats());
    }

    [Fact]
    public async Task VatIsStagedOnAnUnpostedLine()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var item = Harness.LineItem(revenue, 50);
        var vat = await h.VatAsync(10);

        Assert.True(await h.Db.AddVatAsync(item, vat));
        Assert.Single(item.GetVats());
        Assert.False(await h.Db.AddVatAsync(item, vat));
    }
    /// <summary>A posted invoice with one line item and VAT, read back without any of its navigation properties.</summary>
    private static async Task<(ClientInvoice Invoice, LineItem Line, Vat Vat)> PostedInvoiceWithVatAsync(Harness h)
    {
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var vat = await h.VatAsync(16);
        var invoice = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        var line = Harness.LineItem(revenue, 100);
        line.AddVat(vat);
        invoice.AddLineItem(line);
        await h.Db.PostAsync(invoice);

        var freshInvoice = await h.Db.Transactions.AsNoTracking().OfType<ClientInvoice>().FirstAsync(t => t.Id == invoice.Id);
        var freshLine = await h.Db.LineItems.AsNoTracking().FirstAsync(l => l.Id == line.Id);
        return (freshInvoice, freshLine, vat);
    }

    [Fact]
    public async Task PostedLineItemCannotBeRemovedEvenWhenItsLedgersAreNotLoaded()
    {
        await using var h = await Harness.CreateAsync();
        var (invoice, line, _) = await PostedInvoiceWithVatAsync(h);
        Assert.Empty(line.Ledgers);

        var ex = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.RemoveLineItemAsync(invoice, line));
        Assert.Equal("Cannot remove LineItems from a posted Transaction", ex.Message);
    }

    [Fact]
    public async Task VatCannotBeRemovedFromAPostedLine()
    {
        await using var h = await Harness.CreateAsync();
        var (_, line, vat) = await PostedInvoiceWithVatAsync(h);

        var ex = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.RemoveVatAsync(line, vat));
        Assert.Equal("Cannot remove Vat from a posted Transaction", ex.Message);
    }
}
