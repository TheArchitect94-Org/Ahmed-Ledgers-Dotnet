using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class AccountTests
{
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

    private static async Task<Category> CategoryAsync(Harness h, AccountType type, string name)
    {
        var category = new Category { Name = name, CategoryType = type, EntityId = h.Entity.Id };
        h.Db.Categories.Add(category);
        await h.Db.SaveChangesAsync();
        return category;
    }

    private static async Task BalancesAsync(LedgerDbContext db, Account account, ExchangeRate rate, Period period,
        Side type, decimal value, int count)
    {
        for (var i = 0; i < count; i++)
        {
            db.Balances.Add(new Balance
            {
                AccountId = account.Id,
                CurrencyId = rate.CurrencyId,
                ExchangeRateId = rate.Id,
                PeriodId = period.Id,
                EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
                BalanceType = type,
                BalanceValue = value,
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task PeriodRateAsync(Harness h, Currency currency, decimal rate)
    {
        var exchangeRate = await h.ExchangeRateAsync(rate, currency);
        h.Db.PeriodRates.Add(new PeriodRate { PeriodId = h.Period.Id, ExchangeRateId = exchangeRate.Id });
        await h.Db.SaveChangesAsync();
    }

    private static async Task ReceiptAsync(Harness h, Account receivable, Currency currency, decimal rate)
    {
        var receipt = Harness.NewEntry(EntryKind.Receipt);
        receipt.AccountId = receivable.Id;
        receipt.EntryDate = DateTime.Now;
        receipt.Narration = "receipt";
        receipt.ExchangeRateId = (await h.ExchangeRateAsync(rate, currency)).Id;
        receipt.CurrencyId = currency.Id;
        var bank = await h.AccountAsync(AccountType.Bank, null, currency);
        receipt.AddLine(Harness.Line(bank, 100m));
        await h.Db.PostAsync(receipt);
    }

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
        var options = new Ahmed.Ledgers.LedgerOptions();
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

        var recycled = await db.Tombstones.SingleAsync();
        Assert.Equal(account.Id, recycled.SubjectId);
        Assert.Equal(typeof(Account).FullName, recycled.SubjectType);

        Assert.True(await db.RestoreAsync(account));
        Assert.Empty(await db.Tombstones.ToListAsync());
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
        await BalancesAsync(db, inventory, reporting, h.Period, Side.Debit, 50m, 3);
        await BalancesAsync(db, inventory, reporting, h.Period, Side.Credit, 40m, 2);
        AssertBalances(await db.OpeningBalanceAsync(inventory), (h.Currency.Id, 70m));

        var contra = await h.AccountAsync(AccountType.ContraAsset);
        var rate = await h.ExchangeRateAsync(25m);
        var nextYear = new Period { CalendarYear = DateTime.Now.Year + 1, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(nextYear);
        await db.SaveChangesAsync();

        await BalancesAsync(db, contra, rate, nextYear, Side.Debit, 100m, 3);
        await BalancesAsync(db, contra, rate, nextYear, Side.Credit, 80m, 2);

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
            await h.PostingAsync(receivable, Side.Debit, 50m, DateTime.Now);
        }

        for (var i = 0; i < 2; i++)
        {
            await h.PostingAsync(receivable, Side.Credit, 40m, DateTime.Now);
        }

        AssertBalances(await db.ClosingBalanceAsync(receivable), (h.Currency.Id, 70m));

        var reporting = await h.ExchangeRateAsync(1m, h.Currency);
        await BalancesAsync(db, receivable, reporting, h.Period, Side.Debit, 100m, 1);
        AssertBalances(await db.ClosingBalanceAsync(receivable), (h.Currency.Id, 170m));

        var foreign = await h.CurrencyAsync("GBX");
        var rate = await h.ExchangeRateAsync(105m, foreign);
        var client = await h.AccountAsync(AccountType.Receivable, null, foreign);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = rate.CurrencyId;
        invoice.ExchangeRateId = rate.Id;
        var line = Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), 100m);
        line.AddTax(await h.TaxAsync(16m));
        invoice.AddLine(line);
        await db.PostAsync(invoice);

        await BalancesAsync(db, client, rate, h.Period, Side.Debit, 100m, 1);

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

        await BalancesAsync(db, account1, reporting, h.Period, Side.Debit, 50m, 3);
        await BalancesAsync(db, account1, reporting, h.Period, Side.Credit, 40m, 2);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account2.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        var line = Harness.Line(account3, 100m);
        line.AddTax(await h.TaxAsync(16m, account4));
        invoice.AddLine(line);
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
    public async Task HangingEntries()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Receivable);
        var reporting = await h.ExchangeRateAsync(1m, h.Currency);
        await BalancesAsync(db, account, reporting, h.Period, Side.Debit, 100m, 1);

        db.Remove(account);
        var error = await Assert.ThrowsAsync<HangingEntries>(() => db.SaveChangesAsync());
        Assert.Equal(
            "Account cannot be deleted because it has existing Entries/Balances in the current Period",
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
        await BalancesAsync(db, client, reporting, h.Period, Side.Debit, 100m, 1);
        await BalancesAsync(db, client2, reporting, h.Period, Side.Debit, 25m, 1);

        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable })).SectionMovement);
        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control })).SectionMovement);

        var revenue = await h.AccountAsync(AccountType.OperatingRevenue);
        var tax = await h.AccountAsync(AccountType.Control);
        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        var line = Harness.Line(revenue, 100m);
        line.AddTax(await h.TaxAsync(16m, tax));
        invoice.AddLine(line);
        await db.PostAsync(invoice);

        Assert.Equal(-116m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Receivable })).SectionMovement);
        Assert.Equal(16m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Control })).SectionMovement);

        var supplier = await h.AccountAsync(AccountType.Payable);
        var asset = await h.AccountAsync(AccountType.NonCurrentAsset);
        await BalancesAsync(db, supplier, reporting, h.Period, Side.Credit, 50m, 1);
        await BalancesAsync(db, asset, reporting, h.Period, Side.Debit, 50m, 1);

        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.Payable })).SectionMovement);
        Assert.Equal(0m, (await db.SectionBalancesAsync(h.Entity, new[] { AccountType.NonCurrentAsset })).SectionMovement);

        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = supplier.Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.CurrencyId = h.Currency.Id;
        var billLine = Harness.Line(asset, 50m);
        billLine.AddTax(await h.TaxAsync(16m));
        bill.AddLine(billLine);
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
    public async Task AccountsEntries()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account1 = await h.AccountAsync(AccountType.Receivable);
        var account2 = await h.AccountAsync(AccountType.Receivable);
        var account3 = await h.AccountAsync(AccountType.OperatingRevenue);
        var account4 = await h.AccountAsync(AccountType.Control);

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = account2.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        var line = Harness.Line(account3, 100m);
        line.AddTax(await h.TaxAsync(16m, account4));
        invoice.AddLine(line);
        await db.PostAsync(invoice);

        var clientEntries = await db.GetEntriesAsync(account2);
        var first = clientEntries.Entries[0];
        Assert.Equal(invoice.Id, first.Entry.Id);
        Assert.Equal(invoice.Number, first.Entry.Number);
        Assert.Equal("Client Invoice", Labels.EntryKind(h.Options, first.Entry.EntryKind));
        Assert.Equal(116m, first.Amount);
        Assert.Equal(116m, clientEntries.Total);

        var incomeEntries = await db.GetEntriesAsync(account3);
        Assert.Equal(invoice.Id, incomeEntries.Entries[0].Entry.Id);
        Assert.Equal(invoice.Number, incomeEntries.Entries[0].Entry.Number);
        Assert.Equal("Client Invoice", Labels.EntryKind(h.Options, incomeEntries.Entries[0].Entry.EntryKind));
        Assert.Equal(100m, incomeEntries.Entries[0].Amount);
        Assert.Equal(100m, incomeEntries.Total);

        var taxEntries = await db.GetEntriesAsync(account4);
        Assert.Equal(invoice.Id, taxEntries.Entries[0].Entry.Id);
        Assert.Equal(invoice.Number, taxEntries.Entries[0].Entry.Number);
        Assert.Equal("Client Invoice", Labels.EntryKind(h.Options, taxEntries.Entries[0].Entry.EntryKind));
        Assert.Equal(16m, taxEntries.Entries[0].Amount);
        Assert.Equal(16m, taxEntries.Total);

        // Nothing is dated after the start of the window
        var later = await db.GetEntriesAsync(account2, startDate: DateTime.Today.AddDays(14));
        Assert.Equal(0m, later.Total);
        Assert.Empty(later.Entries);

        var splitDate = DateTime.Today.AddDays(21);
        if (!await db.Periods.AnyAsync(p => p.CalendarYear == splitDate.Year))
        {
            db.Periods.Add(new Period { CalendarYear = splitDate.Year, PeriodCount = 1, EntityId = h.Entity.Id });
            await db.SaveChangesAsync();
        }

        var account5 = await h.AccountAsync(AccountType.OperatingRevenue);
        var account6 = await h.AccountAsync(AccountType.Control);
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account1.Id;
        journal.EntryDate = splitDate;
        journal.Narration = "journal";
        journal.AddLine(Harness.Line(account5, 125m));
        journal.AddLine(Harness.Line(account6, 70m));
        await db.PostAsync(journal);

        var startDate = DateTime.Today.AddDays(14);
        var endDate = DateTime.Today.AddDays(28);
        Assert.Equal(-195m, (await db.GetEntriesAsync(account1, startDate, endDate)).Total);
        Assert.Equal(-125m, (await db.GetEntriesAsync(account5, startDate, endDate)).Total);
        Assert.Equal(-70m, (await db.GetEntriesAsync(account6, startDate, endDate)).Total);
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

        await BalancesAsync(db, account1, reporting, h.Period, Side.Debit, 50m, 3);
        await BalancesAsync(db, account1, reporting, h.Period, Side.Credit, 40m, 2);
        await BalancesAsync(db, account2, reporting, h.Period, Side.Debit, 10m, 2);
        await BalancesAsync(db, account3, reporting, h.Period, Side.Credit, 10m, 5);
        await BalancesAsync(db, account4, reporting, h.Period, Side.Credit, 10m, 6);
        await BalancesAsync(db, account4, reporting, h.Period, Side.Debit, 10m, 2);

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

        var invoice = Harness.NewEntry(EntryKind.Invoice);
        invoice.AccountId = client.Id;
        invoice.EntryDate = DateTime.Now;
        invoice.Narration = "invoice";
        invoice.CurrencyId = h.Currency.Id;
        invoice.AddLine(Harness.Line(revenue, 100m));
        await db.PostAsync(invoice);

        var invoice2 = Harness.NewEntry(EntryKind.Invoice);
        invoice2.AccountId = client2.Id;
        invoice2.EntryDate = DateTime.Now;
        invoice2.Narration = "invoice";
        invoice2.CurrencyId = h.Currency.Id;
        invoice2.AddLine(Harness.Line(revenue, 100m));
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
        await PeriodRateAsync(h, currency1, 1m);

        var account1 = await h.AccountAsync(AccountType.Receivable, null, currency1);
        await ReceiptAsync(h, account1, currency1, 110m);

        Assert.False(await db.IsClosedAsync(account1));
        await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id);
        Assert.True(await db.IsClosedAsync(account1));

        var differentYear = new Period { CalendarYear = h.Period.CalendarYear - 1, PeriodCount = 1, EntityId = h.Entity.Id };
        db.Periods.Add(differentYear);
        await db.SaveChangesAsync();
        Assert.False(await db.IsClosedAsync(account1, differentYear.CalendarYear));
    }

    [Fact]
    public async Task AccountTranslations()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var forex = await h.AccountAsync(AccountType.Equity);
        var currency1 = await h.CurrencyAsync("EUR");
        var currency2 = await h.CurrencyAsync("USD");
        await PeriodRateAsync(h, currency1, 100m);
        await PeriodRateAsync(h, currency2, 100m);

        var account = await h.AccountAsync(AccountType.Receivable, null, currency1);
        await ReceiptAsync(h, account, currency1, 110m);
        await ReceiptAsync(h, account, currency2, 90m);

        Assert.False(await db.IsClosedAsync(account));
        await db.PrepareBalancesTranslationAsync(Harness.AdjustingCopy(h.Period), forex.Id);

        var entries = (await db.TranslationsAsync(account)).Entries;
        Assert.True(await db.IsClosedAsync(account));

        var year = h.Period.CalendarYear;
        Assert.Equal(account.Id, entries[0].Entry.AccountId);
        Assert.True(entries[0].Entry.Credited);
        Assert.Equal($"{currency1.CurrencyCode} {year} Forex Balance Translation", entries[0].Entry.Narration);
        Assert.Equal(0m, entries[0].Amount);

        Assert.Equal(account.Id, entries[1].Entry.AccountId);
        Assert.False(entries[1].Entry.Credited);
        Assert.Equal($"{currency2.CurrencyCode} {year} Forex Balance Translation", entries[1].Entry.Narration);
        Assert.Equal(0m, entries[1].Amount);
    }
}
