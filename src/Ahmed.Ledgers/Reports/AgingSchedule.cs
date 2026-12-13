using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Reports;

/// <summary>An account of an aging schedule, with its uncleared amounts in each bracket.</summary>
public sealed record AgingAccount(Account Account, IReadOnlyDictionary<string, decimal> Balances);

/// <summary>The result of an aging schedule: the uncleared amount in each bracket and the accounts with an amount.</summary>
public sealed record AgingScheduleResult(IReadOnlyDictionary<string, decimal> Balances, IReadOnlyList<AgingAccount> Accounts);

/// <summary>The aging of the receivable or payable accounts of an entity as at an end date.</summary>
public sealed class AgingSchedule
{
    /// <summary>Creates the aging of the accounts of a type.</summary>
    public AgingSchedule(LedgerDbContext db, Entity entity, AccountType accountType = AccountType.Receivable,
        DateTime? endDate = null, long? currencyId = null)
    {
        db.RequireUserEntity(entity);
        Db = db;
        Entity = entity;
        AccountType = accountType;
        EndDate = endDate ?? DateTime.Now;
        CurrencyId = currencyId;
        Brackets = db.LedgerOptions.AgingScheduleBrackets;
    }

    private LedgerDbContext Db { get; }

    /// <summary>The entity the schedule is for.</summary>
    public Entity Entity { get; }

    /// <summary>The account type whose accounts are aged.</summary>
    public AccountType AccountType { get; }

    /// <summary>The date the schedule is as at.</summary>
    public DateTime EndDate { get; }

    /// <summary>The currency the schedule is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The brackets, in order.</summary>
    public IReadOnlyList<AgingBracket> Brackets { get; }

    /// <summary>The uncleared amount of all the accounts in each bracket, keyed by the bracket's label.</summary>
    internal Dictionary<string, decimal> Balances { get; } = [];

    /// <summary>The accounts with an uncleared amount in any bracket, in account order.</summary>
    internal List<AgingAccount> Accounts { get; } = [];

    /// <summary>Loads the aging and returns it.</summary>
    public async Task<AgingScheduleResult> GetSectionsAsync(CancellationToken ct = default)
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
            await schedule.GetEntriesAsync(ct);

            foreach (var line in schedule.Entries.Where(l => l.UnclearedAmount > 0))
            {
                var bracket = BracketFor(Brackets, line.Age).Label;
                Balances[bracket] += line.UnclearedAmount;
                accountBalances[bracket] += line.UnclearedAmount;
            }

            if (accountBalances.Values.Sum() > 0)
            {
                Accounts.Add(new AgingAccount(account, accountBalances));
            }
        }

        return new AgingScheduleResult(new Dictionary<string, decimal>(Balances), Accounts.ToList());
    }

    /// <summary>The first bracket whose limit is above the age, or the last bracket when none is.</summary>
    internal static AgingBracket BracketFor(IReadOnlyList<AgingBracket> brackets, int age)
    {
        foreach (var bracket in brackets)
        {
            if (bracket.Days is { } limit && age < limit)
            {
                return bracket;
            }
        }

        return brackets[^1];
    }
}
