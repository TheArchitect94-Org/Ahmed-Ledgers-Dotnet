using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// The income statement for a period: operating and non operating revenues and expenses, with gross profit, total
/// revenue and net profit. This is upstream's <c>IncomeStatement</c>.
/// </summary>
public sealed class IncomeStatement : FinancialStatement
{
    private static readonly string[] Sections =
    [
        Statements.OperatingRevenues,
        Statements.NonOperatingRevenues,
        Statements.OperatingExpenses,
        Statements.NonOperatingExpenses,
    ];

    /// <summary>
    /// Creates the statement for a period. Without a start date, the period starts with the reporting period containing the
    /// end date. Without an end date, the statement is for the current reporting period.
    /// </summary>
    public IncomeStatement(AccountingDbContext db, Entity entity, DateTime? startDate = null, DateTime? endDate = null)
        : base(db, entity)
    {
        EndDate = endDate ?? entity.PeriodEndFor(DateTime.Now);
        StartDate = startDate ?? entity.PeriodStartFor(endDate ?? DateTime.Now);
    }

    public DateTime StartDate { get; }

    public DateTime EndDate { get; }

    /// <summary>Movement of each account type in each revenue and expense section, keyed by section then account type.</summary>
    public Dictionary<string, Dictionary<string, decimal>> Balances { get; } = [];

    /// <summary>The accounts of each account type in each section, grouped by category.</summary>
    public Dictionary<string, Dictionary<string, IReadOnlyList<SectionCategory>>> Accounts { get; } = [];

    /// <summary>The total of each section.</summary>
    public Dictionary<string, decimal> Totals { get; } = [];

    /// <summary>Gross profit, total revenue and net profit.</summary>
    public Dictionary<string, decimal> Results { get; } = [];

    /// <summary>
    /// Loads the balances of the statement's sections, and works out its results. Each call starts from empty maps, so calling
    /// it again gives the same figures. (upstream accumulates the totals on each call.)
    /// </summary>
    public async Task GetSectionsAsync(CancellationToken ct = default)
    {
        await LoadReportingPeriodAsync(EndDate, ct);
        Debit = 0m;
        Credit = 0m;
        Balances.Clear();
        Accounts.Clear();
        Totals.Clear();
        Results.Clear();
        foreach (var section in Sections)
        {
            Balances[section] = [];
            Accounts[section] = [];
            Totals[section] = 0m;
        }

        Results[Statements.GrossProfit] = 0m;
        Results[Statements.TotalRevenue] = 0m;
        Results[Statements.NetProfit] = 0m;

        // Income statement movements are shown without the opening balance
        await AddSectionsAsync(Sections, StartDate, EndDate, fullBalance: false, Balances, Accounts, Totals, ct);

        Results[Statements.GrossProfit] = (Totals[Statements.OperatingRevenues] + Totals[Statements.OperatingExpenses]) * -1;
        Results[Statements.TotalRevenue] = Results[Statements.GrossProfit] + Totals[Statements.NonOperatingRevenues] * -1;
        Results[Statements.NetProfit] = Results[Statements.TotalRevenue] - Totals[Statements.NonOperatingExpenses];
    }

    /// <summary>
    /// The income statement as text, laid out as upstream's <c>toString</c> prints it. Revenues are negated for display.
    /// Lines end with "\n", not the platform's line ending (upstream prints PHP_EOL). Call <see cref="GetSectionsAsync"/> first.
    /// </summary>
    public string ToText()
    {
        var printer = new StatementPrinter(Db.AccountingOptions);
        printer.Title(Entity.Name, Statements.IncomeStatement, StartDate, EndDate);

        printer.Section(Statements.OperatingRevenues, Balances, -1);
        printer.Section(Statements.OperatingExpenses, Balances, 1);
        printer.Result(Statements.GrossProfit, Results, ResultIndents);

        printer.Section(Statements.NonOperatingRevenues, Balances, -1);
        printer.Result(Statements.TotalRevenue, Results, ResultIndents);

        printer.Section(Statements.NonOperatingExpenses, Balances, 1);
        printer.Total(Statements.NonOperatingExpenses, Totals, 1, indentFactor: 1);

        printer.Result(Statements.NetProfit, Results, ResultIndents);
        printer.GrandTotalRule();

        return printer.Text;
    }

    /// <summary>Writes the text of <see cref="ToText()"/> to the writer.</summary>
    public void ToText(TextWriter writer) => writer.Write(ToText());

    /// <summary>The account types of the income statement: the account types of all its revenue and expense sections.</summary>
    public static IEnumerable<AccountType> AccountTypes(AccountingOptions options) => TypesOf(options, Sections);

    /// <summary>
    /// The results of a calendar month of an entity's ledgers, keyed by the section and result names. Revenues are shown
    /// as positive numbers, and expenses as they are posted.
    /// </summary>
    public static async Task<Dictionary<string, decimal>> GetResultsAsync(AccountingDbContext db, Entity entity, int month, int year,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var start = new DateTime(year, month, 1);
        var end = start.AddMonths(1).AddDays(-1);
        var options = db.AccountingOptions;

        var revenues = await BalanceOfAsync(db, entity, TypesOf(options, Statements.OperatingRevenues), start, end, ct);
        var otherRevenues = await BalanceOfAsync(db, entity, TypesOf(options, Statements.NonOperatingRevenues), start, end, ct);
        var cogs = await BalanceOfAsync(db, entity, TypesOf(options, Statements.OperatingExpenses), start, end, ct);
        var expenses = await BalanceOfAsync(db, entity, TypesOf(options, Statements.NonOperatingExpenses), start, end, ct);

        return new Dictionary<string, decimal>
        {
            [Statements.OperatingRevenues] = revenues * -1,
            [Statements.NonOperatingRevenues] = otherRevenues * -1,
            [Statements.OperatingExpenses] = cogs,
            [Statements.GrossProfit] = (revenues + cogs) * -1,
            [Statements.NonOperatingExpenses] = expenses,
            [Statements.NetProfit] = (revenues + otherRevenues + cogs + expenses) * -1,
        };
    }

    /// <summary>The debits less the credits posted to the accounts of the given types in a date range, both days included.</summary>
    private static async Task<decimal> BalanceOfAsync(AccountingDbContext db, Entity entity, IEnumerable<AccountType> types,
        DateTime start, DateTime end, CancellationToken ct)
    {
        var typeArray = types.ToArray();
        var last = Periods.EndOfDay(end);

        var totals = await db.Unscoped<Ledger>()
            .Where(l => l.PostAccount!.EntityId == entity.Id
                        && typeArray.Contains(l.PostAccount!.AccountType)
                        && l.PostingDate >= start && l.PostingDate <= last)
            .GroupBy(l => l.EntryType)
            .Select(g => new { Type = g.Key, Amount = g.Sum(l => l.Amount) })
            .ToListAsync(ct);

        return totals.Sum(t => t.Type == EntryType.Debit ? t.Amount : -t.Amount);
    }
}
