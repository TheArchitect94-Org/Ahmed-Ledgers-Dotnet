using Accounting.Data;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// The cash flow statement for a period, using the indirect method: operations, investment and financing cash flows, from
/// which the cash at the start and end of the period are found. This is the Laravel package's <c>CashFlowStatement</c>.
/// </summary>
public sealed class CashFlowStatement : FinancialStatement
{
    /// <summary>The sections whose movements feed operations, in the order the Laravel package sums them.</summary>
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

    /// <summary>
    /// Creates the statement for a period. Without a start date, the period starts with the reporting period containing the
    /// end date. Without an end date, it runs to now.
    /// </summary>
    public CashFlowStatement(AccountingDbContext db, Entity entity, DateTime? startDate = null, DateTime? endDate = null)
        : base(db, entity)
    {
        EndDate = endDate ?? DateTime.Now;
        StartDate = startDate ?? entity.PeriodStartFor(endDate ?? DateTime.Now);
    }

    public DateTime StartDate { get; }

    public DateTime EndDate { get; }

    /// <summary>The movement of each section, and the profit, cash flow net and cash balances.</summary>
    public Dictionary<string, decimal> Balances { get; } = [];

    /// <summary>Operations, investment and financing cash flows, and the cash at the end of the period and the cashbook balance.</summary>
    public Dictionary<string, decimal> Results { get; } = [];

    /// <summary>Loads the movements and works out the results. Each call starts afresh, so calling it again gives the same figures.</summary>
    public async Task GetSectionsAsync(CancellationToken ct = default)
    {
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
    }

    private async Task<decimal> MovementAsync(string section, CancellationToken ct) =>
        await MovementOfAsync(Db.AccountingOptions.StatementSections[section], ct);

    private async Task<decimal> MovementOfAsync(IEnumerable<AccountType> types, CancellationToken ct) =>
        (await Db.SectionBalancesAsync(Entity, types, StartDate, EndDate, fullBalance: true, ct)).SectionMovement;
}
