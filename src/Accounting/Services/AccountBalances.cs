using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>An account's opening balance, movement and closing balance in a chart of accounts section.</summary>
public sealed record AccountLine(Account Account, decimal OpeningBalance, decimal BalanceMovement, decimal ClosingBalance);

/// <summary>Accounts grouped under a category, or under the account type's name when they have none.</summary>
public sealed class SectionCategory
{
    public required string Name { get; init; }

    /// <summary>The category's id, or 0 for an account type's name.</summary>
    public required long Id { get; init; }

    public List<AccountLine> Accounts { get; } = [];

    public decimal Total { get; set; }
}

public sealed record SectionBalances(
    decimal SectionOpeningBalance,
    decimal SectionMovement,
    decimal SectionClosingBalance,
    IReadOnlyList<SectionCategory> Categories);

/// <summary>The opening balances of every account of an entity in a year.</summary>
public sealed record OpeningBalances(decimal Debit, decimal Credit, IReadOnlyList<(Account Account, decimal OpeningBalance)> Accounts);

/// <summary>The total closing balance of a category's accounts.</summary>
public sealed record CategoryBalances(decimal Total, IReadOnlyList<(Account Account, decimal Balance)> Accounts);

/// <summary>An entry that touched an account, and its contribution to the account in the reporting currency.</summary>
public sealed record EntryRow(Entry Entry, decimal Amount, decimal Contribution);

/// <summary>The entries of an account and their total contribution.</summary>
public sealed record AccountEntries(decimal Total, IReadOnlyList<EntryRow> Entries);

/// <summary>Account balances from posting rows and opening balances.</summary>
public static class AccountBalances
{
    /// <summary>The opening balance of the account in a period.</summary>
    public static async Task<Dictionary<long, decimal>> OpeningBalanceAsync(this AccountingDbContext db, Account account,
        int? year = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        return await OpeningBalanceForAsync(db, account, entity, year, currencyId, ct);
    }

    /// <summary>The current balance of the account over a period, both days included, from its posting rows.</summary>
    public static async Task<Dictionary<long, decimal>> CurrentBalanceAsync(this AccountingDbContext db, Account account,
        DateTime? startDate = null, DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? DateTime.Now;
        return await CurrentBalanceForAsync(db, account, entity, startDate ?? entity.PeriodStartFor(end), end, currencyId, ct);
    }

    /// <summary>The closing balance of the account.</summary>
    public static async Task<Dictionary<long, decimal>> ClosingBalanceAsync(this AccountingDbContext db, Account account,
        DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? entity.PeriodEndFor(DateTime.Now);
        var start = entity.PeriodStartFor(end);
        var year = PeriodMath.Year(end, entity.YearStart);

        var balances = await OpeningBalanceForAsync(db, account, entity, year, currencyId, ct);
        var movement = await CurrentBalanceForAsync(db, account, entity, start, end, currencyId, ct);
        foreach (var currency in balances.Keys.ToList())
        {
            balances[currency] += movement.GetValueOrDefault(currency);
        }

        return balances;
    }

    /// <summary>The opening balances of every account of the entity in a year.</summary>
    public static async Task<OpeningBalances> OpeningBalancesAsync(this AccountingDbContext db, Entity entity, int year, CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var reportingCurrency = ReportingCurrency(entity);
        var accounts = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        decimal debit = 0m, credit = 0m;
        var lines = new List<(Account Account, decimal OpeningBalance)>();
        foreach (var account in accounts)
        {
            var opening = (await OpeningBalanceForAsync(db, account, entity, year, null, ct))[reportingCurrency];
            if (opening != 0)
            {
                lines.Add((account, opening));
            }

            if (opening > 0)
            {
                debit += opening;
            }
            else
            {
                credit += opening;
            }
        }

        return new OpeningBalances(debit, credit, lines);
    }

    /// <summary>The balances of the accounts of the given types in a section of a statement.</summary>
    public static async Task<SectionBalances> SectionBalancesAsync(this AccountingDbContext db, Entity entity,
        IEnumerable<AccountType> accountTypes, DateTime? startDate = null, DateTime? endDate = null, bool fullBalance = true,
        CancellationToken ct = default)
    {
        db.RequireUserEntity(entity);
        var reportingCurrency = ReportingCurrency(entity);
        var types = accountTypes.ToArray();
        var end = endDate ?? DateTime.Now;
        var start = startDate?.Date ?? entity.PeriodStartFor(end);
        var periodStart = entity.PeriodStartFor(start);

        // A section that starts in a year with no period has no opening balances
        var year = PeriodMath.Year(start, entity.YearStart);
        var hasOpeningBalances = await db.Unscoped<Period>()
            .AnyAsync(p => p.EntityId == entity.Id && p.CalendarYear == year, ct);

        var accounts = await db.Unscoped<Account>()
            .Include(a => a.Category)
            .Where(a => a.EntityId == entity.Id && types.Contains(a.AccountType))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        decimal sectionOpening = 0m, sectionMovement = 0m, sectionClosing = 0m;
        var categories = new List<SectionCategory>();
        var byName = new Dictionary<string, SectionCategory>();

        foreach (var account in accounts)
        {
            var opening = (hasOpeningBalances
                              ? (await OpeningBalanceForAsync(db, account, entity, year, null, ct))[reportingCurrency]
                              : 0m)
                          + (await CurrentBalanceForAsync(db, account, entity, periodStart, start.AddDays(-1), null, ct))[reportingCurrency];
            var movement = (await CurrentBalanceForAsync(db, account, entity, start, end, null, ct))[reportingCurrency];
            var closing = fullBalance ? opening + movement : movement;

            // Movements show with the opposite sign in a statement
            var shownMovement = -movement;
            if (closing == 0 && shownMovement == 0)
            {
                continue;
            }

            var categoryName = account.Category?.Name ?? Label(db.AccountingOptions, account.AccountType);
            var categoryId = account.Category?.Id ?? 0;

            // Different categories can share a name, and must not be added together
            if (byName.TryGetValue(categoryName, out var sameName) && sameName.Id != categoryId)
            {
                categoryName += $" ({categoryId})";
            }

            if (!byName.TryGetValue(categoryName, out var category))
            {
                category = new SectionCategory { Name = categoryName, Id = categoryId };
                byName[categoryName] = category;
                categories.Add(category);
            }

            category.Accounts.Add(new AccountLine(account, opening, shownMovement, closing));
            category.Total += closing;
            sectionOpening += opening;
            sectionMovement += shownMovement;
            sectionClosing += closing;
        }

        return new SectionBalances(sectionOpening, sectionMovement, sectionClosing, categories);
    }

    /// <summary>The entries that touched the account (through any of its posting rows) between two dates.</summary>
    public static async Task<AccountEntries> GetEntriesAsync(this AccountingDbContext db, Account account,
        DateTime? startDate = null, DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? DateTime.Now;
        var start = startDate ?? entity.PeriodStartFor(end);
        var last = PeriodMath.EndOfDay(end);

        var linked = db.Unscoped<Posting>()
            .Where(l => l.PostAccountId == account.Id || l.CounterAccountId == account.Id)
            .Select(l => l.EntryId);
        var entries = await db.Unscoped<Entry>()
            .Where(t => t.EntityId == account.EntityId
                        && t.EntryDate >= start
                        && t.EntryDate <= last
                        && (currencyId == null || t.CurrencyId == currencyId)
                        && linked.Contains(t.Id))
            .OrderBy(t => t.EntryDate).ThenBy(t => t.Id)
            .ToListAsync(ct);

        return await ToAccountEntriesAsync(db, account, entries, ct);
    }

    public static async Task<CategoryBalances> CategoryBalancesAsync(this AccountingDbContext db, Category category,
        DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(category.EntityId, ct);
        var reportingCurrency = ReportingCurrency(entity);
        var end = endDate ?? DateTime.Now;
        var periodStart = entity.PeriodStartFor(end);
        var year = PeriodMath.Year(end, entity.YearStart);
        var start = startDate ?? periodStart;

        var accounts = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id && a.CategoryId == category.Id)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        decimal total = 0m;
        var balances = new List<(Account Account, decimal Balance)>();
        foreach (var account in accounts)
        {
            var closing = (await CurrentBalanceForAsync(db, account, entity, start, end, null, ct))[reportingCurrency];
            if (start == periodStart)
            {
                closing += (await OpeningBalanceForAsync(db, account, entity, year, null, ct))[reportingCurrency];
            }

            if (closing != 0)
            {
                balances.Add((account, closing));
                total += closing;
            }
        }

        return new CategoryBalances(total, balances);
    }

    /// <summary>The entries the account had closed (carried forward) at the end of a year.</summary>
    public static async Task<AccountEntries> TranslationsAsync(this AccountingDbContext db, Account account,
        int? year = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var label = year ?? PeriodMath.Year(DateTime.Now, entity.YearStart);
        var closedIds = ClosedEntryIds(db, account.Id, label);

        var entries = await db.Unscoped<Entry>()
            .Where(t => closedIds.Contains(t.Id))
            .OrderBy(t => t.EntryDate).ThenBy(t => t.Id)
            .ToListAsync(ct);

        return await ToAccountEntriesAsync(db, account, entries, ct);
    }

    /// <summary>Whether the account has translations in a year.</summary>
    public static async Task<bool> IsClosedAsync(this AccountingDbContext db, Account account, int? year = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var label = year ?? PeriodMath.Year(DateTime.Now, entity.YearStart);
        return await ClosedEntryIds(db, account.Id, label).AnyAsync(ct);
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------

    private static async Task<Dictionary<long, decimal>> OpeningBalanceForAsync(AccountingDbContext db, Account account, Entity entity,
        int? year, long? currencyId, CancellationToken ct)
    {
        var reportingCurrency = ReportingCurrency(entity);
        var balances = new Dictionary<long, decimal> { [reportingCurrency] = 0m };
        if (currencyId is { } requested)
        {
            balances[requested] = 0m;
        }

        var label = year ?? PeriodMath.Year(DateTime.Now, entity.YearStart);
        var period = await db.Unscoped<Period>()
            .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == label, ct);
        if (period is null)
        {
            return balances;
        }

        var query = db.Unscoped<Balance>()
            .Include(b => b.ExchangeRate)
            .Where(b => b.AccountId == account.Id && b.PeriodId == period.Id);
        if (currencyId is { } filter)
        {
            query = query.Where(b => b.CurrencyId == filter);
        }

        foreach (var each in await query.ToListAsync(ct))
        {
            var sign = each.BalanceType == Side.Debit ? 1m : -1m;
            if (currencyId is { } foreignCurrency && foreignCurrency != reportingCurrency)
            {
                balances[foreignCurrency] += sign * each.BalanceValue / each.ExchangeRate!.Rate;
            }

            balances[reportingCurrency] += sign * each.BalanceValue;
        }

        return balances;
    }

    private static async Task<Dictionary<long, decimal>> CurrentBalanceForAsync(AccountingDbContext db, Account account, Entity entity,
        DateTime startDate, DateTime endDate, long? currencyId, CancellationToken ct)
    {
        var reportingCurrency = ReportingCurrency(entity);
        var last = PeriodMath.EndOfDay(endDate);

        var query = db.Unscoped<Posting>()
            .Where(l => l.PostAccountId == account.Id && l.PostingDate >= startDate && l.PostingDate <= last);
        if (currencyId is { } filter)
        {
            query = query.Where(l => l.CurrencyId == filter);
        }

        var totals = await query
            .GroupBy(l => l.Side)
            .Select(g => new { Type = g.Key, Local = g.Sum(l => l.Amount), Foreign = g.Sum(l => l.Amount / l.Rate) })
            .ToListAsync(ct);

        decimal local = 0m, foreign = 0m;
        foreach (var total in totals)
        {
            var sign = total.Type == Side.Debit ? 1m : -1m;
            local += sign * total.Local;
            foreign += sign * total.Foreign;
        }

        var balances = new Dictionary<long, decimal> { [reportingCurrency] = local };
        if (currencyId is { } requested)
        {
            balances[requested] = foreign;
        }

        return balances;
    }

    /// <summary>The contribution of one entry to an account: debits less credits of its posting rows.</summary>
    public static async Task<decimal> ContributionAsync(this AccountingDbContext db, Account account, long entryId,
        long? currencyId = null, CancellationToken ct = default)
    {
        var inCurrency = currencyId is not null;
        var rows = await db.Unscoped<Posting>()
            .Where(l => l.PostAccountId == account.Id && l.EntryId == entryId)
            .GroupBy(l => l.Side)
            .Select(g => new { Type = g.Key, Amount = inCurrency ? g.Sum(l => l.Amount / l.Rate) : g.Sum(l => l.Amount) })
            .ToListAsync(ct);

        return rows.Sum(r => r.Type == Side.Debit ? r.Amount : -r.Amount);
    }

    private static async Task<AccountEntries> ToAccountEntriesAsync(AccountingDbContext db, Account account,
        IReadOnlyList<Entry> entries, CancellationToken ct)
    {
        var lines = new List<EntryRow>(entries.Count);
        decimal total = 0m;
        foreach (var entry in entries)
        {
            var amount = Math.Abs(await db.ContributionAsync(account, entry.Id, null, ct));
            var contribution = entry.Credited ? -amount : amount;
            lines.Add(new EntryRow(entry, amount, contribution));
            total += contribution;
        }

        return new AccountEntries(total, lines);
    }

    private static IQueryable<long> ClosedEntryIds(AccountingDbContext db, long accountId, int year) =>
        db.Unscoped<Translation>()
            .Where(c => c.Period!.CalendarYear == year
                        && c.Entry!.AccountId == accountId
                        && c.Entry!.DeletedAt == null)
            .Select(c => c.EntryId);

    private static long ReportingCurrency(Entity entity) => entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);

    private static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();
}
