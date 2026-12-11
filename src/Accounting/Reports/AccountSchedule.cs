using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// One receivable or payable line of an account schedule: a balance or a transaction that is not fully cleared at the end
/// date, with its original amount, the amount cleared by that date and the uncleared amount, all in the schedule's currency.
/// </summary>
/// <param name="Id">The id of the balance or transaction.</param>
/// <param name="IsBalance">Whether the line is an opening balance rather than a transaction.</param>
/// <param name="TransactionType">The name of the transaction type, for example <c>Client Invoice</c>.</param>
/// <param name="TransactionDate">The date of the balance or transaction.</param>
/// <param name="OriginalAmount">The amount of the balance or transaction, in the schedule's currency.</param>
/// <param name="AmountCleared">The amount cleared by the end date, in the schedule's currency.</param>
/// <param name="UnclearedAmount">The amount not cleared by the end date: the original amount less the cleared amount.</param>
/// <param name="Age">Whole days from the transaction date to the end date, truncated.</param>
public sealed record ScheduleLine(
    long Id,
    bool IsBalance,
    string TransactionType,
    DateTime TransactionDate,
    decimal OriginalAmount,
    decimal AmountCleared,
    decimal UnclearedAmount,
    int Age);

/// <summary>
/// The schedule of a receivable or payable account as at an end date: each opening balance and transaction that is not
/// fully cleared, with the totals and the average age of the uncleared lines. This is upstream's <c>AccountSchedule</c>.
/// </summary>
public sealed class AccountSchedule
{
    private readonly DateTime _endDate;

    /// <summary>
    /// Creates the schedule of a receivable or payable account. Without an end date, it is as at now. A currency limits the
    /// schedule to that currency.
    /// </summary>
    /// <exception cref="MissingAccount">No account is given.</exception>
    /// <exception cref="InvalidAccountType">The account is not a receivable or a payable.</exception>
    public AccountSchedule(AccountingDbContext db, Account? account, long? currencyId = null, DateTime? endDate = null)
    {
        Db = db;
        Account = account ?? throw new MissingAccount("Account Schedule");
        if (account.AccountType is not (AccountType.Receivable or AccountType.Payable))
        {
            var labels = new[] { AccountType.Receivable, AccountType.Payable }.Select(t => Labels.AccountType(db.AccountingOptions, t));
            throw new InvalidAccountType("Schedule", labels);
        }

        CurrencyId = currencyId;
        _endDate = endDate ?? DateTime.Now;
    }

    private AccountingDbContext Db { get; }

    /// <summary>The receivable or payable account the schedule is for.</summary>
    public Account Account { get; }

    /// <summary>The currency the schedule is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The end date the schedule is as at.</summary>
    public DateTime EndDate => _endDate;

    /// <summary>The uncleared opening balances and transactions, balances first.</summary>
    public List<ScheduleLine> Transactions { get; } = [];

    /// <summary>The sum of the original amounts of the lines.</summary>
    public decimal OriginalAmount { get; private set; }

    /// <summary>The sum of the amounts cleared by the end date.</summary>
    public decimal AmountCleared { get; private set; }

    /// <summary>The sum of the uncleared amounts.</summary>
    public decimal UnclearedAmount { get; private set; }

    /// <summary>The sum of the ages of the lines, in days.</summary>
    public int TotalAge { get; private set; }

    /// <summary>The average age of the lines in whole days, rounded half away from zero. Zero when there are no lines.</summary>
    public decimal AverageAge { get; private set; }

    /// <summary>
    /// Loads the schedule. Each call starts afresh, so calling it again gives the same figures. A balance or transaction is
    /// a line only while its uncleared amount is above zero.
    /// </summary>
    public async Task GetTransactionsAsync(CancellationToken ct = default)
    {
        Transactions.Clear();
        OriginalAmount = 0m;
        AmountCleared = 0m;
        UnclearedAmount = 0m;
        TotalAge = 0;
        AverageAge = 0m;

        var entity = await Db.RequireEntityAsync(Account.EntityId, ct);
        var start = entity.PeriodStartFor(_endDate);

        // Opening balances of the period the end date is in
        var label = Periods.Year(_endDate, entity.YearStart);
        var period = await Db.Unscoped<ReportingPeriod>()
            .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == label, ct);
        if (period is not null)
        {
            var balances = await Db.Unscoped<Balance>()
                .Include(b => b.ExchangeRate)
                .Where(b => b.AccountId == Account.Id
                            && b.ReportingPeriodId == period.Id
                            && (CurrencyId == null || b.CurrencyId == CurrencyId))
                .OrderBy(b => b.Id)
                .ToListAsync(ct);
            foreach (var balance in balances)
            {
                var rate = CurrencyId is null ? balance.ExchangeRate!.Rate : 1m;
                var cleared = await Db.GetClearedAmountAsync(ClearableType.Balance, balance.Id, _endDate, ct);
                AddLine(balance.Id, true, balance.TransactionType, balance.TransactionDate, balance.Amount * rate, cleared * rate);
            }
        }

        // Transactions that can be cleared, in the statement's period
        var transactions = await Db.GetTransactionsAsync(Account, start, _endDate, CurrencyId, ct);
        foreach (var line in transactions.Transactions)
        {
            var transaction = line.Transaction;
            if (transaction.TransactionType is not (TransactionType.IN or TransactionType.BL or TransactionType.JN))
            {
                continue;
            }

            // A journal that increases what is owed (or decreases what is owed) is not part of the schedule
            if (transaction.TransactionType == TransactionType.JN
                && ((Account.AccountType == AccountType.Receivable && transaction.Credited)
                    || (Account.AccountType == AccountType.Payable && !transaction.Credited)))
            {
                continue;
            }

            var rate = CurrencyId is null
                ? (await Db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == transaction.ExchangeRateId, ct)).Rate
                : 1m;
            var amount = await Db.GetAmountAsync(transaction, ct);
            var cleared = await Db.GetClearedAmountAsync(ClearableType.Transaction, transaction.Id, _endDate, ct);
            AddLine(transaction.Id, false, transaction.TransactionType, transaction.TransactionDate, amount * rate, cleared * rate);
        }

        if (Transactions.Count > 0)
        {
            AverageAge = Math.Round((decimal)TotalAge / Transactions.Count, 0, MidpointRounding.AwayFromZero);
        }
    }

    private void AddLine(long id, bool isBalance, TransactionType type, DateTime date, decimal original, decimal cleared)
    {
        var uncleared = original - cleared;
        if (uncleared <= 0)
        {
            return;
        }

        var age = (int)Math.Abs((_endDate - date).TotalDays);
        Transactions.Add(new ScheduleLine(id, isBalance, Labels.TransactionType(Db.AccountingOptions, type), date, original, cleared, uncleared, age));

        OriginalAmount += original;
        AmountCleared += cleared;
        UnclearedAmount += uncleared;
        TotalAge += age;
    }
}
