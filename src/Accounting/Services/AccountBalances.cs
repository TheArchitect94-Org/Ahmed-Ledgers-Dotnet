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

/// <summary>The balances of a chart of accounts section, as the Laravel package's <c>sectionBalances</c> returns them.</summary>
public sealed record SectionBalances(
    decimal SectionOpeningBalance,
    decimal SectionMovement,
    decimal SectionClosingBalance,
    IReadOnlyList<SectionCategory> Categories);

/// <summary>The opening balances of every account of an entity in a year.</summary>
public sealed record OpeningBalances(decimal Debit, decimal Credit, IReadOnlyList<(Account Account, decimal OpeningBalance)> Accounts);

/// <summary>The total closing balance of a category's accounts, and each account of the category with a non-zero balance.</summary>
public sealed record CategoryBalances(decimal Total, IReadOnlyList<(Account Account, decimal Balance)> Accounts);

/// <summary>A transaction that touched an account, and its contribution to the account in the reporting currency.</summary>
public sealed record TransactionLine(Transaction Transaction, decimal Amount, decimal Contribution);

/// <summary>The transactions of an account and their total contribution.</summary>
public sealed record AccountTransactions(decimal Total, IReadOnlyList<TransactionLine> Transactions);

/// <summary>
/// Account balances from ledger rows and opening balances. Balances are keyed by currency id: the entity's reporting
/// currency always has a key, and the requested currency has one too when given. This is the Laravel package's Account balance API.
/// </summary>
public static class AccountBalances
{
    /// <summary>
    /// The opening balance of the account in a reporting period. The period is the year given, or the current one. A period
    /// that does not exist has no balances, so the result is zero (the Laravel package throws here instead).
    /// </summary>
    public static async Task<Dictionary<long, decimal>> OpeningBalanceAsync(this AccountingDbContext db, Account account,
        int? year = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        return await OpeningBalanceForAsync(db, account, entity, year, currencyId, ct);
    }

    /// <summary>
    /// The current balance of the account over a period, both days included, from its ledger rows. The start defaults to
    /// the start of the period containing the end, and the end defaults to now.
    /// </summary>
    public static async Task<Dictionary<long, decimal>> CurrentBalanceAsync(this AccountingDbContext db, Account account,
        DateTime? startDate = null, DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? DateTime.Now;
        return await CurrentBalanceForAsync(db, account, entity, startDate ?? entity.PeriodStartFor(end), end, currencyId, ct);
    }

    /// <summary>
    /// The closing balance of the account: its opening balance plus its movement to the end of the reporting period that
    /// contains <paramref name="endDate"/>. The default end date is the end of the current period.
    /// </summary>
    public static async Task<Dictionary<long, decimal>> ClosingBalanceAsync(this AccountingDbContext db, Account account,
        DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? entity.PeriodEndFor(DateTime.Now);
        var start = entity.PeriodStartFor(end);
        var year = Periods.Year(end, entity.YearStart);

        var balances = await OpeningBalanceForAsync(db, account, entity, year, currencyId, ct);
        var movement = await CurrentBalanceForAsync(db, account, entity, start, end, currencyId, ct);
        foreach (var currency in balances.Keys.ToList())
        {
            balances[currency] += movement.GetValueOrDefault(currency);
        }

        return balances;
    }

    /// <summary>
    /// The opening balances of every account of the entity in a year: the total of the debit and credit balances, and
    /// the accounts that have a non-zero opening balance.
    /// </summary>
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

    /// <summary>
    /// The balances of the accounts of the given types in a section of a statement. With <paramref name="fullBalance"/>
    /// the closing balance includes the opening balance; without it, only the movement. The start date defaults to the
    /// start of the period containing the end date, and the end date defaults to now.
    /// </summary>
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

        // A section that starts in a year with no reporting period has no opening balances
        var year = Periods.Year(start, entity.YearStart);
        var hasOpeningBalances = await db.Unscoped<ReportingPeriod>()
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

            // Movements show the other way round in a statement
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

    /// <summary>
    /// The transactions that touched the account (through any of its ledger rows) between two dates, and in a currency when
    /// one is given. The start defaults to the start of the period containing the end, and the end defaults to now.
    /// </summary>
    public static async Task<AccountTransactions> GetTransactionsAsync(this AccountingDbContext db, Account account,
        DateTime? startDate = null, DateTime? endDate = null, long? currencyId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var end = endDate ?? DateTime.Now;
        var start = startDate ?? entity.PeriodStartFor(end);
        var last = Periods.EndOfDay(end);

        var linked = db.Unscoped<Ledger>()
            .Where(l => l.PostAccountId == account.Id || l.FolioAccountId == account.Id)
            .Select(l => l.TransactionId);
        var transactions = await db.Unscoped<Transaction>()
            .Where(t => t.EntityId == account.EntityId
                        && t.TransactionDate >= start
                        && t.TransactionDate <= last
                        && (currencyId == null || t.CurrencyId == currencyId)
                        && linked.Contains(t.Id))
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id)
            .ToListAsync(ct);

        return await ToAccountTransactionsAsync(db, account, transactions, ct);
    }

    /// <summary>
    /// The balances of the accounts of a category, as the Laravel package's <c>Category::getAccountBalances</c> gives them: the
    /// total of the closing balances in the reporting currency, and each account with a non-zero balance. The balance is
    /// from the start date (the start of the period containing the end date by default) to the end date (now by default),
    /// and the opening balance of the period is added when the start is the start of the period.
    /// </summary>
    public static async Task<CategoryBalances> CategoryBalancesAsync(this AccountingDbContext db, Category category,
        DateTime? startDate = null, DateTime? endDate = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(category.EntityId, ct);
        var reportingCurrency = ReportingCurrency(entity);
        var end = endDate ?? DateTime.Now;
        var periodStart = entity.PeriodStartFor(end);
        var year = Periods.Year(end, entity.YearStart);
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

    /// <summary>The transactions the account had closed (carried forward) at the end of a year. The year defaults to the current one.</summary>
    public static async Task<AccountTransactions> ClosingTransactionsAsync(this AccountingDbContext db, Account account,
        int? year = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var label = year ?? Periods.Year(DateTime.Now, entity.YearStart);
        var closedIds = ClosedTransactionIds(db, account.Id, label);

        var transactions = await db.Unscoped<Transaction>()
            .Where(t => closedIds.Contains(t.Id))
            .OrderBy(t => t.TransactionDate).ThenBy(t => t.Id)
            .ToListAsync(ct);

        return await ToAccountTransactionsAsync(db, account, transactions, ct);
    }

    /// <summary>Whether the account has closing transactions in a year. The year defaults to the current one.</summary>
    public static async Task<bool> IsClosedAsync(this AccountingDbContext db, Account account, int? year = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(account.EntityId, ct);
        var label = year ?? Periods.Year(DateTime.Now, entity.YearStart);
        return await ClosedTransactionIds(db, account.Id, label).AnyAsync(ct);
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

        var label = year ?? Periods.Year(DateTime.Now, entity.YearStart);
        var period = await db.Unscoped<ReportingPeriod>()
            .FirstOrDefaultAsync(p => p.EntityId == entity.Id && p.CalendarYear == label, ct);
        if (period is null)
        {
            return balances;
        }

        var query = db.Unscoped<Balance>()
            .Include(b => b.ExchangeRate)
            .Where(b => b.AccountId == account.Id && b.ReportingPeriodId == period.Id);
        if (currencyId is { } filter)
        {
            query = query.Where(b => b.CurrencyId == filter);
        }

        foreach (var each in await query.ToListAsync(ct))
        {
            var sign = each.BalanceType == EntryType.Debit ? 1m : -1m;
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
        var last = Periods.EndOfDay(endDate);

        var query = db.Unscoped<Ledger>()
            .Where(l => l.PostAccountId == account.Id && l.PostingDate >= startDate && l.PostingDate <= last);
        if (currencyId is { } filter)
        {
            query = query.Where(l => l.CurrencyId == filter);
        }

        var totals = await query
            .GroupBy(l => l.EntryType)
            .Select(g => new { Type = g.Key, Local = g.Sum(l => l.Amount), Foreign = g.Sum(l => l.Amount / l.Rate) })
            .ToListAsync(ct);

        decimal local = 0m, foreign = 0m;
        foreach (var total in totals)
        {
            var sign = total.Type == EntryType.Debit ? 1m : -1m;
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

    /// <summary>
    /// The contribution of one transaction to an account: debits less credits of its ledger rows. Without a currency the
    /// rows' reporting amounts are summed; with one, the amounts in that currency (the rows' amounts divided by their rates).
    /// Like the Laravel package's Ledger::contribution, the currency is not used to filter the rows.
    /// </summary>
    public static async Task<decimal> ContributionAsync(this AccountingDbContext db, Account account, long transactionId,
        long? currencyId = null, CancellationToken ct = default)
    {
        var inCurrency = currencyId is not null;
        var rows = await db.Unscoped<Ledger>()
            .Where(l => l.PostAccountId == account.Id && l.TransactionId == transactionId)
            .GroupBy(l => l.EntryType)
            .Select(g => new { Type = g.Key, Amount = inCurrency ? g.Sum(l => l.Amount / l.Rate) : g.Sum(l => l.Amount) })
            .ToListAsync(ct);

        return rows.Sum(r => r.Type == EntryType.Debit ? r.Amount : -r.Amount);
    }

    private static async Task<AccountTransactions> ToAccountTransactionsAsync(AccountingDbContext db, Account account,
        IReadOnlyList<Transaction> transactions, CancellationToken ct)
    {
        var lines = new List<TransactionLine>(transactions.Count);
        decimal total = 0m;
        foreach (var transaction in transactions)
        {
            var amount = Math.Abs(await db.ContributionAsync(account, transaction.Id, null, ct));
            var contribution = transaction.Credited ? -amount : amount;
            lines.Add(new TransactionLine(transaction, amount, contribution));
            total += contribution;
        }

        return new AccountTransactions(total, lines);
    }

    /// <summary>Ids of the account's transactions that were closed in a reporting period labelled <paramref name="year"/>.</summary>
    private static IQueryable<long> ClosedTransactionIds(AccountingDbContext db, long accountId, int year) =>
        db.Unscoped<ClosingTransaction>()
            .Where(c => c.ReportingPeriod!.CalendarYear == year
                        && c.Transaction!.AccountId == accountId
                        && c.Transaction!.DeletedAt == null)
            .Select(c => c.TransactionId);

    private static long ReportingCurrency(Entity entity) => entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);

    private static string Label(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();
}
