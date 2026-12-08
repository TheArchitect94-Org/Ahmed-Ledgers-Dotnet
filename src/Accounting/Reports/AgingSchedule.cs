using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Reports;

/// <summary>An account of an aging schedule, with its uncleared amounts in each bracket.</summary>
public sealed record AgingAccount(Account Account, Dictionary<string, decimal> Balances);

/// <summary>
/// The aging of the receivable or payable accounts of an entity as at an end date: the uncleared amounts of each account
/// in brackets by the age of the transactions. This is the Laravel package's <c>AgingSchedule</c>.
/// </summary>
public sealed class AgingSchedule
{
    /// <summary>
    /// Creates the aging of the accounts of a type. Without an end date, it is as at now. A currency limits the schedules to
    /// that currency. The brackets are <see cref="AccountingOptions.AgingScheduleBrackets"/>.
    /// </summary>
    public AgingSchedule(AccountingDbContext db, Entity entity, AccountType accountType = AccountType.Receivable,
        DateTime? endDate = null, long? currencyId = null)
    {
        db.RequireUserEntity(entity);
        Db = db;
        Entity = entity;
        AccountType = accountType;
        EndDate = endDate ?? DateTime.Now;
        CurrencyId = currencyId;
        Brackets = db.AccountingOptions.AgingScheduleBrackets;
    }

    private AccountingDbContext Db { get; }

    /// <summary>The entity the schedule is for.</summary>
    public Entity Entity { get; }

    /// <summary>The account type whose accounts are aged.</summary>
    public AccountType AccountType { get; }

    /// <summary>The date the schedule is as at.</summary>
    public DateTime EndDate { get; }

    /// <summary>The currency the schedule is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The brackets, in order. The last has no limit.</summary>
    public IReadOnlyList<AgingBracket> Brackets { get; }

    /// <summary>The uncleared amount of all the accounts in each bracket, keyed by the bracket's label.</summary>
    public Dictionary<string, decimal> Balances { get; } = [];

    /// <summary>The accounts with an uncleared amount in any bracket, in account order.</summary>
    public List<AgingAccount> Accounts { get; } = [];

    /// <summary>Loads the aging. Each call starts afresh, so calling it again gives the same figures.</summary>
    public async Task GetSectionsAsync(CancellationToken ct = default)
    {
        Balances.Clear();
        Accounts.Clear();
        foreach (var bracket in Brackets)
        {
            Balances[bracket.Label] = 0m;
        }

        var accounts = await Db.Unscoped<Account>()
            .Where(a => a.EntityId == Entity.Id && a.AccountType == AccountType)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        foreach (var account in accounts)
        {
            var accountBalances = Brackets.ToDictionary(b => b.Label, _ => 0m);
            var schedule = new AccountSchedule(Db, account, CurrencyId, EndDate);
            await schedule.GetTransactionsAsync(ct);

            foreach (var line in schedule.Transactions.Where(l => l.UnclearedAmount > 0))
            {
                var bracket = BracketFor(line.Age).Label;
                Balances[bracket] += line.UnclearedAmount;
                accountBalances[bracket] += line.UnclearedAmount;
            }

            if (accountBalances.Values.Sum() > 0)
            {
                Accounts.Add(new AgingAccount(account, accountBalances));
            }
        }
    }

    /// <summary>
    /// The first bracket whose limit is more than the age (a transaction of exactly the limit's age is in the next one). A
    /// bracket without a limit is never matched, so ages beyond the last limit fall into the last bracket.
    /// </summary>
    private AgingBracket BracketFor(int age)
    {
        foreach (var bracket in Brackets)
        {
            if (bracket.Days is { } limit && age < limit)
            {
                return bracket;
            }
        }

        return Brackets[^1];
    }
}
