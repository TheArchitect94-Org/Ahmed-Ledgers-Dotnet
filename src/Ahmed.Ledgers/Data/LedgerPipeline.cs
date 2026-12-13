using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;
using Ahmed.Ledgers.Entries;
using Ahmed.Ledgers.Data.Rules;

namespace Ahmed.Ledgers.Data;

/// <summary>The save pipeline.</summary>
public static class LedgerPipeline
{
    private static readonly ISaveRule[] SaveRules =
    [
        new StampRule(),
        new SoftDeleteRule(),
        new RecyclingRule(),
        new EntityRule(),
        new RateRule(),
        new AccountRule(),
        new CostCentreRule(),
        new PartyRule(),
        new TaxRule(),
        new PeriodRateRule(),
        new BalanceRule(),
        new DocumentRule(),
        new EntryRule(),
        new LineRule(),
        new SettlementRule(),
    ];

    internal static async Task PrepareAsync(LedgerDbContext db, CancellationToken ct)
    {
        var handled = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var pass = 0; ; pass++)
        {
            db.ChangeTracker.DetectChanges();
            var pending = db.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                            || (e.State == EntityState.Unchanged && e.Entity is Entry { StagedLines.Count: > 0 }))
                .Where(e => !handled.Contains(e.Entity))
                .OrderBy(e => Rank(e.Entity))
                .ThenBy(e => TreeDepth(e.Entity))
                .ToList();

            if (pending.Count == 0)
            {
                return;
            }

            foreach (var tracked in pending)
            {
                handled.Add(tracked.Entity);
                await ProcessAsync(db, tracked, ct);
            }

            if (pass > 1000)
            {
                throw new InvalidOperationException("The save pipeline did not settle after 1000 passes.");
            }
        }
    }

    private static int Rank(object entity) => entity switch
    {
        Entity => 0,
        Currency => 1,
        ExchangeRate => 2,
        Category => 3,
        Account => 4,
        CostCentre => 4,
        Party => 4,
        Tax => 5,
        SourceDocument => 5,
        Period => 6,
        PeriodRate => 7,
        Balance => 8,
        Entry => 9,
        EntryLine => 10,
        AppliedTax => 11,
        EntryDocument => 11,
        Settlement => 12,
        Posting => 13,
        Translation => 14,
        Tombstone => 15,
        _ => 16,
    };

    // A parent sits above its children, so it is processed first and its final Type and Currency are known.
    private static int TreeDepth(object entity)
    {
        switch (entity)
        {
            case Account account:
                return DepthOf(account.ParentAccount, p => p.ParentAccount, account);
            case CostCentre costCentre:
                return DepthOf(costCentre.ParentCostCentre, p => p.ParentCostCentre, costCentre);
            default:
                return 0;
        }
    }

    private static int DepthOf<T>(T? parent, Func<T, T?> up, T self) where T : class
    {
        var depth = 0;
        var visited = new HashSet<T>(ReferenceEqualityComparer.Instance) { self };
        for (var current = parent; current is not null && visited.Add(current); current = up(current))
        {
            depth++;
        }

        return depth;
    }

    private static async Task ProcessAsync(LedgerDbContext db, EntityEntry tracked, CancellationToken ct)
    {
        var now = PeriodMath.ToSecond(DateTime.Now);

        foreach (var rule in SaveRules.Where(r => r.Applies(tracked)).ToList())
        {
            await rule.ApplyAsync(db, tracked, now, ct);
        }
    }

    public static async Task<string> EntryNumberAsync(LedgerDbContext db, EntryKind type, DateTime date,
        Entity? entity = null, CancellationToken ct = default)
    {
        var owner = await db.RequireEntityAsync(db.ResolveEntityId(entity?.Id ?? 0), ct);
        var period = await db.GetPeriodAsync(date, owner, ct);
        return await EntryRule.NextEntryNumberAsync(db, type, date, period, owner, null, ct);
    }
}
