using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>Port of upstream tests/Unit/LineItemTest.php.</summary>
public class LineItemTests
{
    /// <summary>An account in the harness's reporting currency, with no category.</summary>
    private static async Task<Account> AccountAsync(Harness h, AccountType type) => await h.AccountAsync(type);

    /// <summary>A client invoice for the line items given, saved and posted.</summary>
    private static async Task<ClientInvoice> PostInvoiceAsync(Harness h, Account client, params LineItem[] lines)
    {
        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        foreach (var line in lines)
        {
            invoice.AddLineItem(line);
        }

        await h.Db.PostAsync(invoice);
        return invoice;
    }

    /// <summary>The closing balance of an account in the reporting currency.</summary>
    private static async Task<decimal> ClosingAsync(Harness h, Account account) =>
        (await h.Db.ClosingBalanceAsync(account))[h.Currency.Id];

    /// <summary>A line item of an account that is not yet saved, with the amount and quantity given.</summary>
    private static LineItem Line(Account account, decimal amount, decimal quantity = 1m) =>
        Harness.LineItem(account, amount, quantity);

    [Fact]
    public async Task LineItemRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await h.AccountAsync(AccountType.Bank);
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var account = await AccountAsync(h, AccountType.OperatingExpense);
        var vatAccount = await h.AccountAsync(AccountType.Control);
        var vat = await h.VatAsync(16m, vatAccount);

        var lineItem = new LineItem { AccountId = account.Id, Narration = "line", Quantity = 1m, Amount = 50m };
        lineItem.AddVat(vat);
        h.Db.LineItems.Add(lineItem);
        await h.Db.SaveChangesAsync();

        journal.AddLineItem(lineItem);
        await h.Db.PostAsync(journal);

        var loaded = await h.Db.LineItems
            .Include(l => l.Transaction)
            .Include(l => l.Account)
            .Include(l => l.AppliedVats).ThenInclude(a => a.Vat).ThenInclude(v => v!.Account)
            .SingleAsync(l => l.Id == lineItem.Id);

        Assert.Equal(journal.TransactionNo, loaded.Transaction!.TransactionNo);
        Assert.Equal(account.Name, loaded.Account!.Name);
        var applied = loaded.AppliedVats.Single();
        Assert.Equal(vatAccount.Name, applied.Vat!.Account!.Name);
        Assert.Equal(vat.Rate, applied.Vat.Rate);
        Assert.Equal($"LineItem: {account.Name} for 50", Labels.LineItem(h.Options, loaded, withType: true));
        Assert.Equal($"{account.Name} for 50", Labels.LineItem(h.Options, loaded));
    }

    [Fact]
    public async Task LineItemEntityScope()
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
        otherDb.LineItems.Add(new LineItem { AccountId = account.Id, Amount = 100m, EntityId = other.Id });
        await otherDb.SaveChangesAsync();

        Assert.Single(await otherDb.LineItems.ToListAsync());
        Assert.Empty(await h.Db.LineItems.ToListAsync());
    }

    [Fact]
    public async Task NegativeAmount()
    {
        await using var h = await Harness.CreateAsync();
        var lineItem = new LineItem { AccountId = (await AccountAsync(h, AccountType.OperatingExpense)).Id, Amount = -100m };
        h.Db.LineItems.Add(lineItem);

        var error = await Assert.ThrowsAsync<NegativeAmount>(() => h.Db.SaveChangesAsync());
        Assert.Equal("LineItem Amount cannot be negative", error.Message);
    }

    [Fact]
    public async Task NegativeQuantity()
    {
        await using var h = await Harness.CreateAsync();
        var lineItem = new LineItem { AccountId = (await AccountAsync(h, AccountType.OperatingExpense)).Id, Amount = 100m, Quantity = -1m };
        h.Db.LineItems.Add(lineItem);

        var error = await Assert.ThrowsAsync<NegativeQuantity>(() => h.Db.SaveChangesAsync());
        Assert.Equal("LineItem Quantity cannot be negative", error.Message);
    }

    [Fact]
    public async Task TaxInclusiveAmount()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var vatAccount = await h.AccountAsync(AccountType.Control);
        var vat = await h.VatAsync(16m, vatAccount);
        var client = await AccountAsync(h, AccountType.Receivable);

        // Tax exclusive: 100 plus 16% is 116 on the invoice
        var exclusive = Line(revenue, 100m);
        exclusive.AddVat(vat);
        var invoice = await PostInvoiceAsync(h, client, exclusive);
        Assert.Equal(116m, await h.Db.GetAmountAsync(invoice));
        Assert.Equal(116m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-16m, await ClosingAsync(h, vatAccount));

        // Tax inclusive: 100 is the invoice, and the revenue is 100 less the tax
        var revenue2 = await AccountAsync(h, AccountType.OperatingRevenue);
        var vatAccount2 = await h.AccountAsync(AccountType.Control);
        var vat2 = await h.VatAsync(16m, vatAccount2);
        var client2 = await AccountAsync(h, AccountType.Receivable);
        var inclusive = Line(revenue2, 100m);
        inclusive.VatInclusive = true;
        inclusive.AddVat(vat2);
        var invoice2 = await PostInvoiceAsync(h, client2, inclusive);

        Assert.Equal(100m, await h.Db.GetAmountAsync(invoice2));
        Assert.Equal(100m, await ClosingAsync(h, client2));
        Assert.Equal(-86.21m, Math.Round(await ClosingAsync(h, revenue2), 2));
        Assert.Equal(-13.79m, Math.Round(await ClosingAsync(h, vatAccount2), 2));
    }

    [Fact]
    public async Task SimpleMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var vatAccount = await h.AccountAsync(AccountType.Control);
        var vat5 = await h.VatAsync(5m, vatAccount);
        var vatAccount2 = await h.AccountAsync(AccountType.Control);
        var vat7 = await h.VatAsync(7m, vatAccount2);
        var client = await AccountAsync(h, AccountType.Receivable);

        var line = Line(revenue, 100m);
        line.AddVat(vat5);
        line.AddVat(vat7);
        await PostInvoiceAsync(h, client, line);

        Assert.Equal(112m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-5m, await ClosingAsync(h, vatAccount));
        Assert.Equal(-7m, await ClosingAsync(h, vatAccount2));
    }

    [Fact]
    public async Task CompoundMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var revenue = await AccountAsync(h, AccountType.OperatingRevenue);
        var vatAccount = await h.AccountAsync(AccountType.Control);
        var vat5 = await h.VatAsync(5m, vatAccount);
        var vatAccount2 = await h.AccountAsync(AccountType.Control);
        var vat7 = await h.VatAsync(7m, vatAccount2);
        var client = await AccountAsync(h, AccountType.Receivable);

        // The second tax is charged on the amount with the first tax in it
        var line = Line(revenue, 100m);
        line.CompoundVat = true;
        line.AddVat(vat5);
        line.AddVat(vat7);
        await PostInvoiceAsync(h, client, line);

        Assert.Equal(112.35m, await ClosingAsync(h, client));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-5m, await ClosingAsync(h, vatAccount));
        Assert.Equal(-7.35m, await ClosingAsync(h, vatAccount2));
    }

    [Fact]
    public async Task ZeroRatedCompoundTax()
    {
        await using var h = await Harness.CreateAsync();
        var vat = await h.VatAsync(0m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.CompoundVat = true;

        var error = Assert.Throws<MultipleVatError>(() => line.AddVat(vat));
        Assert.Equal("Zero rated taxes cannot be applied to a compound vat Line Item", error.Message);
    }

    [Fact]
    public async Task VatInclusiveCompoundTax()
    {
        await using var h = await Harness.CreateAsync();
        var vat = await h.VatAsync(5m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.CompoundVat = true;
        line.VatInclusive = true;

        var error = Assert.Throws<MultipleVatError>(() => line.AddVat(vat));
        Assert.Equal("Vat inclusive Line Items cannot have compound Vat", error.Message);
    }

    [Fact]
    public async Task VatInclusiveMultipleTax()
    {
        await using var h = await Harness.CreateAsync();
        var vat = await h.VatAsync(5m);
        var line = Line(await AccountAsync(h, AccountType.OperatingRevenue), 100m);
        line.VatInclusive = true;
        line.AddVat(vat);

        var error = Assert.Throws<MultipleVatError>(() => line.AddVat(vat));
        Assert.Equal("Vat inclusive Line Items cannot have more than one Vat", error.Message);
    }
}
