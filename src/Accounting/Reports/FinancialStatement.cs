using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// The part of the financial statements that they share: the entity, the debit and credit totals, and the closing
/// balance of each account type in each section. This is upstream's <c>FinancialStatement</c>.
/// </summary>
public abstract class FinancialStatement
{
    protected FinancialStatement(AccountingDbContext db, Entity entity)
    {
        db.RequireUserEntity(entity);
        Db = db;
        Entity = entity;
    }

    protected AccountingDbContext Db { get; }

    /// <summary>The indent width, in indents, of a result or total line in the text of a statement (upstream's <c>result_indents</c>).</summary>
    protected const int ResultIndents = 4;

    /// <summary>The entity the statement is for.</summary>
    public Entity Entity { get; }

    /// <summary>The sum of the positive closing balances of the statement's accounts.</summary>
    public decimal Debit { get; protected set; }

    /// <summary>The sum of the absolute values of the negative closing balances of the statement's accounts.</summary>
    public decimal Credit { get; protected set; }

    /// <summary>
    /// The key of an account type in the statement maps: its upper snake case name, for example <c>INVENTORY</c> or
    /// <c>NON_CURRENT_ASSET</c>. These are the keys upstream's account type constants have.
    /// </summary>
    public static string Key(AccountType type) => ModelConfiguration.ToUpperSnake(type.ToString());

    /// <summary>
    /// The reporting period of the statement's end date, found by <c>GetSectionsAsync</c>. It is null until the sections are
    /// loaded.
    /// </summary>
    public ReportingPeriod? ReportingPeriod { get; protected set; }

    /// <summary>
    /// Finds the reporting period that contains the date, without creating one. Upstream finds it when the statement is
    /// created; this is the first point at which the database can be read, so it is checked when the sections are loaded.
    /// </summary>
    /// <exception cref="MissingReportingPeriod">The entity has no reporting period for the year of the date.</exception>
    protected async Task LoadReportingPeriodAsync(DateTime date, CancellationToken ct)
    {
        var year = Periods.Year(date, Entity.YearStart);
        ReportingPeriod = await Db.Unscoped<ReportingPeriod>()
            .FirstOrDefaultAsync(p => p.EntityId == Entity.Id && p.CalendarYear == year, ct)
            ?? throw new MissingReportingPeriod(Entity.Name, year);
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

    /// <summary>
    /// Adds the closing balance of each account type of each section, the way upstream's <c>getSections</c> does. A type
    /// whose closing balance is zero is left out. The section maps must already have an entry for each section.
    /// </summary>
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
            foreach (var type in Db.AccountingOptions.StatementSections[section])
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

    /// <summary>The account types of a set of statement sections, in section order.</summary>
    protected static IEnumerable<AccountType> TypesOf(AccountingOptions options, params string[] sections) =>
        sections.SelectMany(section => options.StatementSections[section]);
}
