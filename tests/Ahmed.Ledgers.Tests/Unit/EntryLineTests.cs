using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Unit;

public class EntryLineTests
{
    private static async Task<Account> AccountAsync(Harness h, AccountType type) => await h.AccountAsync(type);

    private static async Task<Entry> PostInvoiceAsync(Harness h, Account client, params EntryLine[] lines)
    {
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        foreach (var line in lines)
        {
            invoice.AddLine(line);
        }

        await h.Db.PostAsync(invoice);
        return invoice;
    }

    private static async Task<decimal> ClosingAsync(Harness h, Account account) =>
        (await h.Db.ClosingBalanceAsync(account))[h.Currency.Id];

    private static EntryLine Line(Account account, decimal amount, decimal quantity = 1m) =>
        Harness.Line(account, amount, quantity);

    [Fact]
    public async Task LineRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";

        var account = await AccountAsync(h, AccountType.OperatingExpense);
        var taxAccount = await h.AccountAsync(AccountType.Control);
        var tax = await h.TaxAsync(16m, taxAccount);

        var entryLine = new EntryLine { AccountId = account.Id, Narration = "line", Quantity = 1m, Amount = 50m };
        entryLine.AddTax(tax);
        h.Db.Lines.Add(entryLine);
        await h.Db.SaveChangesAsync();

        journal.AddLine(entryLine);
        await h.Db.PostAsync(journal);

        var loaded = await h.Db.Lines
            .Include(l => l.Entry)
            .Include(l => l.Account)
            .Include(l => l.AppliedTaxes).ThenInclude(a => a.Tax).ThenInclude(v => v!.Account)
            .SingleAsync(l => l.Id == entryLine.Id);

        Assert.Equal(journal.Number, loaded.Entry!.Number);
        Assert.Equal(account.Name, loaded.Account!.Name);
        var applied = loaded.AppliedTaxes.Single();
        Assert.Equal(taxAccount.Name, applied.Tax!.Account!.Name);
        Assert.Equal(tax.Rate, applied.Tax.Rate);
        Assert.Equal($"EntryLine: {account.Name} for 50", Labels.EntryLine(h.Options, loaded, withType: true));
        Assert.Equal($"{account.Name} for 50", Labels.EntryLine(h.Options, loaded));
    }

    [Fact]
    public async Task LineEntityScope()
    {
        await using var h = await Harness.CreateAsync();

        // Another entity with a reporting currency, and an account in it, set up with nobody logged in
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();
        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();
        var account = new Account { Name = "Other account", AccountType = AccountType.OperatingExpense, CurrencyId = currency.Id, EntityId = other.Id };
        anonymous.Accounts.Add(account);
        await anonymous.SaveChangesAsync();

        await using var otherDb = h.ContextFor(other.Id);
        otherDb.Lines.Add(new EntryLine { AccountId = account.Id, Amount = 100m, EntityId = other.Id });
        await otherDb.SaveChangesAsync();

        Assert.Single(await otherDb.Lines.ToListAsync());
        Assert.Empty(await h.Db.Lines.ToListAsync());
    }

    [Fact]
    public async Task NegativeAmount()
    {
        await using var h = await Harness.CreateAsync();
        var entryLine = new EntryLine { AccountId = (await AccountAsync(h, AccountType.OperatingExpense)).Id, Amount = -100m };
        h.Db.Lines.Add(entryLine);

        var error = await Assert.ThrowsAsync<NegativeAmount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("EntryLine Amount cannot be negative", error.Message);
    }

    [Fact]
    public async Task NegativeQuantity()
    {
        await using var h = await Harness.CreateAsync();
        var entryLine = new EntryLine { AccountId = (await AccountAsync(h, AccountType.OperatingExpense)).Id, Amount = 100m, Quantity = -1m };
        h.Db.Lines.Add(entryLine);

        var error = await Assert.ThrowsAsync<NegativeQuantity>(() => h.Db.SaveChangesAsync());
        Assert.Equal("EntryLine Quantity cannot be negative", error.Message);
    }

    [Fact]
    public async Task TaxInclusiveAmount()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var taxAccount = await h.AccountAsync(AccountType.Control);
        var tax = await h.TaxAsync(16m, taxAccount);
        var client = await AccountAsync(h, AccountType.Receivable);

        // Tax exclusive: 100 plus 16% is 116 on the invoice
        var exclusive = Line(revenue, 100m);
        exclusive.AddTax(tax);
        var invoice = await PostInvoiceAsync(h, client, exclusive);
        Assert.Equal(116m, await h.Db.GetAmountAsync(invoice));
        Assert.Equal(116m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-16m, await ClosingAsync(h, taxAccount));

        // Tax inclusive: 100 is the invoice, and the revenue is 100 less the tax
        var revenue2 = await AccountAsync(h, AccountType.OperatingRevenue);
        var taxAccount2 = await h.AccountAsync(AccountType.Control);
        var tax2 = await h.TaxAsync(16m, taxAccount2);
        var client2 = await AccountAsync(h, AccountType.Receivable);
        var inclusive = Line(revenue2, 100m);
        inclusive.TaxInclusive = true;
        inclusive.AddTax(tax2);
        var invoice2 = await PostInvoiceAsync(h, client2, inclusive);

        Assert.Equal(100m, await h.Db.GetAmountAsync(invoice2));
        Assert.Equal(100m, await ClosingAsync(h, client2));
        Assert.Equal(-86.21m, Math.Round(await ClosingAsync(h, revenue2), 2));
        Assert.Equal(-13.79m, Math.Round(await ClosingAsync(h, taxAccount2), 2));
    }

    [Fact]
    public async Task SimpleMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var taxAccount = await h.AccountAsync(AccountType.Control);
        var tax5 = await h.TaxAsync(5m, taxAccount);
        var taxAccount2 = await h.AccountAsync(AccountType.Control);
        var tax7 = await h.TaxAsync(7m, taxAccount2);
        var client = await AccountAsync(h, AccountType.Receivable);

        var line = Line(revenue, 100m);
        line.AddTax(tax5);
        line.AddTax(tax7);
        await PostInvoiceAsync(h, client, line);

        Assert.Equal(112m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-5m, await ClosingAsync(h, taxAccount));
        Assert.Equal(-7m, await ClosingAsync(h, taxAccount2));
    }

    [Fact]
    public async Task CompoundMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var taxAccount = await h.AccountAsync(AccountType.Control);
        var tax5 = await h.TaxAsync(5m, taxAccount);
        var taxAccount2 = await h.AccountAsync(AccountType.Control);
        var tax7 = await h.TaxAsync(7m, taxAccount2);
        var client = await AccountAsync(h, AccountType.Receivable);

        // The second tax is charged on the amount with the first tax in it
        var line = Line(revenue, 100m);
        line.CompoundTax = true;
        line.AddTax(tax5);
        line.AddTax(tax7);
        await PostInvoiceAsync(h, client, line);

        Assert.Equal(112.35m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-5m, await ClosingAsync(h, taxAccount));
        Assert.Equal(-7.35m, await ClosingAsync(h, taxAccount2));
    }

    [Fact]
    public async Task ZeroRatedCompoundTax()
    {
        await using var h = await Harness.CreateAsync();
        var tax = await h.TaxAsync(0m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.CompoundTax = true;

        var error = Assert.Throws<MultipleTaxError>(() => line.AddTax(tax));
        Assert.Equal("Zero rated taxes cannot be applied to a compound tax Line", error.Message);
    }

    [Fact]
    public async Task TaxInclusiveCompoundTax()
    {
        await using var h = await Harness.CreateAsync();
        var tax = await h.TaxAsync(5m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.CompoundTax = true;
        line.TaxInclusive = true;

        var error = Assert.Throws<MultipleTaxError>(() => line.AddTax(tax));
        Assert.Equal("Tax inclusive Lines cannot have compound Tax", error.Message);
    }

    [Fact]
    public async Task TaxInclusiveMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var tax = await h.TaxAsync(5m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.TaxInclusive = true;
        line.AddTax(tax);

        var error = Assert.Throws<MultipleTaxError>(() => line.AddTax(tax));
        Assert.Equal("Tax inclusive Lines cannot have more than one Tax", error.Message);
    }
}
