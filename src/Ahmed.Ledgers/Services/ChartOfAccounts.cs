using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Services;

/// <summary>An account of the chart of accounts, with its code and name, type, category, depth in the tree, whether it is a group, and its currency code.</summary>
public sealed record ChartOfAccountsRow(string Code, string Name, AccountType AccountType, string? CategoryName, int Depth, bool IsGroup,
    string CurrencyCode);

/// <summary>The chart of accounts of an entity, without balances.</summary>
public static class ChartOfAccounts
{
    /// <summary>The non-deleted accounts of the entity in tree order, parents before children, each with its depth.</summary>
    public static async Task<IReadOnlyList<ChartOfAccountsRow>> GetAsync(LedgerDbContext db, Entity entity, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var order = await AccountTree.OrderAsync(db, entity, ct);
        var categories = await db.Unscoped<Category>()
            .Where(c => c.EntityId == entity.Id)
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var currencies = await db.Unscoped<Currency>()
            .Where(c => c.EntityId == entity.Id)
            .ToDictionaryAsync(c => c.Id, c => c.CurrencyCode, ct);

        return order
            .Select(item => new ChartOfAccountsRow(
                item.Account.Code.ToString(CultureInfo.InvariantCulture),
                item.Account.Name,
                item.Account.AccountType,
                item.Account.CategoryId is { } categoryId ? categories.GetValueOrDefault(categoryId) : null,
                item.Depth,
                item.IsGroup,
                currencies[item.Account.CurrencyId]))
            .ToList();
    }
}
