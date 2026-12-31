using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>An account of a chart, with its depth and its closing balances by currency. A group's balances are its descendants' sum.</summary>
public sealed record AccountNode(Account Account, int Depth, bool IsGroup, IReadOnlyDictionary<long, decimal> ClosingByCurrency);

/// <summary>Reads the tree of accounts of an entity.</summary>
public static class AccountTree
{
    /// <summary>Every non-deleted account of the entity, parents before children, with groups rolled up to the end date.</summary>
    public static async Task<IReadOnlyList<AccountNode>> ChartAsync(LedgerDbContext db, Entity entity, DateTime endDate, CancellationToken ct)
    {
        var order = await OrderAsync(db, entity, ct);

        var totals = new Dictionary<long, Dictionary<long, decimal>>();
        foreach (var (account, _, isGroup) in order)
        {
            totals[account.Id] = isGroup
                ? []
                : new Dictionary<long, decimal>(await AccountBalances.ClosingBalanceAsync(db, account, endDate, null, ct));
        }

        for (var i = order.Count - 1; i >= 0; i--)
        {
            var account = order[i].Account;
            if (account.ParentAccountId is not { } parentId || !totals.TryGetValue(parentId, out var parentTotals))
            {
                continue;
            }

            foreach (var (currencyId, amount) in totals[account.Id])
            {
                parentTotals[currencyId] = parentTotals.GetValueOrDefault(currencyId) + amount;
            }
        }

        return order
            .Select(item => new AccountNode(item.Account, item.Depth, item.IsGroup, totals[item.Account.Id]))
            .ToList();
    }

    /// <summary>The non-deleted accounts of the entity in tree order, parents before children, each with its depth and whether it has children.</summary>
    internal static async Task<IReadOnlyList<(Account Account, int Depth, bool IsGroup)>> OrderAsync(LedgerDbContext db, Entity entity,
        CancellationToken ct)
    {
        var accounts = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id && a.DeletedAt == null)
            .OrderBy(a => a.Code).ThenBy(a => a.Id)
            .ToListAsync(ct);

        var ids = accounts.Select(a => a.Id).ToHashSet();
        var childrenOf = accounts
            .Where(a => a.ParentAccountId is { } parentId && ids.Contains(parentId))
            .GroupBy(a => a.ParentAccountId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());
        var roots = accounts.Where(a => a.ParentAccountId is not { } parentId || !ids.Contains(parentId)).ToList();

        var order = new List<(Account Account, int Depth, bool IsGroup)>();
        var stack = new Stack<(Account Account, int Depth)>(roots.AsEnumerable().Reverse().Select(a => (a, 0)));
        while (stack.Count > 0)
        {
            var (account, depth) = stack.Pop();
            order.Add((account, depth, childrenOf.ContainsKey(account.Id)));
            if (childrenOf.TryGetValue(account.Id, out var children))
            {
                foreach (var child in children.AsEnumerable().Reverse())
                {
                    stack.Push((child, depth + 1));
                }
            }
        }

        return order;
    }

    /// <summary>The ids of every non-deleted descendant of an account, not including the account itself.</summary>
    public static async Task<IReadOnlyList<long>> DescendantIdsAsync(LedgerDbContext db, long accountId, CancellationToken ct)
    {
        var found = new List<long>();
        var seen = new HashSet<long> { accountId };
        var frontier = new List<long?> { accountId };
        while (frontier.Count > 0)
        {
            var children = await db.Unscoped<Account>()
                .Where(a => a.DeletedAt == null && frontier.Contains(a.ParentAccountId))
                .Select(a => a.Id)
                .ToListAsync(ct);

            frontier = [];
            foreach (var id in children.Where(seen.Add))
            {
                found.Add(id);
                frontier.Add(id);
            }
        }

        return found;
    }
}
