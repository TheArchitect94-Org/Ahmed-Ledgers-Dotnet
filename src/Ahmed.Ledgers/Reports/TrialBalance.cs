using Microsoft.EntityFrameworkCore;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Exceptions;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Services;
using Ahmed.Ledgers.Support;

namespace Ahmed.Ledgers.Reports;

/// <summary>The accounts of one account type in a trial balance, and their total balance.</summary>
public sealed record TrialBalanceGroup(IReadOnlyList<Account> Accounts, decimal Balance);

/// <summary>A debit and credit total.</summary>
public sealed record DebitCredit(decimal Debit, decimal Credit);

/// <summary>The result of a trial balance for a period.</summary>
public sealed record TrialBalanceResult(
    Period? Period,
    decimal Debit,
    decimal Credit,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, TrialBalanceGroup>> Accounts,
    IReadOnlyDictionary<string, DebitCredit> Results);

/// <summary>The trial balance of a period.</summary>
public sealed class TrialBalance : FinancialStatement
{
    /// <summary>Creates the trial balance for a year.</summary>
    public TrialBalance(LedgerDbContext db, Entity entity, int? year = null) : base(db, entity)
    {
        StartDate = year is { } label ? PeriodMath.YearStart(label, entity.YearStart) : entity.PeriodStartFor(DateTime.Now);
        EndDate = entity.PeriodEndFor(StartDate);

        InitialiseSections();
    }

    /// <summary>Creates the trial balance at an end date, with balances taken at that date for the period that contains it.</summary>
    public TrialBalance(LedgerDbContext db, Entity entity, DateTime endDate) : base(db, entity)
    {
        StartDate = entity.PeriodStartFor(endDate);
        EndDate = endDate;

        InitialiseSections();
    }

    /// <summary>The first day of the period.</summary>
    public DateTime StartDate { get; }

    /// <summary>The last day of the period, the date balances are taken at.</summary>
    public DateTime EndDate { get; }

    /// <summary>The accounts of each account type under each of the two statements.</summary>
    internal Dictionary<string, Dictionary<string, TrialBalanceGroup>> Accounts { get; } = [];

    /// <summary>The debit and credit totals of the income statement and the balance sheet accounts.</summary>
    internal Dictionary<string, DebitCredit> Results { get; } = [];

    /// <summary>Loads the closing balance of every account of the entity, sorts it under the income statement or the balance sheet, and returns the result.</summary>
    public async Task<TrialBalanceResult> GetSectionsAsync(CancellationToken ct = default)
    {
        await LoadPeriodAsync(EndDate, ct);
        Debit = 0m;
        Credit = 0m;
        foreach (var group in Accounts.Values)
        {
            group.Clear();
        }

        Results[Statements.IncomeStatement] = new(0m, 0m);
        Results[Statements.BalanceSheet] = new(0m, 0m);

        var reportingCurrency = Entity.CurrencyId ?? throw new MissingReportingCurrency(Entity.Name);
        var incomeTypes = IncomeStatement.AccountTypes(Db.LedgerOptions).ToHashSet();
        var balanceSheetTypes = BalanceSheet.AccountTypes(Db.LedgerOptions).ToHashSet();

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

        return new TrialBalanceResult(Period, Debit, Credit, Snapshot(Accounts),
            new Dictionary<string, DebitCredit>(Results));
    }

    private void InitialiseSections()
    {
        Results[Statements.IncomeStatement] = new(0m, 0m);
        Results[Statements.BalanceSheet] = new(0m, 0m);
        Accounts[Statements.IncomeStatement] = [];
        Accounts[Statements.BalanceSheet] = [];
    }

    private void AddTo(string statement, Account account, decimal balance)
    {
        var totals = Results[statement];
        Results[statement] = balance > 0
            ? totals with { Debit = totals.Debit + balance }
            : totals with { Credit = totals.Credit + -balance };

        var key = Key(account.AccountType);
        var group = Accounts[statement].TryGetValue(key, out var existing) ? existing : new TrialBalanceGroup([], 0m);
        Accounts[statement][key] = group with
        {
            Accounts = [.. group.Accounts, account],
            Balance = group.Balance + balance,
        };
    }
}
