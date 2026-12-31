using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class DocumentationExamplesTests
{
    private static async Task<Account> AccountAsync(Harness h, string name, AccountType type)
    {
        var account = new Account { Name = name, AccountType = type };
        h.Db.Accounts.Add(account);
        await h.Db.SaveChangesAsync();
        return account;
    }

    private static async Task<EntryLine> SavedLineAsync(Harness h, Account account, string narration, decimal amount, Tax? tax = null,
        bool taxInclusive = false)
    {
        var line = new EntryLine { AccountId = account.Id, Narration = narration, Amount = amount, TaxInclusive = taxInclusive };
        if (tax is not null)
        {
            line.AddTax(tax);
        }

        h.Db.Lines.Add(line);
        await h.Db.SaveChangesAsync();
        return line;
    }

    private static async Task<(Account SalesTaxAccount, Tax OutputTax)> SalesTaxAsync(Harness h)
    {
        var account = await AccountAsync(h, "Sales tax Account", AccountType.Control);
        var tax = new Tax { Name = "Standard Output Tax", Code = "S", AccountId = account.Id, Rate = 20m };
        h.Db.Taxes.Add(tax);
        await h.Db.SaveChangesAsync();
        return (account, tax);
    }

    private static async Task<decimal> ClosingAsync(Harness h, Account account) =>
        (await h.Db.ClosingBalanceAsync(account))[h.Currency.Id];

    [Fact]
    public async Task CashSaleWithDiscount()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var revenue = await AccountAsync(h, "Sales Account", AccountType.OperatingRevenue);

        var cashSale = Harness.NewEntry(EntryKind.CashSale);
        cashSale.AccountId = bank.Id;
        cashSale.EntryDate = DateTime.Now;
        cashSale.Narration = "Example Cash Sale";

        var (salesTax, outputTax) = await SalesTaxAsync(h);
        cashSale.AddLine(await SavedLineAsync(h, revenue, "Example Cash Sale Line", 100m, outputTax));
        await h.Db.PostAsync(cashSale);

        var discountsAllowed = await AccountAsync(h, "Discounts Allowed Account", AccountType.OtherExpense);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = bank.Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "Example Discount Allowed entry";
        journal.AddLine(await SavedLineAsync(h, discountsAllowed, "Example Discount Allowed entry", 10m));
        await h.Db.PostAsync(journal);

        Assert.Equal(110m, await ClosingAsync(h, bank));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-20m, await ClosingAsync(h, salesTax));
        Assert.Equal(10m, await ClosingAsync(h, discountsAllowed));
    }

    [Fact]
    public async Task CreditSale()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var revenue = await AccountAsync(h, "Sales Account", AccountType.OperatingRevenue);
        var (salesTax, outputTax) = await SalesTaxAsync(h);
        var client = await AccountAsync(h, "Example Client Account", AccountType.Receivable);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "Example Credit Sale";
        invoice.AddLine(await SavedLineAsync(h, revenue, "Example Credit Sale Line", 100m, outputTax, taxInclusive: true));
        await h.Db.PostAsync(invoice);

        Assert.Equal(100m, await ClosingAsync(h, client));
        Assert.Equal(-83.3333m, Math.Round(await ClosingAsync(h, revenue), 4));
        Assert.Equal(-16.6667m, Math.Round(await ClosingAsync(h, salesTax), 4));

        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = client.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "Example Client Payment";
        receipt.AddLine(await SavedLineAsync(h, bank, "Payment for Client Invoice", 100m));
        await h.Db.PostAsync(receipt);

        Assert.Equal(0m, await ClosingAsync(h, client));
        Assert.Equal(-83.3333m, Math.Round(await ClosingAsync(h, revenue), 4));
        Assert.Equal(-16.6667m, Math.Round(await ClosingAsync(h, salesTax), 4));
        Assert.Equal(100m, await ClosingAsync(h, bank));
    }

    [Fact]
    public async Task CashPurchaseWithRefund()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var purchase = Harness.NewEntry(EntryKind.CashPurchase);
        purchase.AccountId = bank.Id;
        purchase.EntryDate = DateTime.Now;
        purchase.Narration = "Example Cash Purchase";
        var expense = await AccountAsync(h, "Operations Expense Account", AccountType.OperatingExpense);

        var inputTaxAccount = await AccountAsync(h, "Input tax Account", AccountType.Control);
        var inputTax = new Tax { Name = "Standard Input Tax", Code = "I", AccountId = inputTaxAccount.Id, Rate = 10m };
        h.Db.Taxes.Add(inputTax);
        await h.Db.SaveChangesAsync();

        purchase.AddLine(await SavedLineAsync(h, expense, "Example Cash Purchase Line", 100m, inputTax));
        await h.Db.PostAsync(purchase);

        // The refund is money coming into the bank, so the journal is debited
        var refund = Harness.NewEntry(EntryKind.Journal);
        refund.AccountId = bank.Id;
        refund.EntryDate = DateTime.Now;
        refund.Narration = "Example refund for goods returned";
        refund.Credited = false;
        refund.AddLine(await SavedLineAsync(h, expense, "Example refund for goods returned", 50m, inputTax));
        await h.Db.PostAsync(refund);

        Assert.Equal(-55m, await ClosingAsync(h, bank));
        Assert.Equal(50m, await ClosingAsync(h, expense));
        Assert.Equal(5m, await ClosingAsync(h, inputTaxAccount));
    }

    private static async Task<Account[]> JournalAccountsAsync(Harness h)
    {
        var accounts = new List<Account>();
        foreach (var name in new[] { "Main Account", "Line Account 1", "Line Account 2", "Line Account 3" })
        {
            accounts.Add(await AccountAsync(h, name, AccountType.Bank));
        }

        return accounts.ToArray();
    }

    [Fact]
    public async Task BasicJournalEntry()
    {
        await using var h = await Harness.CreateAsync();
        var accounts = await JournalAccountsAsync(h);

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = accounts[0].Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "Basic Journal Entry";
        for (var i = 1; i < accounts.Length; i++)
        {
            journal.AddLine(await SavedLineAsync(h, accounts[i], $"Line {i}", 100m));
        }

        await h.Db.PostAsync(journal);

        Assert.Equal(-300m, await ClosingAsync(h, accounts[0]));
        Assert.Equal(100m, await ClosingAsync(h, accounts[1]));
        Assert.Equal(100m, await ClosingAsync(h, accounts[2]));
        Assert.Equal(100m, await ClosingAsync(h, accounts[3]));
    }

    [Fact]
    public async Task CompoundJournalEntry()
    {
        await using var h = await Harness.CreateAsync();
        var accounts = await JournalAccountsAsync(h);

        // The main account is debited, for the amount given on the entry itself
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = accounts[0].Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "Compound Journal Entry";
        journal.Credited = false;
        journal.Compound = true;
        journal.MainAccountAmount = 10m;

        var lines = new[]
        {
            (Account: accounts[1], Amount: 25m, Credited: true),
            (Account: accounts[2], Amount: 30m, Credited: false),
            (Account: accounts[3], Amount: 15m, Credited: true),
        };
        for (var i = 0; i < lines.Length; i++)
        {
            var line = new EntryLine
            {
                AccountId = lines[i].Account.Id,
                Narration = $"Line {i + 1}",
                Amount = lines[i].Amount,
                Credited = lines[i].Credited,
            };
            h.Db.Lines.Add(line);
            await h.Db.SaveChangesAsync();
            journal.AddLine(line);
        }

        await h.Db.PostAsync(journal);

        Assert.Equal(10m, await ClosingAsync(h, accounts[0]));
        Assert.Equal(-25m, await ClosingAsync(h, accounts[1]));
        Assert.Equal(30m, await ClosingAsync(h, accounts[2]));
        Assert.Equal(-15m, await ClosingAsync(h, accounts[3]));
    }

    [Fact]
    public async Task DefaultEntryDateIsNow()
    {
        await using var h = await Harness.CreateAsync();
        var account = await AccountAsync(h, "Bank Account", AccountType.Bank);

        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account.Id;
        journal.Narration = "Example";
        h.Db.Entries.Add(journal);
        await h.Db.SaveChangesAsync();

        Assert.Equal(DateTime.Now.Date, journal.EntryDate.Date);
    }
}
