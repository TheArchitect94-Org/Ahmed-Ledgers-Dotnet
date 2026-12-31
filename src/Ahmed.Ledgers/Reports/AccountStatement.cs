using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>One entry of an account statement.</summary>
public sealed record StatementLine(Entry Entry, string EntryKind, decimal Debit, decimal Credit, decimal Balance);

/// <summary>The result of an account statement: its opening and closing balances and entries.</summary>
public sealed record AccountStatementResult(
    DateTime StartDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    IReadOnlyList<StatementLine> Entries);

/// <summary>The statement of an account for a period.</summary>
public sealed class AccountStatement
{
    private readonly DateTime? _startDate;

    /// <summary>Creates the statement of an account.</summary>
    public AccountStatement(LedgerDbContext db, Account? account, long? currencyId = null, DateTime? startDate = null, DateTime? endDate = null)
    {
        Db = db;
        Account = account ?? throw new MissingAccount("Account Statement");
        CurrencyId = currencyId;
        _startDate = startDate?.Date;
        EndDate = endDate ?? DateTime.Now;
    }

    private LedgerDbContext Db { get; }

    /// <summary>The account the statement is for.</summary>
    public Account Account { get; }

    /// <summary>The currency the statement is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The first day of the statement.</summary>
    public DateTime StartDate { get; private set; }

    /// <summary>The last day of the statement.</summary>
    public DateTime EndDate { get; }

    /// <summary>The balance at the start of the statement.</summary>
    internal decimal OpeningBalance { get; private set; }

    /// <summary>The balance at the end of the statement: the opening balance and every entry's contribution.</summary>
    internal decimal ClosingBalance { get; private set; }

    /// <summary>The entries of the statement, in date order.</summary>
    internal List<StatementLine> Entries { get; } = [];

    /// <summary>Loads the opening balance, the entries and the closing balance, and returns the statement.</summary>
    public async Task<AccountStatementResult> GetEntriesAsync(CancellationToken ct = default)
    {
        Entries.Clear();

        var entity = await Db.RequireEntityAsync(Account.EntityId, ct);
        StartDate = _startDate ?? entity.PeriodStartFor(EndDate);
        var reportingCurrency = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        var currency = CurrencyId ?? reportingCurrency;

        var periodStart = entity.PeriodStartFor(StartDate);
        var year = PeriodMath.Year(StartDate, entity.YearStart);
        var opening = (await Db.OpeningBalanceAsync(Account, year, CurrencyId, ct))[currency]
                      + (await Db.CurrentBalanceAsync(Account, periodStart, StartDate.AddDays(-1), CurrencyId, ct))[currency];
        OpeningBalance = opening;

        var closing = opening;
        var balance = opening;
        var entries = await Db.GetEntriesAsync(Account, StartDate, EndDate, CurrencyId, ct);
        foreach (var line in entries.Entries)
        {
            var entry = line.Entry;
            var contribution = await Db.ContributionAsync(Account, entry.Id, CurrencyId, ct);
            closing += contribution;
            balance += contribution;
            Entries.Add(new StatementLine(
                entry,
                Labels.EntryKind(Db.LedgerOptions, entry.EntryKind),
                contribution > 0 ? contribution : 0m,
                contribution > 0 ? 0m : -contribution,
                balance));
        }

        ClosingBalance = closing;

        return new AccountStatementResult(StartDate, OpeningBalance, ClosingBalance, Entries.ToList());
    }
}
