using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Models;
using Accounting.Services;

namespace Accounting.Support;

/// <summary>
/// A balance that versions before 7.0.0 attached to the reporting period of the year it was entered in, when it belongs to the
/// period of the year before. <see cref="From"/> is the period it is attached to, and <see cref="To"/> the period it belongs to,
/// when that exists. <see cref="Blocked"/> says why it must not be moved (see <see cref="MisattachedBalances"/>), or is null.
/// </summary>
public sealed record MisattachedBalance(Balance Balance, ReportingPeriod From, ReportingPeriod? To, string? Blocked);

/// <summary>
/// Finds and moves balances that versions before 7.0.0 attached to the wrong reporting period. A balance entered in the
/// months before the year start, in the period of the year it was entered, is moved to the period of the year before. Nothing
/// is moved from a closed period, or to one that does not exist. This is upstream's <c>MisattachedBalances</c>.
/// </summary>
public static class MisattachedBalances
{
    /// <summary>The reason a finding is blocked when its period, or the period it would move to, is closed.</summary>
    public const string ClosedPeriod = "Reporting Period is closed";

    /// <summary>The reason a finding is blocked when the period it would move to does not exist.</summary>
    public const string MissingPeriod = "Reporting Period does not exist";

    /// <summary>
    /// The misattached balances of the entity, or of every entity when none is given. An entity whose financial year starts in
    /// January has none.
    /// </summary>
    public static async Task<List<MisattachedBalance>> FindAsync(this AccountingDbContext db, Entity? entity = null, CancellationToken ct = default)
    {
        var entities = entity is null
            ? await db.Unscoped<Entity>().OrderBy(e => e.Id).ToListAsync(ct)
            : [entity];

        var findings = new List<MisattachedBalance>();
        foreach (var each in entities)
        {
            findings.AddRange(await FindForEntityAsync(db, each, ct));
        }

        return findings;
    }

    /// <summary>
    /// Moves the findings that are not blocked to the period they belong to. A transaction number that was generated for the
    /// period it was attached to is regenerated for the period it belongs to; a number given by hand is kept.
    /// </summary>
    /// <returns>The number of balances moved.</returns>
    public static async Task<int> RepairAsync(this AccountingDbContext db, IEnumerable<MisattachedBalance> findings, CancellationToken ct = default)
    {
        var repairable = findings.Where(f => f.Blocked is null).ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        foreach (var finding in repairable)
        {
            var balance = finding.Balance;
            var code = balance.Currency!.CurrencyCode;
            var generatedFrom = $"{balance.AccountId}{code}{finding.From.CalendarYear}";
            var transactionNo = balance.TransactionNo == generatedFrom
                ? $"{balance.AccountId}{code}{finding.To!.CalendarYear}"
                : balance.TransactionNo;

            await db.Unscoped<Balance>()
                .Where(b => b.Id == balance.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(b => b.ReportingPeriodId, finding.To!.Id)
                    .SetProperty(b => b.TransactionNo, transactionNo), ct);
        }

        await transaction.CommitAsync(ct);
        return repairable.Count;
    }

    private static async Task<List<MisattachedBalance>> FindForEntityAsync(AccountingDbContext db, Entity entity, CancellationToken ct)
    {
        if (entity.YearStart == 1)
        {
            return [];
        }

        // Read without tracking: a balance this context tracked would come back with its values as they were in memory
        var periods = await db.Unscoped<ReportingPeriod>()
            .AsNoTracking()
            .Where(p => p.EntityId == entity.Id)
            .ToDictionaryAsync(p => p.Id, ct);

        var balances = await db.Unscoped<Balance>()
            .AsNoTracking()
            .Include(b => b.Currency)
            .Include(b => b.ExchangeRate)
            .Where(b => b.EntityId == entity.Id)
            .OrderBy(b => b.Id)
            .ToListAsync(ct);

        var findings = new List<MisattachedBalance>();
        foreach (var balance in balances)
        {
            if (!periods.TryGetValue(balance.ReportingPeriodId, out var from)
                || balance.CreatedAt.Month >= entity.YearStart
                || from.CalendarYear != balance.CreatedAt.Year)
            {
                continue;
            }

            var to = periods.Values.OrderBy(p => p.Id).FirstOrDefault(p => p.CalendarYear == from.CalendarYear - 1);
            findings.Add(new MisattachedBalance(balance, from, to, Blocked(from, to)));
        }

        return findings;
    }

    private static string? Blocked(ReportingPeriod from, ReportingPeriod? to)
    {
        if (to is null)
        {
            return MissingPeriod;
        }

        return from.Status == PeriodStatus.Closed || to.Status == PeriodStatus.Closed ? ClosedPeriod : null;
    }
}
