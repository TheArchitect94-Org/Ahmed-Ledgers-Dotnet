using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

public class DocumentationExamplesTests
{
    private static async Task<Account> AccountAsync(Harness h, string name, AccountType type)
    {
        var account = new Account { Name = name, AccountType = type };
        h.Db.Accounts.Add(account);
        await h.Db.SaveChangesAsync();
        return account;
    }

    private static async Task<LineItem> SavedLineAsync(Harness h, Account account, string narration, decimal amount, Vat? vat = null,
        bool vatInclusive = false)
    {
        var line = new LineItem { AccountId = account.Id, Narration = narration, Amount = amount, VatInclusive = vatInclusive };
        if (vat is not null)
        {
            line.AddVat(vat);
        }

        h.Db.LineItems.Add(line);
        await h.Db.SaveChangesAsync();
        return line;
    }

    private static async Task<(Account SalesVatAccount, Vat OutputVat)> SalesVatAsync(Harness h)
    {
        var account = await AccountAsync(h, "Sales VAT Account", AccountType.Control);
        var vat = new Vat { Name = "Standard Output Vat", Code = "S", AccountId = account.Id, Rate = 20m };
        h.Db.Vats.Add(vat);
        await h.Db.SaveChangesAsync();
        return (account, vat);
    }

    private static async Task<decimal> ClosingAsync(Harness h, Account account) =>
        (await h.Db.ClosingBalanceAsync(account))[h.Currency.Id];

    [Fact]
    public async Task CashSaleWithDiscount()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var revenue = await AccountAsync(h, "Sales Account", AccountType.OperatingRevenue);

        var cashSale = new CashSale { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "Example Cash Sale" };

        var (salesVat, outputVat) = await SalesVatAsync(h);
        cashSale.AddLineItem(await SavedLineAsync(h, revenue, "Example Cash Sale Line Item", 100m, outputVat));
        await h.Db.PostAsync(cashSale);

        var discountsAllowed = await AccountAsync(h, "Discounts Allowed Account", AccountType.OtherExpense);
        var journal = new JournalEntry { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "Example Discount Allowed entry" };
        journal.AddLineItem(await SavedLineAsync(h, discountsAllowed, "Example Discount Allowed entry", 10m));
        await h.Db.PostAsync(journal);

        Assert.Equal(110m, await ClosingAsync(h, bank));
        Assert.Equal(-100m, await ClosingAsync(h, revenue));
        Assert.Equal(-20m, await ClosingAsync(h, salesVat));
        Assert.Equal(10m, await ClosingAsync(h, discountsAllowed));
    }

    [Fact]
    public async Task CreditSale()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var revenue = await AccountAsync(h, "Sales Account", AccountType.OperatingRevenue);
        var (salesVat, outputVat) = await SalesVatAsync(h);
        var client = await AccountAsync(h, "Example Client Account", AccountType.Receivable);

        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "Example Credit Sale" };
        invoice.AddLineItem(await SavedLineAsync(h, revenue, "Example Credit Sale Line Item", 100m, outputVat, vatInclusive: true));
        await h.Db.PostAsync(invoice);

        Assert.Equal(100m, await ClosingAsync(h, client));
        Assert.Equal(-83.3333m, Math.Round(await ClosingAsync(h, revenue), 4));
        Assert.Equal(-16.6667m, Math.Round(await ClosingAsync(h, salesVat), 4));

        var receipt = new ClientReceipt { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "Example Client Payment" };
        receipt.AddLineItem(await SavedLineAsync(h, bank, "Payment for Client Invoice", 100m));
        await h.Db.PostAsync(receipt);

        Assert.Equal(0m, await ClosingAsync(h, client));
        Assert.Equal(-83.3333m, Math.Round(await ClosingAsync(h, revenue), 4));
        Assert.Equal(-16.6667m, Math.Round(await ClosingAsync(h, salesVat), 4));
        Assert.Equal(100m, await ClosingAsync(h, bank));
    }

    [Fact]
    public async Task CashPurchaseWithRefund()
    {
        await using var h = await Harness.CreateAsync();
        var bank = await AccountAsync(h, "Bank Account", AccountType.Bank);
        var purchase = new CashPurchase { AccountId = bank.Id, TransactionDate = DateTime.Now, Narration = "Example Cash Purchase" };
        var expense = await AccountAsync(h, "Operations Expense Account", AccountType.OperatingExpense);

        var inputVatAccount = await AccountAsync(h, "Input VAT Account", AccountType.Control);
        var inputVat = new Vat { Name = "Standard Input Vat", Code = "I", AccountId = inputVatAccount.Id, Rate = 10m };
        h.Db.Vats.Add(inputVat);
        await h.Db.SaveChangesAsync();

        purchase.AddLineItem(await SavedLineAsync(h, expense, "Example Cash Purchase Line Item", 100m, inputVat));
        await h.Db.PostAsync(purchase);

        // The refund is money coming into the bank, so the journal is debited
        var refund = new JournalEntry
        {
            AccountId = bank.Id,
            TransactionDate = DateTime.Now,
            Narration = "Example refund for goods returned",
            Credited = false,
        };
        refund.AddLineItem(await SavedLineAsync(h, expense, "Example refund for goods returned", 50m, inputVat));
        await h.Db.PostAsync(refund);

        Assert.Equal(-55m, await ClosingAsync(h, bank));
        Assert.Equal(50m, await ClosingAsync(h, expense));
        Assert.Equal(5m, await ClosingAsync(h, inputVatAccount));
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

        var journal = new JournalEntry { AccountId = accounts[0].Id, TransactionDate = DateTime.Now, Narration = "Basic Journal Entry" };
        for (var i = 1; i < accounts.Length; i++)
        {
            journal.AddLineItem(await SavedLineAsync(h, accounts[i], $"Line Item {i}", 100m));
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
        var journal = new JournalEntry
        {
            AccountId = accounts[0].Id,
            TransactionDate = DateTime.Now,
            Narration = "Compound Journal Entry",
            Credited = false,
            Compound = true,
            MainAccountAmount = 10m,
        };

        var lines = new[]
        {
            (Account: accounts[1], Amount: 25m, Credited: true),
            (Account: accounts[2], Amount: 30m, Credited: false),
            (Account: accounts[3], Amount: 15m, Credited: true),
        };
        for (var i = 0; i < lines.Length; i++)
        {
            var line = new LineItem
            {
                AccountId = lines[i].Account.Id,
                Narration = $"Line Item {i + 1}",
                Amount = lines[i].Amount,
                Credited = lines[i].Credited,
            };
            h.Db.LineItems.Add(line);
            await h.Db.SaveChangesAsync();
            journal.AddLineItem(line);
        }

        await h.Db.PostAsync(journal);

        Assert.Equal(10m, await ClosingAsync(h, accounts[0]));
        Assert.Equal(-25m, await ClosingAsync(h, accounts[1]));
        Assert.Equal(30m, await ClosingAsync(h, accounts[2]));
        Assert.Equal(-15m, await ClosingAsync(h, accounts[3]));
    }

    [Fact]
    public async Task DefaultTransactionDateIsNow()
    {
        await using var h = await Harness.CreateAsync();
        var account = await AccountAsync(h, "Bank Account", AccountType.Bank);

        var journal = new JournalEntry { AccountId = account.Id, Narration = "Example" };
        h.Db.Transactions.Add(journal);
        await h.Db.SaveChangesAsync();

        Assert.Equal(DateTime.Now.Date, journal.TransactionDate.Date);
    }
}
