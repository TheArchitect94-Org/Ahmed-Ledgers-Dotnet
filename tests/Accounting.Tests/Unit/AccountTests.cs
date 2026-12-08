using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/AccountTest.php. The upstream random account type and digit are fixed here, and the
/// upstream factories' currencies and reporting periods are created explicitly.
/// </summary>
public class AccountTests
{
    /// <summary>Another entity with a reporting currency, set up with nobody logged in.</summary>
    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();
        return other;
    }

    /// <summary>An account of a type in a category, in the reporting currency.</summary>
    private static async Task<Account> AccountInCategoryAsync(Harness h, AccountType type, Category category)
    {
        var account = new Account
        {
            Name = $"{type} in {category.Name}",
            AccountType = type,
            CategoryId = category.Id,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        h.Db.Accounts.Add(account);
        await h.Db.SaveChangesAsync();
        return account;
    }

    /// <summary>A category of an account type.</summary>
    private static async Task<Category> CategoryAsync(Harness h, AccountType type, string name)
    {
        var category = new Category { Name = name, CategoryType = type, EntityId = h.Entity.Id };
        h.Db.Categories.Add(category);
        await h.Db.SaveChangesAsync();
        return category;
    }

    /// <summary>Balances of one entry type on an account, in the currency of the exchange rate.</summary>
    private static async Task BalancesAsync(AccountingDbContext db, Account account, ExchangeRate rate, ReportingPeriod period,
        EntryType type, decimal value, int count)
    {
        for (var i = 0; i < count; i++)
        {
            db.Balances.Add(new Balance
            {
                AccountId = account.Id,
                CurrencyId = rate.CurrencyId,
                ExchangeRateId = rate.Id,
                ReportingPeriodId = period.Id,
                TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
                BalanceType = type,
                BalanceValue = value,
            });
        }

        await db.SaveChangesAsync();
    }

    /// <summary>A closing rate of a currency in the harness's reporting period.</summary>
    private static async Task ClosingRateAsync(Harness h, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency);
        h.Db.ClosingRates.Add(new ClosingRate { ReportingPeriodId = h.Period.Id, ExchangeRateId = exchangeRate.Id });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A receipt of a currency at a rate, from a receivable, with its bank line in the same currency.</summary>
    private static async Task ReceiptAsync(Harness h, Account receivable, Currency currency, decimal rate)
    {
        var receipt = new ClientReceipt
        {
            AccountId = receivable.Id,
            TransactionDate = DateTime.Now,
            Narration = "receipt",
            ExchangeRateId = (await h.ExchangeRateAsync(rate, currency)).Id,
            CurrencyId = currency.Id,
        };
        var bank = await h.AccountAsync(AccountType.Bank, null, currency);
        receipt.AddLineItem(Harness.LineItem(bank, 100m));
        await h.Db.PostAsync(receipt);
    }

    /// <summary>Asserts a balance map has exactly the given currencies, with their amounts.</summary>
    private static void AssertBalances(Dictionary<long, decimal> actual, params (long CurrencyId, decimal Amount)[] expected)
    {
        Assert.Equal(expected.Length, actual.Count);
        foreach (var (currencyId, amount) in expected)
        {
            Assert.Equal(amount, actual[currencyId]);
        }
    }

    [Fact]
    public async Task AccountRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var category = await CategoryAsync(h, AccountType.Receivable, "Receivable category");
        var account = new Account
        {
            Name = "Client",
            AccountType = AccountType.Receivable,
            Code = 5,
            CategoryId = category.Id,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();

        var loaded = await db.Accounts.Include(a => a.Category).FirstAsync(a => a.Id == account.Id);
        Assert.Equal(category.Name, loaded.Category!.Name);
        Assert.Equal(
            Labels.AccountType(h.Options, account.AccountType) + ": " + account.Name,
            Labels.Account(h.Options, account, withType: true));
        Assert.Equal(account.Name, Labels.Account(h.Options, account));
        Assert.Equal(Labels.AccountType(h.Options, AccountType.Receivable), Labels.AccountType(h.Options, loaded.AccountType));
    }

    [Fact]
    public async Task AccountEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        await using var otherDb = h.ContextFor(other.Id);
        otherDb.Accounts.Add(new Account
        {
            Name = "Other client",
            AccountType = AccountType.Receivable,
            CurrencyId = other.CurrencyId!.Value,
            EntityId = other.Id,
        });
        await otherDb.SaveChangesAsync();

        Assert.Single(await otherDb.Accounts.ToListAsync());
        Assert.Empty(await h.Db.Accounts.ToListAsync());
    }

    [Fact]
    public async Task AccountSessionlessEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);
        h.Db.Accounts.Add(new Account
        {
            Name = "Sessionless bank",
            AccountType = AccountType.Bank,
            CurrencyId = other.CurrencyId!.Value,
            EntityId = other.Id,
        });
        await h.Db.SaveChangesAsync();

        Assert.Empty(await h.Db.Accounts.ToListAsync());

        // With nobody logged in, the entity filter is not applied, so the account is found by its entity
        await using var anonymous = h.AnonymousDb();
        Assert.Equal(1, await anonymous.Accounts.CountAsync(a => a.EntityId == other.Id));
    }

    [Fact]
    public void AccountTypeNames()
    {
        var options = new Accounting.AccountingOptions();
        Assert.Equal(
            new[] { "Bank", "Receivable" },
            new[] { Labels.AccountType(options, AccountType.Bank), Labels.AccountType(options, AccountType.Receivable) });
    }

    [Fact]
    public async Task AccountRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable);

        db.Remove(account);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(account.Id, recycled.RecyclableId);
        Assert.Equal(typeof(Account).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(account.DeletedAt);

        // Force delete: the account is destroyed, and cannot be restored
        await db.ForceDeleteAsync(account);
        Assert.Empty(await db.Accounts.ToListAsync());
        Assert.Equal(1, await db.Accounts.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);

        Assert.False(await db.RestoreAsync(account));
        Assert.NotNull(account.DeletedAt);
        Assert.NotNull(account.DestroyedAt);
    }

    [Fact]
    public async Task AccountCodes()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var codes = h.Options.AccountCodes;

        var explicitCode = new Account
        {
            Name = "Explicit code",
            AccountType = AccountType.Receivable,
            Code = 6000,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        };
        db.Accounts.Add(explicitCode);
        await db.SaveChangesAsync();
        Assert.Equal(6000, explicitCode.Code);

        var nonCurrent = await h.AccountAsync(AccountType.NonCurrentAsset);
        Assert.Equal(codes[AccountType.NonCurrentAsset] + 1, nonCurrent.Code);

        for (var i = 0; i < 3; i++)
        {
            await h.AccountAsync(AccountType.OperatingRevenue);
        }

        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        Assert.Equal(codes[AccountType.OperatingRevenue] + 4, revenue.Code);

        for (var i = 0; i < 12; i++)
        {
            await h.AccountAsync(AccountType.CurrentLiability);
        }

        var liability = await h.AccountAsync(AccountType.CurrentLiability);
        Assert.Equal(codes[AccountType.CurrentLiability] + 13, liability.Code);

        var bank = await h.AccountAsync(AccountType.Bank);
        Assert.Equal(codes[AccountType.Bank] + 1, bank.Code);

        bank.AccountType = AccountType.Receivable;
        await db.SaveChangesAsync();
        Assert.Equal(codes[AccountType.Receivable] + 2, bank.Code);

        // Codes are numbered per entity
        var other = await OtherEntityAsync(h);
        var otherRevenue = new Account
        {
            Name = "Other revenue",
            AccountType = AccountType.OperatingRevenue,
            CurrencyId = other.CurrencyId!.Value,
            EntityId = other.Id,
        };
        db.Accounts.Add(otherRevenue);
        await db.SaveChangesAsync();
        Assert.Equal(codes[AccountType.OperatingRevenue] + 1, otherRevenue.Code);
    }

    [Fact]
    public async Task AccountOpeningBalance()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);

        var inventory = await h.AccountAsync(AccountType.Inventory);
        await BalancesAsync(db, inventory, reporting, h.Period, EntryType.Debit, 50m, 3);
        await BalancesAsync(db, inventory, reporting, h.Period, EntryType.Credit, 40m, 2);
        AssertBalances(await db.OpeningBalanceAsync(inventory), (h.Currency.Id, 70m));

        var contra = await h.AccountAsync(AccountType.ContraAsset);
        var rate = await h.ExchangeRateAsync(25m);
        var nextYear = new ReportingPeriod { CalendarYear = DateTime.Now.Year + 1, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(nextYear);
        await db.SaveChangesAsync();

        await BalancesAsync(db, contra, rate, nextYear, EntryType.Debit, 100m, 3);
        await BalancesAsync(db, contra, rate, nextYear, EntryType.Credit, 80m, 2);

        AssertBalances(await db.OpeningBalanceAsync(contra, nextYear.CalendarYear), (h.Currency.Id, 3500m));
        AssertBalances(
            await db.OpeningBalanceAsync(contra, nextYear.CalendarYear, rate.CurrencyId),
            (h.Currency.Id, 3500m),
            (rate.CurrencyId, 140m));
    }

    [Fact]
    public async Task AccountClosingBalance()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var receivable = await h.AccountAsync(AccountType.Receivable);

        for (var i = 0; i < 3; i++)
        {
            await h.LedgerAsync(receivable, EntryType.Debit, 50m, DateTime.Now);
        }

        for (var i = 0; i < 2; i++)
        {
            await h.LedgerAsync(receivable, EntryType.Credit, 40m, DateTime.Now);
        }

        AssertBalances(await db.ClosingBalanceAsync(receivable), (h.Currency.Id, 70m));

        var reporting = await h.ExchangeRateAsync(1m, h.Currency);
        await BalancesAsync(db, receivable, reporting, h.Period, EntryType.Debit, 100m, 1);
        AssertBalances(await db.ClosingBalanceAsync(receivable), (h.Currency.Id, 170m));

        var foreign = await h.CurrencyAsync("GBX");
        var rate = await h.ExchangeRateAsync(105m, foreign);
        var client = await h.AccountAsync(AccountType.Receivable, null, foreign);
        var invoice = new ClientInvoice
        {
            AccountId = client.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            CurrencyId = rate.CurrencyId,
            ExchangeRateId = rate.Id,
        };
        var line = Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 100m);
        line.AddVat(await h.VatAsync(16m));
        invoice.AddLineItem(line);
        await db.PostAsync(invoice);

        await BalancesAsync(db, client, rate, h.Period, EntryType.Debit, 100m, 1);

        AssertBalances(await db.ClosingBalanceAsync(client), (h.Currency.Id, 22680m));
        AssertBalances(
            await db.ClosingBalanceAsync(client, DateTime.Now, rate.CurrencyId),
            (h.Currency.Id, 22680m),
            (rate.CurrencyId, 216m));
    }

    [Fact]
    public async Task AccountsSectionBalances()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);

        var category1 = await CategoryAsync(h, AccountType.Receivable, "Receivable category 1");
        var account1 = await AccountInCategoryAsync(h, AccountType.Receivable, category1);
        var category2 = await CategoryAsync(h, AccountType.Receivable, "Receivable category 2");
        var account2 = await AccountInCategoryAsync(h, AccountType.Receivable, category2);
        var category3 = await CategoryAsync(h, AccountType.OperatingRevenue, "Revenue category");
        var account3 = await AccountInCategoryAsync(h, AccountType.OperatingRevenue, category3);
        var category4 = await CategoryAsync(h, AccountType.Control, "Control category");
        var account4 = await AccountInCategoryAsync(h, AccountType.Control, category4);

        await BalancesAsync(db, account1, reporting, h.Period, EntryType.Debit, 50m, 3);
        await BalancesAsync(db, account1, reporting, h.Period, EntryType.Credit, 40m, 2);

        var invoice = new ClientInvoice
        {
            AccountId = account2.Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
            CurrencyId = h.Currency.Id,
        };
        var line = Harness.LineItem(account3, 100m);
        line.AddVat(await h.VatAsync(16m, account4));
        invoice.AddLineItem(line);
        await db.PostAsync(invoice);

        var clients = await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable });
        var incomes = await db.SectionBalancesAsync(h.Entity, new[] { AccountType.OperatingRevenue });
        var control = await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control });

        var clientCategory1 = clients.Categories.Single(c => c.Name == category1.Name);
        Assert.Equal(category1.Id, clientCategory1.Id);
        Assert.Equal(account1.Id, clientCategory1.Accounts[0].Account.Id);
        Assert.Equal(70m, clientCategory1.Accounts[0].OpeningBalance);
        Assert.Equal(0m, clientCategory1.Accounts[0].BalanceMovement);
        Assert.Equal(70m, clientCategory1.Accounts[0].ClosingBalance);
        Assert.Equal(70m, clientCategory1.Total);

        var clientCategory2 = clients.Categories.Single(c => c.Name == category2.Name);
        Assert.Equal(category2.Id, clientCategory2.Id);
        Assert.Equal(account2.Id, clientCategory2.Accounts[0].Account.Id);
        Assert.Equal(0m, clientCategory2.Accounts[0].OpeningBalance);
        Assert.Equal(-116m, clientCategory2.Accounts[0].BalanceMovement);
        Assert.Equal(116m, clientCategory2.Accounts[0].ClosingBalance);
        Assert.Equal(116m, clientCategory2.Total);
        Assert.Equal(186m, clients.SectionClosingBalance);

        var incomeCategory = incomes.Categories.Single(c => c.Name == category3.Name);
        Assert.Equal(category3.Id, incomeCategory.Id);
        Assert.Equal(account3.Id, incomeCategory.Accounts[0].Account.Id);
        Assert.Equal(0m, incomeCategory.Accounts[0].OpeningBalance);
        Assert.Equal(100m, incomeCategory.Accounts[0].BalanceMovement);
        Assert.Equal(-100m, incomeCategory.Accounts[0].ClosingBalance);
        Assert.Equal(-100m, incomeCategory.Total);
        Assert.Equal(-100m, incomes.SectionClosingBalance);

        var controlCategory = control.Categories.Single(c => c.Name == category4.Name);
        Assert.Equal(account4.Id, controlCategory.Accounts[0].Account.Id);
        Assert.Equal(0m, controlCategory.Accounts[0].OpeningBalance);
        Assert.Equal(16m, controlCategory.Accounts[0].BalanceMovement);
        Assert.Equal(-16m, controlCategory.Accounts[0].ClosingBalance);
        Assert.Equal(-16m, controlCategory.Total);
        Assert.Equal(-16m, control.SectionClosingBalance);
    }

    [Fact]
    public async Task MissingAccountType()
    {
        await using var h = await Harness.CreateAsync();
        h.Db.Accounts.Add(new Account { Name = "Untyped", CurrencyId = h.Currency.Id, EntityId = h.Entity.Id });

        var error = await Assert.ThrowsAsync<MissingAccountType>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Account type is Required", error.Message);
    }

    [Fact]
    public async Task HangingTransactions()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable);
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);
        await BalancesAsync(db, account, reporting, h.Period, EntryType.Debit, 100m, 1);

        db.Remove(account);
        var error = await Assert.ThrowsAsync<HangingTransactions>(() => db.SaveChangesAsync());
        Assert.Equal(
            "Account cannot be deleted because it has existing Transactions/Balances in the current Reporting Period",
            error.Message);
    }

    [Fact]
    public async Task AccountMovement()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);

        var client = await h.AccountAsync(AccountType.Receivable);
        var client2 = await h.AccountAsync(AccountType.Receivable);
        await BalancesAsync(db, client, reporting, h.Period, EntryType.Debit, 100m, 1);
        await BalancesAsync(db, client2, reporting, h.Period, EntryType.Debit, 25m, 1);

        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable })).SectionMovement);
        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control })).SectionMovement);

        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var vat = await h.AccountAsync(AccountType.Control);
        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        var line = Harness.LineItem(revenue, 100m);
        line.AddVat(await h.VatAsync(16m, vat));
        invoice.AddLineItem(line);
        await db.PostAsync(invoice);

        Assert.Equal(-116m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable })).SectionMovement);
        Assert.Equal(16m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control })).SectionMovement);

        var supplier = await h.AccountAsync(AccountType.Payable);
        var asset = await h.AccountAsync(AccountType.NonCurrentAsset);
        await BalancesAsync(db, supplier, reporting, h.Period, EntryType.Credit, 50m, 1);
        await BalancesAsync(db, asset, reporting, h.Period, EntryType.Debit, 50m, 1);

        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Payable })).SectionMovement);
        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.NonCurrentAsset })).SectionMovement);

        var bill = new SupplierBill { AccountId = supplier.Id, TransactionDate = DateTime.Now, Narration = "bill", CurrencyId = h.Currency.Id };
        var billLine = Harness.LineItem(asset, 50m);
        billLine.AddVat(await h.VatAsync(16m));
        bill.AddLineItem(billLine);
        await db.PostAsync(bill);

        Assert.Equal(58m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Payable })).SectionMovement);
        Assert.Equal(-50m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.NonCurrentAsset })).SectionMovement);
        Assert.Equal(8m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control })).SectionMovement);
    }

    [Fact]
    public async Task InvalidCategoryType()
    {
        await using var h = await Harness.CreateAsync();
        var payable = await CategoryAsync(h, AccountType.Payable, "Payable category");
        h.Db.Accounts.Add(new Account
        {
            Name = "Mismatched",
            AccountType = AccountType.Receivable,
            CategoryId = payable.Id,
            CurrencyId = h.Currency.Id,
            EntityId = h.Entity.Id,
        });

        var error = await Assert.ThrowsAsync<InvalidCategoryType>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Cannot assign Receivable Account to Payable Category", error.Message);
    }

    [Fact]
    public async Task AccountsTransactions()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account1 = await h.AccountAsync(AccountType.Receivable);
        var account2 = await h.AccountAsync(AccountType.Receivable);
        var account3 = await h.AccountAsync(AccountType.OperatingRevenue);
        var account4 = await h.AccountAsync(AccountType.Control);

        var invoice = new ClientInvoice { AccountId = account2.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        var line = Harness.LineItem(account3, 100m);
        line.AddVat(await h.VatAsync(16m, account4));
        invoice.AddLineItem(line);
        await db.PostAsync(invoice);

        var clientTransactions = await db.GetTransactionsAsync(account2);
        var first = clientTransactions.Transactions[0];
        Assert.Equal(invoice.Id, first.Transaction.Id);
        Assert.Equal(invoice.TransactionNo, first.Transaction.TransactionNo);
        Assert.Equal("Client Invoice", Labels.TransactionType(h.Options, first.Transaction.TransactionType));
        Assert.Equal(116m, first.Amount);
        Assert.Equal(116m, clientTransactions.Total);

        var incomeTransactions = await db.GetTransactionsAsync(account3);
        Assert.Equal(invoice.Id, incomeTransactions.Transactions[0].Transaction.Id);
        Assert.Equal(invoice.TransactionNo, incomeTransactions.Transactions[0].Transaction.TransactionNo);
        Assert.Equal("Client Invoice", Labels.TransactionType(h.Options, incomeTransactions.Transactions[0].Transaction.TransactionType));
        Assert.Equal(100m, incomeTransactions.Transactions[0].Amount);
        Assert.Equal(100m, incomeTransactions.Total);

        var vatTransactions = await db.GetTransactionsAsync(account4);
        Assert.Equal(invoice.Id, vatTransactions.Transactions[0].Transaction.Id);
        Assert.Equal(invoice.TransactionNo, vatTransactions.Transactions[0].Transaction.TransactionNo);
        Assert.Equal("Client Invoice", Labels.TransactionType(h.Options, vatTransactions.Transactions[0].Transaction.TransactionType));
        Assert.Equal(16m, vatTransactions.Transactions[0].Amount);
        Assert.Equal(16m, vatTransactions.Total);

        // Nothing is dated after the start of the window
        var later = await db.GetTransactionsAsync(account2, startDate: DateTime.Today.AddDays(14));
        Assert.Equal(0m, later.Total);
        Assert.Empty(later.Transactions);

        var splitDate = DateTime.Today.AddDays(21);
        if (!await db.ReportingPeriods.AnyAsync(p => p.CalendarYear == splitDate.Year))
        {
            db.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = splitDate.Year, PeriodCount = 1, EntityId = h.Entity.Id });
            await db.SaveChangesAsync();
        }

        var account5 = await h.AccountAsync(AccountType.OperatingRevenue);
        var account6 = await h.AccountAsync(AccountType.Control);
        var journal = new JournalEntry { AccountId = account1.Id, TransactionDate = splitDate, Narration = "journal" };
        journal.AddLineItem(Harness.LineItem(account5, 125m));
        journal.AddLineItem(Harness.LineItem(account6, 70m));
        await db.PostAsync(journal);

        var startDate = DateTime.Today.AddDays(14);
        var endDate = DateTime.Today.AddDays(28);
        Assert.Equal(-195m, (await db.GetTransactionsAsync(account1, startDate, endDate)).Total);
        Assert.Equal(-125m, (await db.GetTransactionsAsync(account5, startDate, endDate)).Total);
        Assert.Equal(-70m, (await db.GetTransactionsAsync(account6, startDate, endDate)).Total);
    }

    [Fact]
    public async Task AccountsOpeningBalances()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);

        var account1 = await h.AccountAsync(AccountType.Receivable);
        var account2 = await h.AccountAsync(AccountType.Inventory);
        var account3 = await h.AccountAsync(AccountType.Equity);
        var account4 = await h.AccountAsync(AccountType.Payable);

        await BalancesAsync(db, account1, reporting, h.Period, EntryType.Debit, 50m, 3);
        await BalancesAsync(db, account1, reporting, h.Period, EntryType.Credit, 40m, 2);
        await BalancesAsync(db, account2, reporting, h.Period, EntryType.Debit, 10m, 2);
        await BalancesAsync(db, account3, reporting, h.Period, EntryType.Credit, 10m, 5);
        await BalancesAsync(db, account4, reporting, h.Period, EntryType.Credit, 10m, 6);
        await BalancesAsync(db, account4, reporting, h.Period, EntryType.Debit, 10m, 2);

        var openingBalances = await db.OpeningBalancesAsync(h.Entity, DateTime.Now.Year);
        Assert.Equal(0m, openingBalances.Debit + openingBalances.Credit);
        Assert.Equal(70m, openingBalances.Accounts[0].OpeningBalance);
        Assert.Equal(20m, openingBalances.Accounts[1].OpeningBalance);
        Assert.Equal(-50m, openingBalances.Accounts[2].OpeningBalance);
        Assert.Equal(-40m, openingBalances.Accounts[3].OpeningBalance);
    }

    [Fact]
    public async Task AccountSectionAccounts()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var client = await h.AccountAsync(AccountType.Receivable);
        var client2 = await h.AccountAsync(AccountType.Receivable);
        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);

        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        invoice.AddLineItem(Harness.LineItem(revenue, 100m));
        await db.PostAsync(invoice);

        var invoice2 = new ClientInvoice { AccountId = client2.Id, TransactionDate = DateTime.Now, Narration = "invoice", CurrencyId = h.Currency.Id };
        invoice2.AddLineItem(Harness.LineItem(revenue, 100m));
        await db.PostAsync(invoice2);

        var section = await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable });
        var sectionAccounts = section.Categories.Single(c => c.Name == "Receivable").Accounts;
        Assert.Equal(2, sectionAccounts.Count);
        Assert.Equal(section.SectionClosingBalance, sectionAccounts.Sum(a => a.ClosingBalance));
    }

    [Fact]
    public async Task AccountClosing()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity);
        var currency1 = await h.CurrencyAsync("EUR");
        await ClosingRateAsync(h, currency1, 1m);

        var account1 = await h.AccountAsync(AccountType.Receivable, null, currency1);
        await ReceiptAsync(h, account1, currency1, 110m);

        Assert.False(await db.IsClosedAsync(account1));
        await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id);
        Assert.True(await db.IsClosedAsync(account1));

        var differentYear = new ReportingPeriod { CalendarYear = h.Period.CalendarYear - 1, PeriodCount = 1, EntityId = h.Entity.Id };
        db.ReportingPeriods.Add(differentYear);
        await db.SaveChangesAsync();
        Assert.False(await db.IsClosedAsync(account1, differentYear.CalendarYear));
    }

    [Fact]
    public async Task AccountClosingTransactions()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity);
        var currency1 = await h.CurrencyAsync("EUR");
        var currency2 = await h.CurrencyAsync("USD");
        await ClosingRateAsync(h, currency1, 100m);
        await ClosingRateAsync(h, currency2, 100m);

        var account = await h.AccountAsync(AccountType.Receivable, null, currency1);
        await ReceiptAsync(h, account, currency1, 110m);
        await ReceiptAsync(h, account, currency2, 90m);

        Assert.False(await db.IsClosedAsync(account));
        await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id);

        var transactions = (await db.ClosingTransactionsAsync(account)).Transactions;
        Assert.True(await db.IsClosedAsync(account));

        var year = h.Period.CalendarYear;
        Assert.Equal(account.Id, transactions[0].Transaction.AccountId);
        Assert.True(transactions[0].Transaction.Credited);
        Assert.Equal($"{currency1.CurrencyCode} {year} Forex Balance Translation", transactions[0].Transaction.Narration);
        Assert.Equal(0m, transactions[0].Amount);

        Assert.Equal(account.Id, transactions[1].Transaction.AccountId);
        Assert.False(transactions[1].Transaction.Credited);
        Assert.Equal($"{currency2.CurrencyCode} {year} Forex Balance Translation", transactions[1].Transaction.Narration);
        Assert.Equal(0m, transactions[1].Amount);
    }
}
