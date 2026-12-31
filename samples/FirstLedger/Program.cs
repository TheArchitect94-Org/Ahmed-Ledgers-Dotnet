using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Microsoft.EntityFrameworkCore;

var options = new DbContextOptionsBuilder().UseSqlite("Data Source=:memory:").Options;
await using var db = new LedgerDbContext(options, new LedgerOptions { HashSeed = "sample-only" });
// Keeping the connection open gives this run its own temporary ledger.
await db.Database.OpenConnectionAsync();
await db.Database.MigrateAsync();

// A time of day keeps the postings off the first instant of the period, which the ledger reserves for opening balances.
var today = DateTime.Now;
var shop = new Entity { Name = "Example Bookshop" };
db.Entities.Add(shop);
await db.SaveChangesAsync();

var pounds = new Currency { EntityId = shop.Id, Name = "Pound Sterling", CurrencyCode = "GBP" };
db.Currencies.Add(pounds);
await db.SaveChangesAsync();
shop.CurrencyId = pounds.Id;
db.Periods.Add(new Period { EntityId = shop.Id, CalendarYear = today.Year, PeriodCount = 1 });

var bank = AddAccount("Bank", AccountType.Bank);
var customer = AddAccount("Customer", AccountType.Receivable);
var sales = AddAccount("Book sales", AccountType.OperatingRevenue);
await db.SaveChangesAsync();

await PostAsync(EntryKind.CashSale, "Books sold at the counter", bank, sales, 25m);
var invoice = await PostAsync(EntryKind.Invoice, "Books invoiced to customer", customer, sales, 75m);
var receipt = await PostAsync(EntryKind.Receipt, "Customer paid by bank transfer", customer, bank, 75m);
db.Settlements.Add(new Settlement
{
    EntityId = shop.Id, EntryId = receipt.Id, TargetType = SettlementTarget.Entry,
    TargetId = invoice.Id, Amount = 75m, SettlementDate = today
});
await db.SaveChangesAsync();

var balanceSheet = new BalanceSheet(db, shop);
await balanceSheet.GetSectionsAsync();
Console.WriteLine(balanceSheet.ToText());

var incomeStatement = new IncomeStatement(db, shop);
await incomeStatement.GetSectionsAsync();
Console.WriteLine(incomeStatement.ToText());

Account AddAccount(string name, AccountType type)
{
    var account = new Account { Name = name, AccountType = type, EntityId = shop.Id, CurrencyId = pounds.Id };
    db.Accounts.Add(account);
    return account;
}

async Task<Entry> PostAsync(EntryKind kind, string description, Account main, Account other, decimal amount)
{
    var entry = new Entry(kind)
    {
        EntityId = shop.Id, AccountId = main.Id, CurrencyId = pounds.Id,
        Narration = description, EntryDate = today
    };
    entry.AddLine(new EntryLine { AccountId = other.Id, Amount = amount, Quantity = 1m });
    await db.PostAsync(entry);
    return entry;
}
