using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Tests.Unit;

public class AccountBalanceTests
{
    private static Balance Opening(Account account, long exchangeRateId, long currencyId, decimal value,
        Side type = Side.Debit, EntryKind entryKind = EntryKind.Journal) => new()
    {
        AccountId = account.Id,
        ExchangeRateId = exchangeRateId,
        CurrencyId = currencyId,
        EntryKind = entryKind,
        EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
        Reference = "opening",
        BalanceType = type,
        BalanceValue = value,
    };

    private static LedgerDbContext Context(Harness h, bool loggedOut) => loggedOut ? h.AnonymousDb() : h.Db;

    private static void NameEntity(Balance balance, bool loggedOut, Harness h)
    {
        if (loggedOut)
        {
            balance.EntityId = h.Entity.Id;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BalanceRelationships(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Inventory, "Inventory account");
        var exchangeRate = await h.ExchangeRateAsync(2m);
        var currency = await h.CurrencyAsync("EUR");

        var balance = Opening(account, exchangeRate.Id, currency.Id, 12.5m);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);
        await db.SaveChangesAsync();

        var loaded = await db.Balances
            .Include(b => b.Account)
            .Include(b => b.ExchangeRate)
            .Include(b => b.Period)
            .FirstAsync(b => b.Id == balance.Id);
        var year = DateTime.Now.Year;
        Assert.Equal(account.Name, loaded.Account!.Name);
        Assert.Equal(exchangeRate.Rate, loaded.ExchangeRate!.Rate);
        Assert.Equal(year, loaded.Period!.CalendarYear);
        Assert.Equal($"{account.Id}EUR{year}", loaded.Number);
        Assert.Equal($"Debit Balance: {account.Name} for year {year}", Labels.Balance(db.LedgerOptions, loaded.Account, year, Side.Debit, true));
        Assert.Equal($"{account.Name} for year {year}", Labels.Balance(db.LedgerOptions, loaded.Account, year, Side.Debit));
        Assert.Equal("Debit", db.LedgerOptions.BalanceNames[loaded.BalanceType]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BalanceAccountCurrency(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Receivable);
        var exchangeRate = await h.ExchangeRateAsync(105m);
        var usd = await h.CurrencyAsync("USD");

        var balance = Opening(account, exchangeRate.Id, usd.Id, 50m);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);
        await db.SaveChangesAsync();

        var loaded = await db.Balances.Include(b => b.ExchangeRate).FirstAsync(b => b.Id == balance.Id);
        Assert.Equal($"{account.Id}USD{DateTime.Now.Year}", loaded.Number);
        Assert.Equal(50m, loaded.Amount);
    }

    [Fact]
    public async Task BalanceEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var setup = h.AnonymousDb();

        var newEntity = new Entity { Name = "Other entity" };
        setup.Entities.Add(newEntity);
        await setup.SaveChangesAsync();
        var currency = new Currency { Name = "Other", CurrencyCode = "OTH", EntityId = newEntity.Id };
        setup.Currencies.Add(currency);
        await setup.SaveChangesAsync();
        newEntity.CurrencyId = currency.Id;
        await setup.SaveChangesAsync();

        var account = new Account { Name = "Other inventory", AccountType = AccountType.Inventory, CurrencyId = currency.Id, EntityId = newEntity.Id };
        var rate = new ExchangeRate { CurrencyId = currency.Id, ValidFrom = DateTime.Now.AddDays(-1), Rate = 1m, EntityId = newEntity.Id };
        setup.Accounts.Add(account);
        setup.ExchangeRates.Add(rate);
        await setup.SaveChangesAsync();
        for (var i = 0; i < 3; i++)
        {
            setup.Balances.Add(new Balance
            {
                EntityId = newEntity.Id,
                AccountId = account.Id,
                CurrencyId = currency.Id,
                ExchangeRateId = rate.Id,
                EntryDate = DateTime.Now.AddYears(-2),
                Reference = "opening",
                BalanceValue = 10m,
            });
        }

        await setup.SaveChangesAsync();
        await setup.DisposeAsync();

        // The harness user's entity sees none of them; the other entity's user sees all three
        Assert.Equal(0, await h.Db.Balances.CountAsync());
        await using var other = h.ContextFor(newEntity.Id);
        Assert.Equal(3, await other.Balances.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BalanceRecycling(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Receivable);
        var rate = await h.ExchangeRateAsync(105m);
        var balance = Opening(account, rate.Id, h.ReportingCurrencyId, 50m);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);
        await db.SaveChangesAsync();

        db.Balances.Remove(balance);
        await db.SaveChangesAsync();

        // Recycling only functions when a user is signed in
        var recycled = await db.Tombstones.FirstOrDefaultAsync();
        if (loggedOut)
        {
            Assert.Null(recycled);
            return;
        }

        Assert.NotNull(recycled);
        Assert.Equal(balance.Id, recycled.SubjectId);
        Assert.Equal(typeof(Balance).FullName, recycled.SubjectType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidAccountClassBalance(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.OperatingRevenue);
        var rate = await h.ExchangeRateAsync(1m);
        var balance = Opening(account, rate.Id, rate.CurrencyId, 100m, Side.Credit);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);

        var ex = await Assert.ThrowsAsync<InvalidAccountClassBalance>(() => db.SaveChangesAsync());
        Assert.Equal("Income Statement Accounts cannot have Opening Balances", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidBalanceEntry(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Receivable);
        var rate = await h.ExchangeRateAsync(1m);
        var balance = Opening(account, rate.Id, rate.CurrencyId, 100m, Side.Credit, EntryKind.CreditNote);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);

        var ex = await Assert.ThrowsAsync<InvalidBalanceEntry>(() => db.SaveChangesAsync());
        Assert.Equal("Opening Balance Entry must be one of: Client Invoice, Supplier Bill, Journal Entry", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidBalanceType(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Receivable);
        var rate = await h.ExchangeRateAsync(1m);
        var balance = Opening(account, rate.Id, rate.CurrencyId, 100m, (Side)99);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);

        var ex = await Assert.ThrowsAsync<InvalidBalanceType>(() => db.SaveChangesAsync());
        Assert.Equal("Opening Balance Type must be one of: Debit, Credit", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BalanceNegativeAmount(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = Context(h, loggedOut);
        var account = await h.AccountAsync(AccountType.Receivable);
        var rate = await h.ExchangeRateAsync(1m);
        var balance = Opening(account, rate.Id, rate.CurrencyId, -100m, Side.Credit);
        NameEntity(balance, loggedOut, h);
        db.Balances.Add(balance);

        var ex = await Assert.ThrowsAsync<NegativeAmount>(() => db.SaveChangesAsync());
        Assert.Equal("Balance Amount cannot be negative", ex.Message);
    }

    [Fact]
    public async Task InvalidBalanceDate()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var rate = await h.ExchangeRateAsync(1m);

        var entity = await h.Db.Entities.FirstAsync(e => e.Id == h.Entity.Id);
        entity.MidYearBalances = true;
        await h.Db.SaveChangesAsync();
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            ExchangeRateId = rate.Id,
            CurrencyId = rate.CurrencyId,
            EntryDate = DateTime.Now,
            Reference = "mid-year",
            BalanceValue = 100m,
        });
        await h.Db.SaveChangesAsync();

        entity.MidYearBalances = false;
        await h.Db.SaveChangesAsync();
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            ExchangeRateId = rate.Id,
            CurrencyId = rate.CurrencyId,
            EntryDate = DateTime.Now,
            Reference = "too late",
            BalanceValue = 100m,
        });

        var ex = await Assert.ThrowsAsync<InvalidBalanceDate>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Entry date must be earlier than the first day of the Balance's Period", ex.Message);
    }

    [Fact]
    public async Task InvalidBalanceCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var eur = await h.CurrencyAsync("EUR");
        var account = await h.AccountAsync(AccountType.Bank, "Savings & Loan", eur);
        var usd = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(1m);

        var balance = Opening(account, rate.Id, usd.Id, 100m);
        h.Db.Balances.Add(balance);

        var ex = await Assert.ThrowsAsync<InvalidCurrency>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Balance Currency must be the same as the Bank: Savings & Loan Account Currency", ex.Message);
    }
}
