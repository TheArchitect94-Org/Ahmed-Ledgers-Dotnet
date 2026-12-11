using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests;

internal sealed class TestUser(long entityId) : IAccountingUserContext
{
    public string? UserId => "test-user";
    public long? EntityId => entityId;
}

public sealed class Harness : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private Account? placeholder;

    private Harness(SqliteConnection connection, AccountingDbContext db, Entity entity, Currency currency, ReportingPeriod period)
    {
        _connection = connection;
        Db = db;
        Entity = entity;
        Currency = currency;
        Period = period;
    }

    public AccountingDbContext Db { get; }
    public Entity Entity { get; }
    public Currency Currency { get; }
    public ReportingPeriod Period { get; }
    public long ReportingCurrencyId => Currency.Id;

    public static async Task<Harness> CreateAsync(Action<AccountingOptions>? configure = null)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var options = new AccountingOptions { HashSeed = "test-seed" };
        configure?.Invoke(options);

        // The entity is created before the user context exists, so the first save runs unscoped
        var setup = new AccountingDbContext(new DbContextOptionsBuilder().UseSqlite(connection).Options, options);
        await setup.Database.EnsureCreatedAsync();

        var entity = new Entity { Name = "Test Entity" };
        setup.Entities.Add(entity);
        await setup.SaveChangesAsync();

        var currency = new Currency { Name = "Pound Sterling", CurrencyCode = "GBP", EntityId = entity.Id };
        setup.Currencies.Add(currency);
        await setup.SaveChangesAsync();

        entity.CurrencyId = currency.Id;
        await setup.SaveChangesAsync();

        var period = new ReportingPeriod
        {
            CalendarYear = DateTime.Now.Year,
            PeriodCount = 1,
            EntityId = entity.Id,
        };
        setup.ReportingPeriods.Add(period);
        await setup.SaveChangesAsync();
        await setup.DisposeAsync();

        var db = new AccountingDbContext(new DbContextOptionsBuilder().UseSqlite(connection).Options, options, new TestUser(entity.Id));
        return new Harness(connection, db, entity, currency, period);
    }

    public AccountingDbContext AnonymousDb() => ContextFor(null);

    public AccountingDbContext ContextFor(long? entityId) =>
        new(new DbContextOptionsBuilder().UseSqlite(_connection).Options, Options, entityId is { } id ? new TestUser(id) : new AnonymousAccountingUserContext());

    public AccountingOptions Options => Db.AccountingOptions;

    public static ReportingPeriod AdjustingCopy(ReportingPeriod period) => new()
    {
        Id = period.Id,
        EntityId = period.EntityId,
        CalendarYear = period.CalendarYear,
        PeriodCount = period.PeriodCount,
        Status = PeriodStatus.Adjusting,
    };

    // The helpers below save through `context` when one is given, else through Db. A test that posts through another
    // context (the logged out variants) must create its records through that same context: a record loaded by one
    // context and saved by another drags a second copy of its entity into the second context's change tracker.

    public async Task<Account> AccountAsync(AccountType type, string? name = null, Currency? currency = null, AccountingDbContext? context = null)
    {
        var db = context ?? Db;
        var account = new Account
        {
            Name = name ?? $"{type} account",
            AccountType = type,
            CurrencyId = (currency ?? Currency).Id,
            EntityId = Entity.Id,
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        return account;
    }

    public async Task<Vat> VatAsync(decimal rate, Account? account = null, AccountingDbContext? context = null)
    {
        var db = context ?? Db;

        if (rate != 0)
        {
            account ??= await AccountAsync(AccountType.Control, "VAT control", context: db);
        }

        var vat = new Vat
        {
            Name = $"VAT {rate}",
            Code = $"V{rate}",
            Rate = rate,
            AccountId = rate == 0 ? null : account?.Id,
            EntityId = Entity.Id,
        };
        db.Vats.Add(vat);
        await db.SaveChangesAsync();
        return vat;
    }

    public static LineItem LineItem(Account account, decimal amount, decimal quantity = 1m) =>
        new() { AccountId = account.Id, Amount = amount, Quantity = quantity };

    public async Task<Currency> CurrencyAsync(string? code = null, AccountingDbContext? context = null)
    {
        var db = context ?? Db;
        var currency = new Currency
        {
            Name = $"Currency {code ?? Guid.NewGuid().ToString("N")[..6]}",
            CurrencyCode = code ?? $"C{Guid.NewGuid():N}"[..3].ToUpperInvariant(),
            EntityId = Entity.Id,
        };
        db.Currencies.Add(currency);
        await db.SaveChangesAsync();
        return currency;
    }

    public async Task<ExchangeRate> ExchangeRateAsync(decimal rate, Currency? currency = null, AccountingDbContext? context = null)
    {
        var db = context ?? Db;
        currency ??= await CurrencyAsync(context: db);
        var exchangeRate = new ExchangeRate
        {
            CurrencyId = currency.Id,
            ValidFrom = DateTime.Now.AddDays(-1),
            Rate = rate,
            EntityId = Entity.Id,
        };
        db.ExchangeRates.Add(exchangeRate);
        await db.SaveChangesAsync();
        return exchangeRate;
    }

    public async Task<Ledger> LedgerAsync(Account postAccount, EntryType entryType, decimal amount, DateTime postingDate,
        Account? folioAccount = null)
    {
        placeholder ??= await AccountAsync(AccountType.Bank, "Placeholder bank");
        var journal = new JournalEntry { AccountId = placeholder.Id, TransactionDate = DateTime.Now, Narration = "placeholder" };
        Db.Transactions.Add(journal);
        await Db.SaveChangesAsync();

        var folio = folioAccount ?? await AccountAsync(AccountType.Reconciliation, "Folio");
        var ledger = new Ledger
        {
            EntityId = Entity.Id,
            TransactionId = journal.Id,
            CurrencyId = Currency.Id,
            PostAccountId = postAccount.Id,
            FolioAccountId = folio.Id,
            EntryType = entryType,
            PostingDate = postingDate,
            Amount = amount,
        };
        Db.Ledgers.Add(ledger);
        await Db.SaveChangesAsync();
        return ledger;
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
