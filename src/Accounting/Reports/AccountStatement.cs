using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>One transaction of an account statement.</summary>
public sealed record StatementLine(Transaction Transaction, string TransactionType, decimal Debit, decimal Credit, decimal Balance);

/// <summary>The statement of an account for a period.</summary>
public sealed class AccountStatement
{
    private readonly DateTime? _startDate;

    /// <summary>Creates the statement of an account.</summary>
    public AccountStatement(AccountingDbContext db, Account? account, long? currencyId = null, DateTime? startDate = null, DateTime? endDate = null)
    {
        Db = db;
        Account = account ?? throw new MissingAccount("Account Statement");
        CurrencyId = currencyId;
        _startDate = startDate?.Date;
        EndDate = endDate ?? DateTime.Now;
    }

    private AccountingDbContext Db { get; }

    /// <summary>The account the statement is for.</summary>
    public Account Account { get; }

    /// <summary>The currency the statement is in, or null for the reporting currency.</summary>
    public long? CurrencyId { get; }

    /// <summary>The first day of the statement.</summary>
    public DateTime StartDate { get; private set; }

    /// <summary>The last day of the statement.</summary>
    public DateTime EndDate { get; }

    /// <summary>The balance at the start of the statement.</summary>
    public decimal OpeningBalance { get; private set; }

    /// <summary>The balance at the end of the statement: the opening balance and every transaction's contribution.</summary>
    public decimal ClosingBalance { get; private set; }

    /// <summary>The transactions of the statement, in date order.</summary>
    public List<StatementLine> Transactions { get; } = [];

    /// <summary>Loads the opening balance, the transactions and the closing balance.</summary>
    public async Task GetTransactionsAsync(CancellationToken ct = default)
    {
        Transactions.Clear();

        var entity = await Db.RequireEntityAsync(Account.EntityId, ct);
        StartDate = _startDate ?? entity.PeriodStartFor(EndDate);
        var reportingCurrency = entity.CurrencyId ?? throw new MissingReportingCurrency(entity.Name);
        var currency = CurrencyId ?? reportingCurrency;

        var periodStart = entity.PeriodStartFor(StartDate);
        var year = Periods.Year(StartDate, entity.YearStart);
        var opening = (await Db.OpeningBalanceAsync(Account, year, CurrencyId, ct))[currency]
                      + (await Db.CurrentBalanceAsync(Account, periodStart, StartDate.AddDays(-1), CurrencyId, ct))[currency];
        OpeningBalance = opening;

        var closing = opening;
        var balance = opening;
        var transactions = await Db.GetTransactionsAsync(Account, StartDate, EndDate, CurrencyId, ct);
        foreach (var line in transactions.Transactions)
        {
            var transaction = line.Transaction;
            var contribution = await Db.ContributionAsync(Account, transaction.Id, CurrencyId, ct);
            closing += contribution;
            balance += contribution;
            Transactions.Add(new StatementLine(
                transaction,
                Labels.TransactionType(Db.AccountingOptions, transaction.TransactionType),
                contribution > 0 ? contribution : 0m,
                contribution > 0 ? 0m : -contribution,
                balance));
        }

        ClosingBalance = closing;
    }
}
