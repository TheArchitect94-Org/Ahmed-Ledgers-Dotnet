using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class BalanceSheetTests
{
    private static async Task OpeningBalanceAsync(Harness h, LedgerDbContext db, Account account, Side type, decimal value, bool loggedOut)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency, context: db);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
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

        await OpeningBalanceAsync(h, db, await h.AccountAsync(AccountType.Inventory, context: db), Side.Debit, 100m, loggedOut);
        await OpeningBalanceAsync(h, db, await h.AccountAsync(AccountType.CurrentLiability, context: db), Side.Credit, 100m, loggedOut);

        // A supplier bill: 100 of non current assets plus 16% tax on the payable
        var bill = Harness.NewEntry(EntryKind.Bill);
        bill.AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id;
        bill.EntryDate = DateTime.Now;
        bill.Narration = "bill";
        bill.EntityId = loggedOut ? h.Entity.Id : 0;
        var billLine = Harness.Line(await h.AccountAsync(AccountType.NonCurrentAsset, context: db), 100m);
        billLine.AddTax(await h.TaxAsync(16, context: db));
        bill.AddLine(billLine);
        await db.PostAsync(bill);

        // A cash sale in a foreign currency: 200 of revenue plus 16% tax into a bank account in that currency
        var currency = await h.CurrencyAsync(context: db);
        var currencyRate = await h.ExchangeRateAsync(1m, currency, context: db);
        var cashSale = Harness.NewEntry(EntryKind.CashSale);
        cashSale.AccountId = (await h.AccountAsync(AccountType.Bank, currency: currency, context: db)).Id;
        cashSale.EntryDate = DateTime.Now;
        cashSale.CurrencyId = currency.Id;
        cashSale.ExchangeRateId = currencyRate.Id;
        cashSale.Narration = "sale";
        cashSale.EntityId = loggedOut ? h.Entity.Id : 0;
        var saleLine = Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 200m);
        saleLine.AddTax(await h.TaxAsync(16, context: db));
        cashSale.AddLine(saleLine);
        await db.PostAsync(cashSale);

        // A journal entry debiting equity 70 and crediting reconciliation 70
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = (await h.AccountAsync(AccountType.Equity, context: db)).Id;
        journal.EntryDate = DateTime.Now;
        journal.Narration = "journal";
        journal.Credited = false;
        journal.EntityId = loggedOut ? h.Entity.Id : 0;
        journal.AddLine(Harness.Line(await h.AccountAsync(AccountType.Reconciliation, context: db), 70m));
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
