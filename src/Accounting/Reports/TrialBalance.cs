using Microsoft.EntityFrameworkCore;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>The accounts of one account type in a trial balance, and their total balance.</summary>
public sealed class TrialBalanceGroup
{
    public List<Account> Accounts { get; } = [];

    public decimal Balance { get; set; }
}

/// <summary>A debit and credit total.</summary>
public sealed class DebitCredit
{
    public decimal Debit { get; set; }

    public decimal Credit { get; set; }
}

/// <summary>
/// The trial balance of a reporting period: the closing balance of every account, grouped by account type under the income
/// statement and the balance sheet. This is the Laravel package's <c>TrialBalance</c>.
/// </summary>
public sealed class TrialBalance : FinancialStatement
{
    /// <summary>
    /// Creates the trial balance for a year. The year is the label of the reporting period (its calendar year, which is the
    /// year it starts in). Without one, it is the current reporting period.
    /// </summary>
    public TrialBalance(AccountingDbContext db, Entity entity, int? year = null) : base(db, entity)
    {
        StartDate = year is { } label ? Periods.YearStart(label, entity.YearStart) : entity.PeriodStartFor(DateTime.Now);
        EndDate = entity.PeriodEndFor(StartDate);

        Results[Statements.IncomeStatement] = new DebitCredit();
        Results[Statements.BalanceSheet] = new DebitCredit();
        Accounts[Statements.IncomeStatement] = [];
        Accounts[Statements.BalanceSheet] = [];
    }

    /// <summary>The first day of the reporting period.</summary>
    public DateTime StartDate { get; }

    /// <summary>The last day of the reporting period, the date balances are taken at.</summary>
    public DateTime EndDate { get; }

    /// <summary>The accounts of each account type under each of the two statements.</summary>
    public Dictionary<string, Dictionary<string, TrialBalanceGroup>> Accounts { get; } = [];

    /// <summary>The debit and credit totals of the income statement and the balance sheet accounts.</summary>
    public Dictionary<string, DebitCredit> Results { get; } = [];

    /// <summary>
    /// Loads the closing balance of every account of the entity and sorts it under the income statement or the balance sheet.
    /// Each call starts afresh, so calling it again gives the same figures.
    /// </summary>
    public async Task GetSectionsAsync(CancellationToken ct = default)
    {
        await LoadReportingPeriodAsync(EndDate, ct);
        Debit = 0m;
        Credit = 0m;
        foreach (var group in Accounts.Values)
        {
            group.Clear();
        }

        Results[Statements.IncomeStatement] = new DebitCredit();
        Results[Statements.BalanceSheet] = new DebitCredit();

        var reportingCurrency = Entity.CurrencyId ?? throw new MissingReportingCurrency(Entity.Name);
        var incomeTypes = IncomeStatement.AccountTypes(Db.AccountingOptions).ToHashSet();
        var balanceSheetTypes = BalanceSheet.AccountTypes(Db.AccountingOptions).ToHashSet();

        var accounts = await Db.Unscoped<Account>()
            .Where(a => a.EntityId == Entity.Id)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

        foreach (var account in accounts)
        {
            var balance = (await Db.ClosingBalanceAsync(account, EndDate, null, ct)).GetValueOrDefault(reportingCurrency);
            if (balance == 0)
            {
                continue;
            }

            AddToTotals(balance);

            if (incomeTypes.Contains(account.AccountType))
            {
                AddTo(Statements.IncomeStatement, account, balance);
            }

            if (balanceSheetTypes.Contains(account.AccountType))
            {
                AddTo(Statements.BalanceSheet, account, balance);
            }
        }
    }

    /// <summary>Adds an account to the group of its type under a statement, and adds its balance to that statement's totals.</summary>
    private void AddTo(string statement, Account account, decimal balance)
    {
        var totals = Results[statement];
        if (balance > 0)
        {
            totals.Debit += balance;
        }
        else
        {
            totals.Credit += -balance;
        }

        var key = Key(account.AccountType);
        if (!Accounts[statement].TryGetValue(key, out var group))
        {
            group = new TrialBalanceGroup();
            Accounts[statement][key] = group;
        }

        group.Accounts.Add(account);
        group.Balance += balance;
    }
}
