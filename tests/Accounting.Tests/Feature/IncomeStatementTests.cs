using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Entries;

namespace Accounting.Tests.Feature;

public class IncomeStatementTests
{
    private static long Owner(Harness h, bool loggedOut) => loggedOut ? h.Entity.Id : 0;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IncomeStatementSections(bool loggedOut)
    {
        await using var h = await Harness.CreateAsync();
        var db = loggedOut ? h.AnonymousDb() : h.Db;
        var owner = Owner(h, loggedOut);

        // Operating revenue: a cash sale of 200 in a foreign currency, with 16% tax
        var currency = await h.CurrencyAsync(context: db);
        var currencyRate = await h.ExchangeRateAsync(1m, currency, context: db);
        var cashSale = new CashSale
        {
            AccountId = (await h.AccountAsync(AccountType.Bank, currency: currency, context: db)).Id,
            EntryDate = DateTime.Now,
            CurrencyId = currency.Id,
            ExchangeRateId = currencyRate.Id,
            Narration = "cash sale",
            EntityId = owner,
        };
        var saleLine = Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 200m);
        saleLine.AddTax(await h.TaxAsync(16, context: db));
        cashSale.AddLine(saleLine);
        await db.PostAsync(cashSale);

        // A credit note of 50 in a client's currency at 1.1, and an invoice of 100 at 1, with 50 of the invoice cleared
        // by the credit note; the difference in rates is a forex gain of 5
        var clientCurrency = await h.CurrencyAsync(context: db);
        var creditRate = await h.ExchangeRateAsync(1.1m, clientCurrency, context: db);
        var invoiceRate = await h.ExchangeRateAsync(1m, clientCurrency, context: db);
        var client = await h.AccountAsync(AccountType.Receivable, "Client", clientCurrency, context: db);

        var creditNote = new CreditNote
        {
            AccountId = client.Id,
            EntryDate = DateTime.Now,
            Narration = "credit note",
            CurrencyId = clientCurrency.Id,
            ExchangeRateId = creditRate.Id,
            EntityId = owner,
        };
        creditNote.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 50m));
        await db.PostAsync(creditNote);

        var invoice = new SalesInvoice
        {
            AccountId = client.Id,
            EntryDate = DateTime.Now,
            Narration = "invoice",
            CurrencyId = clientCurrency.Id,
            ExchangeRateId = invoiceRate.Id,
            EntityId = owner,
        };
        invoice.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 100m));
        await db.PostAsync(invoice);

        var forex = await h.AccountAsync(AccountType.NonOperatingRevenue, "Forex", context: db);
        db.Settlements.Add(new Settlement
        {
            EntityId = h.Entity.Id,
            SettlementDate = DateTime.Now,
            EntryId = creditNote.Id,
            TargetId = invoice.Id,
            TargetType = SettlementTarget.Entry,
            ForexAccountId = forex.Id,
            Amount = 50m,
        });
        await db.SaveChangesAsync();

        // Non operating revenue: a journal entry of 200 with 16% tax, in its own currency
        var journalCurrency = await h.CurrencyAsync(context: db);
        var journalRate = await h.ExchangeRateAsync(1m, journalCurrency, context: db);
        var journal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Bank, currency: journalCurrency, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "journal",
            Credited = false,
            CurrencyId = journalCurrency.Id,
            ExchangeRateId = journalRate.Id,
            EntityId = owner,
        };
        var journalLine = Harness.Line(await h.AccountAsync(AccountType.NonOperatingRevenue, context: db), 200m);
        journalLine.AddTax(await h.TaxAsync(16, context: db));
        journal.AddLine(journalLine);
        await db.PostAsync(journal);

        // Operating expense: a supplier bill of 100 with 16% tax
        var bill = new PurchaseBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "operating bill",
            EntityId = owner,
        };
        var operatingLine = Harness.Line(await h.AccountAsync(AccountType.OperatingExpense, context: db), 100m);
        operatingLine.AddTax(await h.TaxAsync(16, context: db));
        bill.AddLine(operatingLine);
        await db.PostAsync(bill);

        // Non operating expenses: a direct expense bill of 70 with tax, an overhead journal of 70, a cash purchase of 70
        // in another currency, and a debit note of 50 against other expenses
        var directBill = new PurchaseBill
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "direct bill",
            EntityId = owner,
        };
        var directLine = Harness.Line(await h.AccountAsync(AccountType.DirectExpense, context: db), 70m);
        directLine.AddTax(await h.TaxAsync(16, context: db));
        directBill.AddLine(directLine);
        await db.PostAsync(directBill);

        var overheadJournal = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "overhead journal",
            EntityId = owner,
        };
        overheadJournal.AddLine(Harness.Line(await h.AccountAsync(AccountType.OverheadExpense, context: db), 70m));
        await db.PostAsync(overheadJournal);

        var purchaseCurrency = await h.CurrencyAsync(context: db);
        var purchaseRate = await h.ExchangeRateAsync(1m, purchaseCurrency, context: db);
        var cashPurchase = new CashPurchase
        {
            AccountId = (await h.AccountAsync(AccountType.Bank, currency: purchaseCurrency, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "cash purchase",
            CurrencyId = purchaseCurrency.Id,
            ExchangeRateId = purchaseRate.Id,
            EntityId = owner,
        };
        cashPurchase.AddLine(Harness.Line(await h.AccountAsync(AccountType.OtherExpense, context: db), 70m));
        await db.PostAsync(cashPurchase);

        var debitNote = new DebitNote
        {
            AccountId = (await h.AccountAsync(AccountType.Payable, context: db)).Id,
            EntryDate = DateTime.Now,
            Narration = "debit note",
            EntityId = owner,
        };
        debitNote.AddLine(Harness.Line(await h.AccountAsync(AccountType.OtherExpense, context: db), 50m));
        await db.PostAsync(debitNote);

        var statement = new IncomeStatement(db, h.Entity);
        await statement.GetSectionsAsync();

        Assert.Equal(-245m, statement.Balances["OPERATING_REVENUES"]["OPERATING_REVENUE"]);
        Assert.Equal(100m, statement.Balances["OPERATING_EXPENSES"]["OPERATING_EXPENSE"]);
        Assert.Equal(-205m, statement.Balances["NON_OPERATING_REVENUES"]["NON_OPERATING_REVENUE"]);
        Assert.Equal(70m, statement.Balances["NON_OPERATING_EXPENSES"]["DIRECT_EXPENSE"]);
        Assert.Equal(70m, statement.Balances["NON_OPERATING_EXPENSES"]["OVERHEAD_EXPENSE"]);
        Assert.Equal(20m, statement.Balances["NON_OPERATING_EXPENSES"]["OTHER_EXPENSE"]);

        Assert.Equal(145m, statement.Results["GROSS_PROFIT"]);
        Assert.Equal(350m, statement.Results["TOTAL_REVENUE"]);
        Assert.Equal(190m, statement.Results["NET_PROFIT"]);

        // The same figures for the calendar month, from the postings
        var monthly = await IncomeStatement.GetResultsAsync(db, h.Entity, DateTime.Now.Month, DateTime.Now.Year);
        Assert.Equal(245m, monthly["OPERATING_REVENUES"]);
        Assert.Equal(205m, monthly["NON_OPERATING_REVENUES"]);
        Assert.Equal(100m, monthly["OPERATING_EXPENSES"]);
        Assert.Equal(145m, monthly["GROSS_PROFIT"]);
        Assert.Equal(160m, monthly["NON_OPERATING_EXPENSES"]);
        Assert.Equal(190m, monthly["NET_PROFIT"]);
    }
}
