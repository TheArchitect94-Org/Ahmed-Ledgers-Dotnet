using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Reports;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Services;

/// <summary>The headline figures of one entity for a period, in the entity's own currency. Balances are debit positive, so payables are normally negative.</summary>
public sealed record EntitySummaryResult(
    Entity Entity,
    string CurrencyCode,
    decimal Cash,
    decimal Receivables,
    decimal Payables,
    decimal Revenue,
    decimal Expense,
    decimal NetProfit,
    decimal Equity,
    decimal OpenItemsOutstanding);

/// <summary>Summarises the figures of one entity, taken from its own statements and balances.</summary>
public static class EntitySummary
{
    /// <summary>The entity's cash, receivables, payables, revenue, expense, net profit and equity, with its outstanding receivables.</summary>
    public static async Task<EntitySummaryResult> GetAsync(LedgerDbContext db, Entity entity, DateTime start, DateTime end, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var currencyId = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        var currencyCode = await db.Unscoped<Currency>().Where(c => c.Id == currencyId).Select(c => c.CurrencyCode).SingleAsync(ct);

        var cash = (await db.SectionBalancesAsync(entity, [AccountType.Bank], endDate: end, fullBalance: true, ct: ct)).SectionClosingBalance;
        var receivables = (await db.SectionBalancesAsync(entity, [AccountType.Receivable], endDate: end, fullBalance: true, ct: ct)).SectionClosingBalance;
        var payables = (await db.SectionBalancesAsync(entity, [AccountType.Payable], endDate: end, fullBalance: true, ct: ct)).SectionClosingBalance;

        var income = await new IncomeStatement(db, entity, start, end).GetSectionsAsync(ct);
        var revenue = -(income.Totals[Statements.OperatingRevenues] + income.Totals[Statements.NonOperatingRevenues]);
        var expense = income.Totals[Statements.OperatingExpenses] + income.Totals[Statements.NonOperatingExpenses];
        var netProfit = income.Results[Statements.NetProfit];

        var balanceSheet = await new BalanceSheet(db, entity, end).GetSectionsAsync(ct);
        var equity = balanceSheet.Results[Statements.TotalEquity];

        var openItems = await OpenItems.GetAsync(db, entity, end, AccountType.Receivable, ct);

        return new EntitySummaryResult(entity, currencyCode, cash, receivables, payables, revenue, expense, netProfit, equity,
            openItems.Totals.Outstanding);
    }
}
