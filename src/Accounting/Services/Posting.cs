using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Reports;
using Accounting.Support;

namespace Accounting.Services;

/// <summary>Posting transactions to the ledger, and clearing receivables and payables by assignment.</summary>
public static class Posting
{
    /// <summary>Saves the transaction and posts it to the ledger, in one database transaction.</summary>
    public static async Task PostAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        if (transaction.GetLineItems().Count == 0)
        {
            throw new MissingLineItem();
        }

        if (db.Entry(transaction).State == EntityState.Detached)
        {
            db.Add(transaction);
        }

        // A caller's own database transaction takes precedence; otherwise posting gets its own
        await using var scope = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        await db.SaveChangesAsync(ct);

        if (transaction.Compound)
        {
            var (credit, debit) = transaction.GetCompoundEntries();
            if (credit.Sum(e => e.Amount) != debit.Sum(e => e.Amount))
            {
                throw new UnbalancedTransaction();
            }
        }

        await LedgerPoster.PostAsync(db, transaction, ct);
        await db.SaveChangesAsync(ct);

        if (scope is not null)
        {
            await scope.CommitAsync(ct);
        }
    }

    /// <summary>Stages an assignment of part of a posted receivable or payable to this transaction.</summary>
    public static async Task AddAssignedAsync(this AccountingDbContext db, Transaction transaction, long clearedId, decimal amount,
        CancellationToken ct = default)
    {
        var cleared = await db.Transactions.FirstOrDefaultAsync(t => t.Id == clearedId, ct);
        if (cleared is null || !await db.IsPostedAsync(cleared.Id, ct))
        {
            throw new UnpostedAssignment();
        }

        // The existing assignment is removed first, so the balance below no longer counts it
        var existing = await db.Assignments.FirstOrDefaultAsync(
            a => a.TransactionId == transaction.Id && a.ClearedId == clearedId && a.ClearedType == ClearableType.Transaction, ct);
        if (existing is not null)
        {
            db.Assignments.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        if (transaction.Assigned.Any(a => a.ClearedId == clearedId) || amount <= 0)
        {
            return;
        }

        var staged = transaction.Assigned.Sum(a => a.Amount);
        var remaining = await db.GetBalanceAsync(transaction, ct) - staged;
        if (remaining > amount)
        {
            transaction.StageClearance(clearedId, amount);
        }
        else if (remaining > 0)
        {
            transaction.StageClearance(clearedId, remaining);
        }
    }

    /// <summary>Creates the assignments staged on the transaction, then clears the staging.</summary>
    public static async Task ProcessAssignedAsync(this AccountingDbContext db, Transaction transaction, long? forexAccountId = null,
        CancellationToken ct = default)
    {
        var now = DateTime.Now;
        foreach (var (clearedId, amount) in transaction.Assigned)
        {
            db.Assignments.Add(new Assignment
            {
                EntityId = transaction.EntityId,
                AssignmentDate = now,
                TransactionId = transaction.Id,
                ForexAccountId = forexAccountId,
                ClearedId = clearedId,
                ClearedType = ClearableType.Transaction,
                Amount = amount,
            });
        }

        transaction.ClearStagedClearances();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Clears as much of the transaction's balance as the account allows, against its outstanding items oldest first.</summary>
    public static async Task BulkAssignAsync(this AccountingDbContext db, Transaction transaction, CancellationToken ct = default)
    {
        var balance = await db.GetBalanceAsync(transaction, ct);
        var account = await db.Unscoped<Account>().FirstAsync(a => a.Id == transaction.AccountId, ct);
        var schedule = new AccountSchedule(db, account, transaction.CurrencyId);
        await schedule.GetTransactionsAsync(ct);

        foreach (var outstanding in schedule.Transactions)
        {
            if (Math.Round(balance, 4) <= 0)
            {
                break;
            }

            var amount = Math.Min(outstanding.UnclearedAmount, balance);
            db.Assignments.Add(new Assignment
            {
                EntityId = transaction.EntityId,
                AssignmentDate = Periods.ToSecond(DateTime.Now),
                TransactionId = transaction.Id,
                ClearedId = outstanding.Id,
                ClearedType = outstanding.IsBalance ? ClearableType.Balance : ClearableType.Transaction,
                Amount = amount,
            });
            await db.SaveChangesAsync(ct);
            balance -= amount;
        }
    }

    /// <summary>Whether a posted transaction's ledger rows still match their integrity hashes.</summary>
    public static Task<bool> HasIntegrityAsync(this AccountingDbContext db, long transactionId, CancellationToken ct = default) =>
        LedgerPoster.HasIntegrityAsync(db, transactionId, ct);

    /// <summary>The text that a ledger row's integrity hash is computed from.</summary>
    public static async Task<string> LedgerHashPayloadAsync(this AccountingDbContext db, Ledger ledger, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var previous = await LedgerPoster.PreviousAsync(db, ledger.Id, new Dictionary<long, Ledger>(), ct);
        return LedgerPoster.HashPayload(db.AccountingOptions, ledger, previous.Found, previous.Hash);
    }

    /// <summary>Posts the realised exchange gain or loss of an assignment.</summary>
    public static async Task PostForexAsync(this AccountingDbContext db, Assignment assignment, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        if (assignment.ForexAccountId is null)
        {
            throw new MissingForexAccount(Accounting.Support.Labels.AccountType(db.AccountingOptions, AccountType.NonOperatingRevenue));
        }

        var transaction = await db.Unscoped<Transaction>().FirstOrDefaultAsync(t => t.Id == assignment.TransactionId, ct)
            ?? throw new MissingAccount("Assignment transaction");
        var transactionRate = await RateAsync(db, transaction.ExchangeRateId, ct);

        var clearedRate = assignment.ClearedType == ClearableType.Balance
            ? await BalanceRateAsync(db, assignment.ClearedId, ct)
            : await TransactionRateAsync(db, assignment.ClearedId, ct);

        var entity = await db.RequireEntityAsync(transaction.EntityId, ct);
        var reportingCurrency = await db.ReportingCurrencyIdAsync(entity, ct);
        LedgerPoster.AddForexRows(db, assignment, transaction, entity, reportingCurrency, transactionRate, clearedRate);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<decimal> RateAsync(AccountingDbContext db, long exchangeRateId, CancellationToken ct) =>
        (await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == exchangeRateId, ct)).Rate;

    private static async Task<decimal> BalanceRateAsync(AccountingDbContext db, long balanceId, CancellationToken ct)
    {
        var balance = await db.Unscoped<Balance>().FirstOrDefaultAsync(b => b.Id == balanceId, ct)
            ?? throw new MissingAccount("Assignment cleared balance");
        return await RateAsync(db, balance.ExchangeRateId, ct);
    }

    private static async Task<decimal> TransactionRateAsync(AccountingDbContext db, long transactionId, CancellationToken ct)
    {
        var transaction = await db.Unscoped<Transaction>().FirstOrDefaultAsync(t => t.Id == transactionId, ct)
            ?? throw new MissingAccount("Assignment cleared transaction");
        return await RateAsync(db, transaction.ExchangeRateId, ct);
    }
}
