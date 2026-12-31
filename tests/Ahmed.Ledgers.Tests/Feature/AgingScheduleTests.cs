using Ahmed.Ledgers;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Tests.Feature;

public class AgingScheduleTests
{
    private static async Task OpeningAsync(Harness h, Account account, decimal value)
    {
        var rate = await h.ExchangeRateAsync(1m, h.Currency);
        h.Db.Balances.Add(new Balance
        {
            AccountId = account.Id,
            CurrencyId = h.Currency.Id,
            ExchangeRateId = rate.Id,
            PeriodId = h.Period.Id,
            EntryDate = DateTime.Now.AddYears(-1).AddMonths(-6),
            Reference = "opening",
            EntryKind = EntryKind.Journal,
            BalanceType = Side.Debit,
            BalanceValue = value,
        });
        await h.Db.SaveChangesAsync();
    }

    private static async Task<T> PostAsync<T>(Harness h, T entry, DateTime date, decimal amount) where T : Entry
    {
        entry.EntryDate = date;
        entry.Narration = "entry";
        entry.AddLine(Harness.Line(await h.AccountAsync(AccountType.OperatingRevenue), amount));
        await h.Db.PostAsync(entry);
        return entry;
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
        var invoice = await PostAsync(h, Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = account1.Id;
            e.Narration = "invoice";
        }), endOfYear.AddDays(-20), 100m);
        var creditNote = await PostAsync(h, Harness.NewEntry(EntryKind.CreditNote, e =>
        {
            e.AccountId = account1.Id;
            e.Narration = "credit note";
        }), endOfYear.AddDays(-20), 50m);
        h.Db.Settlements.Add(new Settlement { EntityId = h.Entity.Id, EntryId = creditNote.Id, TargetId = invoice.Id, TargetType = SettlementTarget.Entry, Amount = 50m });
        await h.Db.SaveChangesAsync();

        // 91 - 180 days: a journal of 75 debiting the account
        var journal = Harness.NewEntry(EntryKind.Journal);
        journal.AccountId = account1.Id;
        journal.Narration = "journal";
        journal.Credited = false;
        await PostAsync(h, journal, endOfYear.AddMonths(-5), 75m);

        // 31 - 90 days: an invoice of 100 on the second account
        await PostAsync(h, Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = account2.Id;
            e.Narration = "invoice";
        }), endOfYear.AddMonths(-2), 100m);

        // 181 - 270 days: an invoice of 150, and 271 - 365 days: an invoice of 175
        await PostAsync(h, Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = account2.Id;
            e.Narration = "invoice";
        }), endOfYear.AddMonths(-8), 150m);
        await PostAsync(h, Harness.NewEntry(EntryKind.Invoice, e =>
        {
            e.AccountId = account2.Id;
            e.Narration = "invoice";
        }), endOfYear.AddMonths(-10), 175m);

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
