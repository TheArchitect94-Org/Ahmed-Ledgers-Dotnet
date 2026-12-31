using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;

namespace Ahmed.Ledgers.Reports;

/// <summary>An account's closing balance at the end of the current and the prior period, and the change between them.</summary>
public sealed record ComparativeTrialBalanceRow(Account Account, decimal CurrentClosing, decimal PriorClosing, decimal Change);

/// <summary>The debit and credit totals of the current, prior and change columns of a comparative trial balance.</summary>
public sealed record ComparativeTrialBalanceTotals(DebitCredit Current, DebitCredit Prior, DebitCredit Change);

/// <summary>The rows of a comparative trial balance and the totals of its columns.</summary>
public sealed record ComparativeTrialBalanceResult(IReadOnlyList<ComparativeTrialBalanceRow> Rows, ComparativeTrialBalanceTotals Totals);

/// <summary>Closing balances of the accounts of an entity at the ends of a current and a prior period, side by side.</summary>
public static class ComparativeTrialBalance
{
    /// <summary>The non-deleted accounts with a non-zero closing balance in either period, in account order. Balances are debit positive, and the change is current minus prior.</summary>
    public static async Task<ComparativeTrialBalanceResult> GetAsync(LedgerDbContext db, Entity entity, DateTime currentStart, DateTime currentEnd,
        DateTime priorStart, DateTime priorEnd, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var current = await ExtendedTrialBalance.ClosingLinesAsync(db, entity, currentStart, currentEnd, ct);
        var prior = await ExtendedTrialBalance.ClosingLinesAsync(db, entity, priorStart, priorEnd, ct);

        var rows = new List<ComparativeTrialBalanceRow>();
        foreach (var account in await ExtendedTrialBalance.AccountsAsync(db, entity, ct))
        {
            var currentClosing = current.TryGetValue(account.Id, out var now) ? now.ClosingBalance : 0m;
            var priorClosing = prior.TryGetValue(account.Id, out var before) ? before.ClosingBalance : 0m;
            if (currentClosing == 0 && priorClosing == 0)
            {
                continue;
            }

            rows.Add(new ComparativeTrialBalanceRow(account, currentClosing, priorClosing, currentClosing - priorClosing));
        }

        var totals = new ComparativeTrialBalanceTotals(
            ExtendedTrialBalance.SplitBySign(rows.Select(r => r.CurrentClosing)),
            ExtendedTrialBalance.SplitBySign(rows.Select(r => r.PriorClosing)),
            ExtendedTrialBalance.SplitBySign(rows.Select(r => r.Change)));

        return new ComparativeTrialBalanceResult(rows, totals);
    }
}
