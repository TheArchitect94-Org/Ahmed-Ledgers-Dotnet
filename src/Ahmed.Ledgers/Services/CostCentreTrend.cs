using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>A cost centre's results over each requested period, in the order of the periods.</summary>
public sealed record CostCentreTrendRow(CostCentre CostCentre, IReadOnlyList<CostCentreResult> Periods);

/// <summary>The results of each cost centre over consecutive periods, with a label for each period.</summary>
public sealed record CostCentreTrendResult(IReadOnlyList<string> PeriodLabels, IReadOnlyList<CostCentreTrendRow> Rows);

/// <summary>The results of each cost centre of an entity over several periods.</summary>
public static class CostCentreTrend
{
    /// <summary>Each cost centre's revenue, expense and result over each period, labelled by the month its period starts in (yyyy-MM).</summary>
    public static async Task<CostCentreTrendResult> GetAsync(LedgerDbContext db, Entity entity,
        IReadOnlyList<(DateTime Start, DateTime End)> periods, CancellationToken ct)
    {
        db.RequireUserEntity(entity);
        var labels = periods.Select(p => p.Start.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList();

        var byPeriod = new List<Dictionary<long, CostCentreResult>>();
        var order = new List<CostCentreResult>();
        foreach (var (start, end) in periods)
        {
            var results = await CostCentreReport.ResultAsync(db, entity, start, end, ct);
            if (order.Count == 0)
            {
                order.AddRange(results);
            }

            byPeriod.Add(results.ToDictionary(r => r.CostCentre.Id));
        }

        var rows = order
            .Select(first => new CostCentreTrendRow(first.CostCentre,
                byPeriod.Select(period => period[first.CostCentre.Id]).ToList()))
            .ToList();

        return new CostCentreTrendResult(labels, rows);
    }
}
