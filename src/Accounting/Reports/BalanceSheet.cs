using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// The balance sheet as at a date: assets, liabilities, equity and reconciliation, with net assets and total equity. Net
/// profit of the period is shown in equity. This is upstream's <c>BalanceSheet</c>.
/// </summary>
public sealed class BalanceSheet : FinancialStatement
{
    private static readonly string[] Sections =
    [
        Statements.Assets,
        Statements.Liabilities,
        Statements.Equity,
        Statements.Reconciliation,
    ];

    /// <summary>Creates the balance sheet as at the end date. Without one, it is as at the end of the current reporting period.</summary>
    public BalanceSheet(AccountingDbContext db, Entity entity, DateTime? endDate = null) : base(db, entity)
    {
        EndDate = endDate ?? entity.PeriodEndFor(DateTime.Now);
        StartDate = entity.PeriodStartFor(endDate ?? DateTime.Now);
    }

    public DateTime StartDate { get; }

    public DateTime EndDate { get; }

    /// <summary>Closing balance of each account type in each section, keyed by section then account type.</summary>
    public Dictionary<string, Dictionary<string, decimal>> Balances { get; } = [];

    /// <summary>The accounts of each account type in each section, grouped by category.</summary>
    public Dictionary<string, Dictionary<string, IReadOnlyList<SectionCategory>>> Accounts { get; } = [];

    /// <summary>The total of each section.</summary>
    public Dictionary<string, decimal> Totals { get; } = [];

    /// <summary>Net assets and total equity.</summary>
    public Dictionary<string, decimal> Results { get; } = [];

    /// <summary>
    /// Loads the closing balances of the sections and works out the results. Each call starts from empty maps, so calling
    /// it again gives the same figures.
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

        Results[Statements.NetAssets] = 0m;
        Results[Statements.TotalEquity] = 0m;

        await AddSectionsAsync(Sections, StartDate, EndDate, fullBalance: true, Balances, Accounts, Totals, ct);

        Results[Statements.NetAssets] = Totals[Statements.Assets] + (Totals[Statements.Liabilities] + Totals[Statements.Reconciliation]);

        // Net profit of the period is closed into equity. It is one line, with no accounts underneath it.
        var netProfit = (await Db.SectionBalancesAsync(Entity, IncomeStatement.AccountTypes(Db.AccountingOptions), StartDate, EndDate,
            fullBalance: true, ct)).SectionClosingBalance;

        Balances[Statements.Equity][Statements.NetProfit] = netProfit;
        Accounts[Statements.Equity][Statements.NetProfit] =
        [
            new SectionCategory { Name = Db.AccountingOptions.StatementNames[Statements.NetProfit], Id = 0, Total = netProfit },
        ];

        Results[Statements.TotalEquity] = (Totals[Statements.Equity] + netProfit) * -1;
    }

    /// <summary>
    /// The balance sheet as text, laid out as upstream's <c>toString</c> prints it. Liabilities and equity are negated for display.
    /// Lines end with "\n", not the platform's line ending (upstream prints PHP_EOL). Call <see cref="GetSectionsAsync"/> first.
    /// </summary>
    public string ToText()
    {
        var printer = new StatementPrinter(Db.AccountingOptions);
        printer.Title(Entity.Name, Statements.BalanceSheet, StartDate, EndDate);

        printer.Section(Statements.Assets, Balances, 1);
        printer.Total(Statements.Assets, Totals, 1, ResultIndents);

        printer.Section(Statements.Liabilities, Balances, -1);
        printer.Total(Statements.Liabilities, Totals, -1, ResultIndents);

        printer.Section(Statements.Reconciliation, Balances, 1);
        printer.Total(Statements.Reconciliation, Totals, 1, ResultIndents);

        printer.Result(Statements.NetAssets, Results, ResultIndents);
        printer.GrandTotalRule();

        printer.Section(Statements.Equity, Balances, -1);
        printer.Result(Statements.TotalEquity, Results, ResultIndents);
        printer.GrandTotalRule();

        return printer.Text;
    }

    /// <summary>Writes the text of <see cref="ToText()"/> to the writer.</summary>
    public void ToText(TextWriter writer) => writer.Write(ToText());

    /// <summary>The account types of the balance sheet: the account types of its assets, liabilities, equity and reconciliation.</summary>
    public static IEnumerable<AccountType> AccountTypes(AccountingOptions options) => TypesOf(options, Sections);
}
