using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>One receivable or payable line of an account schedule.</summary>
public sealed record ScheduleLine(
    long Id,
    bool IsBalance,
    string EntryKind,
    DateTime EntryDate,
    decimal OriginalAmount,
    decimal AmountCleared,
    decimal UnclearedAmount,
    int Age);

/// <summary>The result of an account schedule: its lines and totals.</summary>
public sealed record AccountScheduleResult(
    IReadOnlyList<ScheduleLine> Entries,
    decimal OriginalAmount,
    decimal AmountCleared,
    decimal UnclearedAmount,
    int TotalAge,
    decimal AverageAge);

/// <summary>The schedule of a receivable or payable account as at an end date.</summary>
public sealed class AccountSchedule
{
    private readonly DateTime _endDate;

    /// <summary>Creates the schedule of a receivable or payable account.</summary>
    public AccountSchedule(LedgerDbContext db, Account? account, long? currencyId = null, DateTime? endDate = null)
    {
        Db = db;
        Account = account ?? throw new MissingAccount("Account Schedule");
        if (account.AccountType is not (AccountType.Receivable or AccountType.Payable))
        {
            var labels = new[] { AccountType.Receivable, AccountType.Payable }.Select(t => Labels.AccountType(db.LedgerOptions, t));
            throw new InvalidAccountType("Schedule", labels);
        }

        CurrencyId = currencyId;
        _endDate = endDate ?? DateTime.Now;
    }

    private LedgerDbContext Db { get; }

    /// <summary>The receivable or payable account the schedule is for.</summary>
    public Account Account { get; }

    /// <summary>The currency the schedule is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The end date the schedule is as at.</summary>
    public DateTime EndDate => _endDate;

    /// <summary>The uncleared opening balances and entries, balances first.</summary>
    internal List<ScheduleLine> Entries { get; } = [];

    /// <summary>The sum of the original amounts of the lines.</summary>
    internal decimal OriginalAmount { get; private set; }

    /// <summary>The sum of the amounts cleared by the end date.</summary>
    internal decimal AmountCleared { get; private set; }

    /// <summary>The sum of the uncleared amounts.</summary>
    internal decimal UnclearedAmount { get; private set; }

    /// <summary>The sum of the ages of the lines, in days.</summary>
    internal int TotalAge { get; private set; }

    /// <summary>The average age of the lines in whole days, rounded half away from zero.</summary>
    internal decimal AverageAge { get; private set; }

    /// <summary>Loads the schedule and returns it.</summary>
    public async Task<AccountScheduleResult> GetEntriesAsync(CancellationToken ct = default)
    {
        Entries.Clear();
        OriginalAmount = 0m;
        AmountCleared = 0m;
        UnclearedAmount = 0m;
        TotalAge = 0;
        AverageAge = 0m;

        var entity = await Db.RequireEntityAsync(Account.EntityId, ct);
        var start = entity.PeriodStartFor(_endDate);

        // Opening balances of the period the end date is in
        var label = PeriodMath.Year(_endDate, entity.YearStart);
        var period = await Db.Unscoped<Period>()
            .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == label, ct);
        if (period is not null)
        {
            var balances = await Db.Unscoped<Balance>()
                .Include(b => b.ExchangeRate)
                .Where(b => b.AccountId == Account.Id
                            && b.PeriodId == period.Id
                            && (CurrencyId == null || b.CurrencyId == CurrencyId))
                .OrderBy(b => b.Id)
                .ToListAsync(ct);
            foreach (var balance in balances)
            {
                var rate = CurrencyId is null ? balance.ExchangeRate!.Rate : 1m;
                var cleared = await Db.GetClearedAmountAsync(SettlementTarget.Balance, balance.Id, _endDate, ct);
                AddLine(balance.Id, true, balance.EntryKind, balance.EntryDate, balance.Amount * rate, cleared * rate);
            }
        }

        // Entries that can be cleared, in the statement's period
        var entries = await Db.GetEntriesAsync(Account, start, _endDate, CurrencyId, ct);
        foreach (var line in entries.Entries)
        {
            var entry = line.Entry;
            if (entry.EntryKind is not (EntryKind.Invoice or EntryKind.Bill or EntryKind.Journal))
            {
                continue;
            }

            // A journal that increases what is owed (or decreases what is owed) is not part of the schedule
            if (entry.EntryKind == EntryKind.Journal
                && ((Account.AccountType == AccountType.Receivable && entry.Credited)
                    || (Account.AccountType == AccountType.Payable && !entry.Credited)))
            {
                continue;
            }

            var rate = CurrencyId is null
                ? (await Db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == entry.ExchangeRateId, ct)).Rate
                : 1m;
            var amount = await Db.GetAmountAsync(entry, ct);
            var cleared = await Db.GetClearedAmountAsync(SettlementTarget.Entry, entry.Id, _endDate, ct);
            AddLine(entry.Id, false, entry.EntryKind, entry.EntryDate, amount * rate, cleared * rate);
        }

        if (Entries.Count > 0)
        {
            AverageAge = Math.Round((decimal)TotalAge / Entries.Count, 0, MidpointRounding.AwayFromZero);
        }

        return new AccountScheduleResult(Entries.ToList(), OriginalAmount, AmountCleared, UnclearedAmount, TotalAge, AverageAge);
    }

    private void AddLine(long id, bool isBalance, EntryKind type, DateTime date, decimal original, decimal cleared)
    {
        var uncleared = original - cleared;
        if (uncleared <= 0)
        {
            return;
        }

        var age = (int)Math.Abs((_endDate - date).TotalDays);
        Entries.Add(new ScheduleLine(id, isBalance, Labels.EntryKind(Db.LedgerOptions, type), date, original, cleared, uncleared, age));

        OriginalAmount += original;
        AmountCleared += cleared;
        UnclearedAmount += uncleared;
        TotalAge += age;
    }
}
