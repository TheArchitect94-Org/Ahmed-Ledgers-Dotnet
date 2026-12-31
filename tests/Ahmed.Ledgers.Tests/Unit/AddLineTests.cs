using Ahmed.Ledgers;
using Ahmed.Ledgers.Exceptions;
using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class AddEntryLineTests
{
    [Fact]
    public async Task RedundantAccountIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";

        var ex = await Assert.ThrowsAsync<RedundantEntry>(() => h.Db.AddLineAsync(journal, Harness.Line(bank, 50)));
        Assert.Equal("An Entry Main Account cannot be one of the Line Accounts", ex.Message);
        Assert.Empty(journal.StagedLines);
    }

    [Fact]
    public async Task TaxChargeIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank);
        var tax = await h.TaxAsync(16);
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        var line = Harness.Line(bank, 100);
        line.AddTax(tax);

        var ex = await Assert.ThrowsAsync<TaxCharge>(() => h.Db.AddLineAsync(receipt, line));
        Assert.Equal("Client Receipt Lines cannot be Charged Tax", ex.Message);
        Assert.Empty(receipt.StagedLines);
    }

    [Fact]
    public async Task LineAccountIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var bank = await h.AccountAsync(AccountType.Bank, "Bank line");
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";

        var ex = await Assert.ThrowsAsync<LineAccount>(() => h.Db.AddLineAsync(invoice, Harness.Line(bank, 50)));
        Assert.Equal("Client Invoice Line Account must be of type Operating Revenue", ex.Message);
        Assert.Empty(invoice.StagedLines);
    }

    [Fact]
    public async Task ForeignCurrencyIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var receivable = await h.AccountAsync(AccountType.Receivable, "Receivable");
        var usd = await h.CurrencyAsync("USD");
        var usdBank = await h.AccountAsync(AccountType.Bank, "USD bank", usd);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";

        var ex = await Assert.ThrowsAsync<InvalidCurrency>(() => h.Db.AddLineAsync(journal, Harness.Line(usdBank, 50)));
        Assert.Equal("Entry Currency must be the same as the Bank: USD bank Account Currency", ex.Message);
        Assert.Empty(journal.StagedLines);
    }

    [Fact]
    public async Task LineAccountIsCheckedBeforeCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var usd = await h.CurrencyAsync("USD");
        var usdBank = await h.AccountAsync(AccountType.Bank, "USD bank", usd);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";

        var ex = await Assert.ThrowsAsync<LineAccount>(() => h.Db.AddLineAsync(invoice, Harness.Line(usdBank, 50)));
        Assert.Equal("Client Invoice Line Account must be of type Operating Revenue", ex.Message);
        Assert.Empty(invoice.StagedLines);
    }

    [Fact]
    public async Task PostedEntryIsRefusedAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var other = await h.AccountAsync(AccountType.OperatingRevenue, "Other revenue");
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.AddLine(Harness.Line(revenue, 50));
        await h.Db.PostAsync(journal);

        var ex = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.AddLineAsync(journal, Harness.Line(other, 20)));
        Assert.Equal("Cannot add EntryLine to a posted Entry", ex.Message);
        Assert.Empty(journal.StagedLines);
    }

    [Fact]
    public async Task ValidLineIsStaged()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        var item = Harness.Line(revenue, 75);

        Assert.True(await h.Db.AddLineAsync(journal, item));
        Assert.Single(journal.StagedLines);
        Assert.False(await h.Db.AddLineAsync(journal, item));

        await h.Db.PostAsync(journal);
        Assert.Equal(75m, await h.Db.GetAmountAsync(journal));
    }

    [Fact]
    public async Task TaxIsRefusedOnAPostedLineAtTheCall()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        var item = Harness.Line(revenue, 50);
        journal.AddLine(item);
        await h.Db.PostAsync(journal);
        var tax = await h.TaxAsync(10);

        var ex = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.AddTaxAsync(item, tax));
        Assert.Equal("Cannot add Tax to a posted Entry", ex.Message);
        Assert.Empty(item.GetTaxes());
    }

    [Fact]
    public async Task TaxIsStagedOnAnUnpostedLine()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue, "Revenue");
        var item = Harness.Line(revenue, 50);
        var tax = await h.TaxAsync(10);

        Assert.True(await h.Db.AddTaxAsync(item, tax));
        Assert.Single(item.GetTaxes());
        Assert.False(await h.Db.AddTaxAsync(item, tax));
    }
    private static async Task<(Entry Invoice, EntryLine Line, Tax Tax)> PostedInvoiceWithTaxAsync(Harness h)
    {
        var receivable = await h.AccountAsync(AccountType.Receivable);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var tax = await h.TaxAsync(16);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = receivable.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        var line = Harness.Line(revenue, 100);
        line.AddTax(tax);
        invoice.AddLine(line);
        await h.Db.PostAsync(invoice);

        var freshInvoice = await h.Db.Entries.AsNoTracking().FirstAsync(t => t.Id == invoice.Id);
        Assert.Equal(EntryKind.Invoice, freshInvoice.EntryKind);
        var freshLine = await h.Db.Lines.AsNoTracking().FirstAsync(l => l.Id == line.Id);
        return (freshInvoice, freshLine, tax);
    }

    [Fact]
    public async Task PostedLineCannotBeRemovedEvenWhenItsPostingsAreNotLoaded()
    {
        await using var h = await Harness.CreateAsync();
        var (invoice, line, _) = await PostedInvoiceWithTaxAsync(h);
        Assert.Empty(line.Postings);

        var ex = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.RemoveLineAsync(invoice, line));
        Assert.Equal("Cannot remove Lines from a posted Entry", ex.Message);
    }

    [Fact]
    public async Task TaxCannotBeRemovedFromAPostedLine()
    {
        await using var h = await Harness.CreateAsync();
        var (_, line, tax) = await PostedInvoiceWithTaxAsync(h);

        var ex = await Assert.ThrowsAsync<PostedEntry>(() => h.Db.RemoveTaxAsync(line, tax));
        Assert.Equal("Cannot remove Tax from a posted Entry", ex.Message);
    }
}
