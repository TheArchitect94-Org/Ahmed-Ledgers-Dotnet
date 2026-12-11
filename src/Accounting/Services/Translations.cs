using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Services;

/// <summary>A foreign currency used by the transactions of a reporting period.</summary>
public sealed record TransactionCurrency(long CurrencyId, string CurrencyCode);

public sealed record TranslationLine(string Currency, decimal ClosingRate, decimal CurrencyBalance, decimal LocalBalance,
    decimal ForeignBalance, decimal Translation, bool Posted);

public static class Translations
{
    /// <summary>The foreign currencies (any currency other than the reporting currency) of the transactions dated in the period, in currency id order, optionally only those of one account.</summary>
    public static async Task<IReadOnlyList<TransactionCurrency>> TransactionCurrenciesAsync(this AccountingDbContext db, ReportingPeriod period,
        long? accountId = null, CancellationToken ct = default)
    {
        var entity = await db.RequireEntityAsync(period.EntityId, ct);
        var reportingCurrency = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        var start = Periods.YearStart(period.CalendarYear, entity.YearStart);
        var end = Periods.EndOfDay(Periods.PeriodEnd(start, entity.YearStart));

        var query = db.Unscoped<Transaction>()
            .Where(t => t.EntityId == entity.Id
                        && t.TransactionDate >= start
                        && t.TransactionDate <= end
                        && t.CurrencyId != reportingCurrency);
        if (accountId is { } account)
        {
            query = query.Where(t => t.AccountId == account);
        }

        var currencyIds = await query
            .Select(t => t.CurrencyId)
            .Distinct()
            .OrderBy(id => id)
            .ToListAsync(ct);
        var codes = await db.Unscoped<Currency>()
            .Where(c => currencyIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.CurrencyCode, ct);

        return currencyIds.Select(id => new TransactionCurrency(id, codes[id])).ToList();
    }

    /// <summary>Prepares the forex translation of the period's foreign currency balances at the end of the period.</summary>
    public static async Task<List<JournalEntry>> PrepareBalancesTranslationAsync(this AccountingDbContext db, ReportingPeriod period,
        long forexAccountId, long? accountId = null, CancellationToken ct = default)
    {
        var forex = await db.Unscoped<Account>().FirstOrDefaultAsync(a => a.Id == forexAccountId, ct)
            ?? throw new MissingAccount("Translation Forex");
        if (forex.AccountType != AccountType.Equity)
        {
            throw new InvalidAccountType("Transaltion Forex", Labels.AccountType(db.AccountingOptions, AccountType.Equity));
        }

        if (period.Status != PeriodStatus.Adjusting)
        {
            throw new InvalidPeriodStatus(Labels.PeriodStatus(db.AccountingOptions, PeriodStatus.Adjusting));
        }

        var entity = await db.RequireEntityAsync(period.EntityId, ct);
        var reportingCurrency = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);

        var rates = new Dictionary<long, decimal>();
        foreach (var currency in await db.TransactionCurrenciesAsync(period, null, ct))
        {
            rates[currency.CurrencyId] = await ClosingRateOfAsync(db, period.Id, currency.CurrencyId, ct);
        }

        var periodEnd = Periods.PeriodEnd(Periods.YearStart(period.CalendarYear, entity.YearStart), entity.YearStart);
        var accounts = await db.Unscoped<Account>()
            .Where(a => a.EntityId == entity.Id
                        && a.CurrencyId != reportingCurrency
                        && (accountId == null || a.Id == accountId))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        var translations = new List<JournalEntry>();
        foreach (var account in accounts)
        {
            if (await db.IsClosedAsync(account, period.CalendarYear, ct))
            {
                continue;
            }

            var closing = await db.ClosingBalanceAsync(account, periodEnd, null, ct);
            if (closing.Values.Sum() == 0)
            {
                continue;
            }

            foreach (var currency in await db.TransactionCurrenciesAsync(period, account.Id, ct))
            {
                var balances = await db.ClosingBalanceAsync(account, periodEnd, currency.CurrencyId, ct);
                var localBalance = balances[reportingCurrency];
                var foreignBalance = balances[currency.CurrencyId] * rates[currency.CurrencyId];
                if (localBalance != Math.Round(foreignBalance, 4, MidpointRounding.AwayFromZero))
                {
                    translations.Add(await BalanceAccountAsync(db, forexAccountId, account, localBalance, foreignBalance,
                        periodEnd, period, entity, currency, ct));
                }
            }
        }

        return translations;
    }

    /// <summary>The period's translations, grouped by account name.</summary>
    public static async Task<Dictionary<string, List<TranslationLine>>> GetTranslationsAsync(this AccountingDbContext db, ReportingPeriod period,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, List<TranslationLine>>();
        var closings = await db.Unscoped<ClosingTransaction>()
            .Where(c => c.ReportingPeriodId == period.Id)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        foreach (var closing in closings)
        {
            var transaction = await db.Unscoped<Transaction>()
                .Include(t => t.Account)
                .Include(t => t.LineItems)
                .FirstOrDefaultAsync(t => t.Id == closing.TransactionId, ct);
            if (transaction?.Account is not { } account)
            {
                continue;
            }

            var balances = await db.ClosingBalanceAsync(account, transaction.TransactionDate, closing.CurrencyId, ct);
            var closingRate = await ClosingRateOfAsync(db, period.Id, closing.CurrencyId, ct);
            var credited = transaction.Credited ? -1m : 1m;
            var currencyBalance = balances.GetValueOrDefault(closing.CurrencyId);

            var line = new TranslationLine(
                transaction.Reference ?? "",
                closingRate,
                currencyBalance,
                balances.GetValueOrDefault(transaction.CurrencyId),
                currencyBalance * closingRate,
                await db.GetAmountAsync(transaction, ct) * credited,
                await db.IsPostedAsync(transaction.Id, ct));

            if (!result.TryGetValue(account.Name, out var lines))
            {
                lines = [];
                result[account.Name] = lines;
            }

            lines.Add(line);
        }

        return result;
    }

    /// <summary>Posts the period's translation journal entries to the ledger.</summary>
    public static async Task PostTranslationsAsync(this AccountingDbContext db, ReportingPeriod period, CancellationToken ct = default)
    {
        var transactionIds = await db.Unscoped<ClosingTransaction>()
            .Where(c => c.ReportingPeriodId == period.Id)
            .OrderBy(c => c.Id)
            .Select(c => c.TransactionId)
            .ToListAsync(ct);

        foreach (var id in transactionIds)
        {
            var transaction = await db.Unscoped<Transaction>()
                .Include(t => t.LineItems)
                .FirstOrDefaultAsync(t => t.Id == id, ct);
            if (transaction is not null)
            {
                await db.PostAsync(transaction, ct);
            }
        }
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------------

    private static async Task<decimal> ClosingRateOfAsync(AccountingDbContext db, long periodId, long currencyId, CancellationToken ct)
    {
        var rate = await db.Unscoped<ClosingRate>()
            .Where(c => c.ReportingPeriodId == periodId && c.ExchangeRate!.CurrencyId == currencyId)
            .Select(c => (decimal?)c.ExchangeRate!.Rate)
            .FirstOrDefaultAsync(ct);
        if (rate is { } value)
        {
            return value;
        }

        var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == currencyId, ct);
        throw new MissingClosingRate(currency.CurrencyCode);
    }

    private static async Task<JournalEntry> BalanceAccountAsync(AccountingDbContext db, long forexAccountId, Account account, decimal localBalance,
        decimal foreignBalance, DateTime closingDate, ReportingPeriod period, Entity entity, TransactionCurrency currency, CancellationToken ct)
    {
        var difference = foreignBalance - localBalance;
        var isAsset = db.AccountingOptions.StatementSections[Statements.Assets].Contains(account.AccountType);
        var isLiability = db.AccountingOptions.StatementSections[Statements.Liabilities].Contains(account.AccountType);
        var credited = (isAsset && difference > 0) || (isLiability && difference < 0);

        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = closingDate,
            Narration = $"{currency.CurrencyCode} {period.CalendarYear} Forex Balance Translation",
            Reference = currency.CurrencyCode,
            Credited = credited,
            EntityId = entity.Id,
        };
        journal.AddLineItem(new LineItem
        {
            AccountId = forexAccountId,
            Amount = Math.Abs(difference),
            Quantity = 1m,
            EntityId = entity.Id,
        });
        db.Add(journal);
        await db.SaveChangesAsync(ct);

        db.ClosingTransactions.Add(new ClosingTransaction
        {
            ReportingPeriodId = period.Id,
            TransactionId = journal.Id,
            CurrencyId = currency.CurrencyId,
            EntityId = entity.Id,
        });
        await db.SaveChangesAsync(ct);
        return journal;
    }
}
