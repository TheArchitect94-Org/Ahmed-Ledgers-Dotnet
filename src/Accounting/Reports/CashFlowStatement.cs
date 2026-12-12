using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>The cash flow statement for a period.</summary>
public sealed record CashFlowStatementResult(
    Period? Period,
    IReadOnlyDictionary<string, decimal> Balances,
    IReadOnlyDictionary<string, decimal> Results);

/// <summary>The cash flow statement for a period, using the indirect method.</summary>
public sealed class CashFlowStatement : FinancialStatement
{
    private const int CashFlowResultIndents = 1;

    private static readonly string[] Sections =
    [
        Statements.Provisions,
        Statements.Receivables,
        Statements.Payables,
        Statements.Taxation,
        Statements.CurrentAssets,
        Statements.CurrentLiabilities,
        Statements.NonCurrentAssets,
        Statements.NonCurrentLiabilities,
        Statements.Equity,
    ];

    /// <summary>Creates the statement for a period.</summary>
    public CashFlowStatement(AccountingDbContext db, Entity entity, DateTime? startDate = null, DateTime? endDate = null)
        : base(db, entity)
    {
        EndDate = endDate ?? DateTime.Now;
        StartDate = startDate ?? entity.PeriodStartFor(endDate ?? DateTime.Now);
    }

    public DateTime StartDate { get; }

    public DateTime EndDate { get; }

    /// <summary>The movement of each section, and the profit, cash flow net and cash balances.</summary>
    internal Dictionary<string, decimal> Balances { get; } = [];

    /// <summary>Operations, investment and financing cash flows.</summary>
    internal Dictionary<string, decimal> Results { get; } = [];

    /// <summary>Loads the movements, works out the results and returns them.</summary>
    public async Task<CashFlowStatementResult> GetSectionsAsync(CancellationToken ct = default)
    {
        await LoadPeriodAsync(EndDate, ct);
        Balances.Clear();
        Results.Clear();

        foreach (var section in Sections)
        {
            Balances[section] = await MovementAsync(section, ct);
        }

        // Profit for the period
        var profit = await MovementOfAsync(IncomeStatement.AccountTypes(Db.AccountingOptions), ct);
        Balances[Statements.Profit] = profit;

        // Operations: profit, then the movements of the first six sections
        Results[Statements.OperationsCashFlow] = profit + Sections.Take(6).Sum(section => Balances[section]);

        // Investment: non current assets
        Results[Statements.InvestmentCashFlow] = Balances[Statements.NonCurrentAssets];

        // Financing: non current liabilities and equity
        Results[Statements.FinancingCashFlow] = Balances[Statements.NonCurrentLiabilities] + Balances[Statements.Equity];

        Balances[Statements.NetCashFlow] = Results[Statements.OperationsCashFlow]
                                           + Results[Statements.InvestmentCashFlow]
                                           + Results[Statements.FinancingCashFlow];

        var bank = await Db.SectionBalancesAsync(Entity, [AccountType.Bank], StartDate, EndDate, fullBalance: true, ct);
        Balances[Statements.StartCashBalance] = bank.SectionOpeningBalance;

        Results[Statements.EndCashBalance] = Balances[Statements.StartCashBalance] + Balances[Statements.NetCashFlow];
        Results[Statements.CashbookBalance] = bank.SectionClosingBalance;

        return new CashFlowStatementResult(Period, new Dictionary<string, decimal>(Balances), new Dictionary<string, decimal>(Results));
    }

    public string ToText()
    {
        var printer = new StatementPrinter(Db.AccountingOptions);
        printer.Title(Entity.Name, Statements.CashFlowStatement, StartDate, EndDate);

        printer.Heading(Statements.OperationsCashFlow);
        foreach (var key in new[]
                 {
                     Statements.Profit, Statements.Provisions, Statements.Receivables, Statements.Payables, Statements.Taxation,
                     Statements.CurrentAssets, Statements.CurrentLiabilities,
                 })
        {
            Line(printer, key);
        }

        printer.Result(Statements.OperationsCashFlow, Results, CashFlowResultIndents, totalPrefix: true);

        printer.Heading(Statements.InvestmentCashFlow);
        Line(printer, Statements.NonCurrentAssets);
        printer.Result(Statements.InvestmentCashFlow, Results, CashFlowResultIndents, totalPrefix: true);

        printer.Heading(Statements.FinancingCashFlow);
        Line(printer, Statements.NonCurrentLiabilities);
        Line(printer, Statements.Equity);
        printer.Result(Statements.FinancingCashFlow, Results, CashFlowResultIndents, totalPrefix: true);

        printer.Heading(Statements.NetCashFlow);
        Line(printer, Statements.StartCashBalance);
        Line(printer, Statements.NetCashFlow);
        printer.Result(Statements.EndCashBalance, Results, CashFlowResultIndents);
        printer.GrandTotalRule();

        printer.BlankLine();
        printer.Result(Statements.CashbookBalance, Results, CashFlowResultIndents);
        printer.GrandTotalRule();

        return printer.Text;
    }

    /// <summary>Writes the text of <see cref="ToText()"/> to the writer.</summary>
    public void ToText(TextWriter writer) => writer.Write(ToText());

    private void Line(StatementPrinter printer, string key) =>
        printer.Line(key, Balances.GetValueOrDefault(key), amountFactor: 1);

    private async Task<decimal> MovementAsync(string section, CancellationToken ct) =>
        await MovementOfAsync(Db.AccountingOptions.StatementSections[section], ct);

    private async Task<decimal> MovementOfAsync(IEnumerable<AccountType> types, CancellationToken ct) =>
        (await Db.SectionBalancesAsync(Entity, types, StartDate, EndDate, fullBalance: true, ct)).SectionMovement;
}
