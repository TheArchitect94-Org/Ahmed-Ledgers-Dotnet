using Accounting;
using Accounting.Data;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Services;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/AgingScheduleTest.php. These transactions set their dates (upstream uses
/// <c>transaction_date</c> here, which is honoured), and the schedule is as at the end of this year, as upstream.
/// </summary>
public class AgingScheduleTests
{
    /// <summary>An opening balance in the current reporting period, a year back, as the upstream Balance factory creates.</summary>
    private static async Task OpeningAsync(Harness h, Account account, decimal value)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = DateTime.Now.AddYears(-1),
            Reference = "opening",
            TransactionType = TransactionType.JN,
            BalanceType = EntryType.Debit,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>A transaction on the account, with one line of the amount on a new operating revenue account.</summary>
    private static async Task<T> PostAsync<T>(Harness h, T transaction, DateTime date, decimal amount) where T : Transaction
    {
        transaction.TransactionDate = date;
        transaction.Narration = "transaction";
        transaction.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), amount));
        await h.Db.PostAsync(transaction);
        return transaction;
    }

    [Fact]
    public async Task ReceivablesAgingSchedule()
    {
        await using var h = await Harness.CreateAsync();
        var account1 = await h.AccountAsync(AccountType.Receivable);
        var account2 = await h.AccountAsync(AccountType.Receivable);

        // 365+: an opening balance of 25, a year back
        await OpeningAsync(h, account1, 25m);

        // Current: an invoice of 100 with a credit note of 50 that clears 50 of it
        var endOfYear = new DateTime(DateTime.Now.Year, 12, 31, 23, 59, 59, 999);
        var invoice = await PostAsync(h, new ClientInvoice { AccountId = account1.Id, Narration = "invoice" }, endOfYear.AddDays(-20), 100m);
        var creditNote = await PostAsync(h, new CreditNote { AccountId = account1.Id, Narration = "credit note" }, endOfYear.AddDays(-20), 50m);
        h.Db.Assignments.Add(new Assignment { EntityId = h.Entity.Id, TransactionId = creditNote.Id, ClearedId = invoice.Id, ClearedType = ClearableType.Transaction, Amount = 50m });
        await h.Db.SaveChangesAsync();

        // 91 - 180 days: a journal of 75 debiting the account
        var journal = new JournalEntry { AccountId = account1.Id, Narration = "journal", Credited = false };
        await PostAsync(h, journal, endOfYear.AddMonths(-5), 75m);

        // 31 - 90 days: an invoice of 100 on the second account
        await PostAsync(h, new ClientInvoice { AccountId = account2.Id, Narration = "invoice" }, endOfYear.AddMonths(-2), 100m);

        // 181 - 270 days: an invoice of 150, and 271 - 365 days: an invoice of 175
        await PostAsync(h, new ClientInvoice { AccountId = account2.Id, Narration = "invoice" }, endOfYear.AddMonths(-8), 150m);
        await PostAsync(h, new ClientInvoice { AccountId = account2.Id, Narration = "invoice" }, endOfYear.AddMonths(-10), 175m);

        var schedule = new AgingSchedule(h.Db, h.Entity, AccountType.Receivable, new DateTime(endOfYear.Year, 12, 31));
        await schedule.GetSectionsAsync();

        Assert.Equal(h.Options.AgingScheduleBrackets, schedule.Brackets);
        Assert.Equal(50m, schedule.Balances["current"]);
        Assert.Equal(100m, schedule.Balances["31 - 90 days"]);
        Assert.Equal(75m, schedule.Balances["91 - 180 days"]);
        Assert.Equal(150m, schedule.Balances["181 - 270 days"]);
        Assert.Equal(175m, schedule.Balances["271 - 365 days"]);
        Assert.Equal(25m, schedule.Balances["365+ (bad debts)"]);

        Assert.Equal(2, schedule.Accounts.Count);
        Assert.Equal(account1.Id, schedule.Accounts[0].Account.Id);
        Assert.Equal(50m, schedule.Accounts[0].Balances["current"]);
        Assert.Equal(0m, schedule.Accounts[0].Balances["31 - 90 days"]);
        Assert.Equal(75m, schedule.Accounts[0].Balances["91 - 180 days"]);
        Assert.Equal(0m, schedule.Accounts[0].Balances["181 - 270 days"]);
        Assert.Equal(0m, schedule.Accounts[0].Balances["271 - 365 days"]);
        Assert.Equal(25m, schedule.Accounts[0].Balances["365+ (bad debts)"]);

        Assert.Equal(account2.Id, schedule.Accounts[1].Account.Id);
        Assert.Equal(0m, schedule.Accounts[1].Balances["current"]);
        Assert.Equal(100m, schedule.Accounts[1].Balances["31 - 90 days"]);
        Assert.Equal(0m, schedule.Accounts[1].Balances["91 - 180 days"]);
        Assert.Equal(150m, schedule.Accounts[1].Balances["181 - 270 days"]);
        Assert.Equal(175m, schedule.Accounts[1].Balances["271 - 365 days"]);
        Assert.Equal(0m, schedule.Accounts[1].Balances["365+ (bad debts)"]);
    }
}
