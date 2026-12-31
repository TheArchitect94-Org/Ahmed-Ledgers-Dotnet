using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Reports;

/// <summary>One equity account's opening equity, movements and closing equity over a period, credit positive.</summary>
public sealed record EquityColumn(Account Account, decimal OpeningEquity, decimal Movements, decimal ClosingEquity);

/// <summary>The statement of changes in equity: a column per equity account, the net profit of the period and the totals.</summary>
public sealed record EquityStatementResult(IReadOnlyList<EquityColumn> Columns, decimal OpeningEquity, decimal Movements, decimal NetProfit,
    decimal ClosingEquity);

/// <summary>The changes in the equity of an entity over a period, one column per equity account.</summary>
public static class EquityStatement
{
    /// <summary>The equity accounts' columns and the period's net profit, which is added to the closing equity. Figures are credit positive.</summary>
    public static async Task<EquityStatementResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var sections = await db.SectionBalancesAsync(entity, db.LedgerOptions.StatementSections[Statements.Equity], start, end,
            fullBalance: true, ct);

        var columns = sections.Categories
            .SelectMany(c => c.Accounts)
            .OrderBy(line => line.Account.Id)
            .Select(line => new EquityColumn(line.Account, -line.OpeningBalance, line.BalanceMovement, -line.ClosingBalance))
            .ToList();

        var income = await new IncomeStatement(db, entity, start, end).GetSectionsAsync(ct);
        var netProfit = income.Results[Statements.NetProfit];

        return new EquityStatementResult(columns, columns.Sum(c => c.OpeningEquity), columns.Sum(c => c.Movements), netProfit,
            columns.Sum(c => c.ClosingEquity) + netProfit);
    }
}
