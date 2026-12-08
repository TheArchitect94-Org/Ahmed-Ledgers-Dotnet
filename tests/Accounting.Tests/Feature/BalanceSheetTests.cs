using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/BalanceSheetTest.php. The logged out variant saves through a context with no user, so the
/// records must name their entity; the report itself is given the entity explicitly.
/// </summary>
public class BalanceSheetTests
{
    /// <summary>An opening balance in the current reporting period, dated before it, as the upstream Balance factory creates.</summary>
    private static async Task OpeningBalanceAsync(Harness h, AccountingDbContext db, Account account, EntryType type, decimal value, bool loggedOut)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = type,
            BalanceValue = value,
        };
        if (loggedOut)
        {
            balance.EntityId = h.Entity.Id;
        }

        db.Balances.Add(balance);
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BalanceSheetSections(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = loggedOut ? h.AnonymousDb() : h.Db;

        await OpeningBalanceAsync(h, db, await h.AccountAsync(AccountType.Inventory, context: db), EntryType.Debit, 100m, loggedOut);
        await OpeningBalanceAsync(h, db, await h.AccountAsync(AccountType.CurrentLiability, context: db), EntryType.Credit, 100m, loggedOut);

        // A supplier bill: 100 of non current assets plus 16% VAT on the payable
        var bill = new SupplierBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "bill",
            EntityId = loggedOut ? h.Entity.Id : 0,
        };
        var billLine = Harness.LineItem(await h.AccountAsync(AccountType.NonCurrentAsset, context: db), 100m);
        billLine.AddVat(await h.VatAsync(16, context: db));
        bill.AddLineItem(billLine);
        await db.PostAsync(bill);

        // A cash sale in a foreign currency: 200 of revenue plus 16% VAT into a bank account in that currency
        var currency = await h.CurrencyAsync(context: db);
        var currencyRate = await h.ExchangeRateAsync(1m, currency, context: db);
        var cashSale = new CashSale
        {
            AccountId = (await h.AccountAsync(AccountType.Bank, currency: currency, context: db)).Id,
            TransactionDate = DateTime.Now,
            CurrencyId = currency.Id,
            ExchangeRateId = currencyRate.Id,
            Narration = "sale",
            EntityId = loggedOut ? h.Entity.Id : 0,
        };
        var saleLine = Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 200m);
        saleLine.AddVat(await h.VatAsync(16, context: db));
        cashSale.AddLineItem(saleLine);
        await db.PostAsync(cashSale);

        // A journal entry debiting equity 70 and crediting reconciliation 70
        var journal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Equity, context: db)).Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            Credited = false,
            EntityId = loggedOut ? h.Entity.Id : 0,
        };
        journal.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Reconciliation, context: db), 70m));
        await db.PostAsync(journal);

        var balanceSheet = new BalanceSheet(db, h.Entity);
        await balanceSheet.GetSectionsAsync();

        Assert.Equal(100m, balanceSheet.Balances["ASSETS"]["INVENTORY"]);
        Assert.Equal(232m, balanceSheet.Balances["ASSETS"]["BANK"]);
        Assert.Equal(100m, balanceSheet.Balances["ASSETS"]["NON_CURRENT_ASSET"]);
        Assert.Equal(-16m, balanceSheet.Balances["LIABILITIES"]["CONTROL"]);
        Assert.Equal(-100m, balanceSheet.Balances["LIABILITIES"]["CURRENT_LIABILITY"]);
        Assert.Equal(-116m, balanceSheet.Balances["LIABILITIES"]["PAYABLE"]);
        Assert.Equal(70m, balanceSheet.Balances["EQUITY"]["EQUITY"]);
        Assert.Equal(-200m, balanceSheet.Balances["EQUITY"]["NET_PROFIT"]);
        Assert.Equal(-70m, balanceSheet.Balances["RECONCILIATION"]["RECONCILIATION"]);

        // The sheet balances: net assets equal total equity (the net profit is in equity)
        Assert.Equal(130m, balanceSheet.Results["NET_ASSETS"]);
        Assert.Equal(130m, balanceSheet.Results["TOTAL_EQUITY"]);
    }
}
