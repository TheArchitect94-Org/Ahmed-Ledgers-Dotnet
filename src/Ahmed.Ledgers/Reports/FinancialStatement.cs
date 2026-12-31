using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>The part of the financial statements that they share.</summary>
public abstract class FinancialStatement
{
    protected FinancialStatement(LedgerDbContext db, Entity entity)
    {
        db.RequireUserEntity(entity);
        Db = db;
        Entity = entity;
    }

    protected LedgerDbContext Db { get; }

    protected const int ResultIndents = 4;

    /// <summary>The entity the statement is for.</summary>
    public Entity Entity { get; }

    /// <summary>The sum of the positive closing balances of the statement's accounts.</summary>
    internal decimal Debit { get; set; }

    /// <summary>The sum of the absolute values of the negative closing balances of the statement's accounts.</summary>
    internal decimal Credit { get; set; }

    /// <summary>The key of an account type in the statement maps.</summary>
    public static string Key(AccountType type) => ModelConfiguration.ToUpperSnake(type.ToString());

    /// <summary>The period of the statement's end date, found by <c>GetSectionsAsync</c>.</summary>
    internal Period? Period { get; set; }

    /// <summary>Finds the period that contains the date, without creating one.</summary>
    protected async Task LoadPeriodAsync(DateTime date, CancellationToken ct)
    {
        var year = PeriodMath.Year(date, Entity.YearStart);
        Period = await Db.Unscoped<Period>()
            .FirstOrDefaultAsync(p => p.EntityId == Entity.Id && p.CalendarYear == year, ct)
            ?? throw new MissingPeriod(Entity.Name, year);
    }

    /// <summary>Adds a non-zero closing balance to the debit or credit total, by its sign.</summary>
    protected void AddToTotals(decimal balance)
    {
        if (balance < 0)
        {
            Credit += -balance;
        }
        else
        {
            Debit += balance;
        }
    }

    protected async Task AddSectionsAsync(
        IEnumerable<string> sections,
        DateTime startDate,
        DateTime endDate,
        bool fullBalance,
        IDictionary<string, Dictionary<string, decimal>> balances,
        IDictionary<string, Dictionary<string, IReadOnlyList<SectionCategory>>> accounts,
        IDictionary<string, decimal> totals,
        CancellationToken ct)
    {
        foreach (var section in sections)
        {
            foreach (var type in Db.LedgerOptions.StatementSections[section])
            {
                var sectionBalances = await Db.SectionBalancesAsync(Entity, [type], startDate, endDate, fullBalance, ct);
                var closing = sectionBalances.SectionClosingBalance;
                if (closing == 0)
                {
                    continue;
                }

                accounts[section][Key(type)] = sectionBalances.Categories;
                balances[section][Key(type)] = closing;
                totals[section] += closing;
                AddToTotals(closing);
            }
        }
    }

    /// <summary>A copy of a map of maps, as read-only maps.</summary>
    protected static IReadOnlyDictionary<string, IReadOnlyDictionary<string, T>> Snapshot<T>(
        IDictionary<string, Dictionary<string, T>> map) =>
        map.ToDictionary(pair => pair.Key, pair => (IReadOnlyDictionary<string, T>)new Dictionary<string, T>(pair.Value));

    /// <summary>The account types of a set of statement sections, in section order.</summary>
    protected static IEnumerable<AccountType> TypesOf(LedgerOptions options, params string[] sections) =>
        sections.SelectMany(section => options.StatementSections[section]);
}
