using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Feature;

/// <summary>
/// Port of upstream tests/Feature/AuditBalancesTest.php. The console-command tests run the library queries the
/// <c>accounting:audit-balances</c> command reports (<see cref="BalanceAudit"/>), since the command prints them and writes nothing.
/// </summary>
public class AuditBalancesTests
{
    /// <summary>An opening balance of 10 in a new foreign currency, at the rate, dated the start of the current year.</summary>
    private static async Task<Balance> BalanceAsync(Harness h, AccountingDbContext db, decimal rate)
    {
        var currency = await h.CurrencyAsync(context: db);
        var account = await h.AccountAsync(AccountType.Receivable, currency: currency, context: db);
        var exchangeRate = await h.ExchangeRateAsync(rate, currency, context: db);
        var balance = new Balance
        {
            AccountId = account.Id,
            CurrencyId = currency.Id,
            ExchangeRateId = exchangeRate.Id,
            ReportingPeriodId = h.Period.Id,
            TransactionDate = new DateTime(DateTime.Now.Year, 1, 1),
            Reference = "opening",
            BalanceType = EntryType.Debit,
            BalanceValue = 10m,
        };
        db.Balances.Add(balance);
        await db.SaveChangesAsync();
        return balance;
    }

    /// <summary>Sets the balance's creation and update times to a later date, as a save after its creation would.</summary>
    private static async Task SaveLaterAsync(AccountingDbContext db, Balance balance) =>
        await db.Unscoped<Balance>()
            .Where(b => b.Id == balance.Id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(b => b.CreatedAt, new DateTime(2025, 3, 10, 9, 0, 0))
                .SetProperty(b => b.UpdatedAt, new DateTime(2025, 4, 10, 9, 0, 0)));

    /// <summary>
    /// An invoice of 100 cleared by a receipt, with the assignment's amount raised by <paramref name="overBy"/> afterwards, as
    /// the versions before 7.1.1 could leave it.
    /// </summary>
    private static async Task<Transaction> ClearInvoiceAsync(Harness h, AccountingDbContext db, decimal overBy)
    {
        var client = await h.AccountAsync(AccountType.Receivable, context: db);
        var invoice = new ClientInvoice { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue, context: db), 100m));
        await db.PostAsync(invoice);

        var receipt = new ClientReceipt { AccountId = client.Id, TransactionDate = DateTime.Now, Narration = "receipt" };
        receipt.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.Bank, context: db), 200m));
        await db.PostAsync(receipt);

        var assignment = new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = receipt.Id,
            ClearedId = invoice.Id,
            ClearedType = ClearableType.Transaction,
            Amount = 100m,
        };
        db.Assignments.Add(assignment);
        await db.SaveChangesAsync();

        await db.Unscoped<Assignment>()
            .Where(a => a.Id == assignment.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Amount, 100m + overBy));

        return await db.Unscoped<Transaction>().FirstAsync(t => t.Id == invoice.Id);
    }

    [Fact]
    public async Task CompoundedCandidates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var balance = await BalanceAsync(h, db, 110m);
        await SaveLaterAsync(db, balance);

        var candidates = await db.CompoundedCandidatesAsync();

        Assert.Single(candidates);
        Assert.Equal(balance.Id, candidates[0].Id);
    }

    [Fact]
    public async Task BalancesThatAreNotCandidates()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;

        // Never saved again
        await BalanceAsync(h, db, 110m);

        // A rate of 1 leaves the amount the same
        await SaveLaterAsync(db, await BalanceAsync(h, db, 1m));

        Assert.Empty(await db.CompoundedCandidatesAsync());
    }

    [Fact]
    public async Task OverCleared()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var invoice = await ClearInvoiceAsync(h, db, 0.9m);

        var findings = await db.OverClearedAsync();

        Assert.Single(findings);
        Assert.Equal(invoice.Id, findings[0].Id);
        Assert.Equal(100m, findings[0].Amount);
        Assert.Equal(100.9m, findings[0].Cleared);
    }

    [Fact]
    public async Task FullyClearedIsNotFound()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        await ClearInvoiceAsync(h, db, 0m);

        Assert.Empty(await db.OverClearedAsync());
    }

    /// <summary>
    /// The audit only reports: it runs both queries and writes nothing. The library calls stand in for the console command, and
    /// the stored balance and the cleared amount are checked as the upstream test does.
    /// </summary>
    [Fact]
    public async Task CommandChangesNothing()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var balance = await BalanceAsync(h, db, 110m);
        await SaveLaterAsync(db, balance);
        var invoice = await ClearInvoiceAsync(h, db, 0.9m);

        Assert.Single(await db.CompoundedCandidatesAsync());
        Assert.Single(await db.OverClearedAsync());

        var stored = await db.Unscoped<Balance>().AsNoTracking().FirstAsync(b => b.Id == balance.Id);
        Assert.Equal(1100m, stored.BalanceValue);
        Assert.Equal(100.9m, await db.GetClearedAmountAsync(ClearableType.Transaction, invoice.Id));
    }

    /// <summary>
    /// Nothing to review on an empty ledger. An unknown Entity is refused, and with nobody logged in the audit still runs
    /// across every Entity.
    /// </summary>
    [Fact]
    public async Task CommandOptions()
    {
        await using var h = await Harness.CreateAsync();

        Assert.Empty(await h.Db.CompoundedCandidatesAsync());
        Assert.Empty(await h.Db.OverClearedAsync());
        await Assert.ThrowsAsync<MissingEntity>(() => h.Db.RequireEntityAsync(999999));

        var balance = await BalanceAsync(h, h.Db, 110m);
        await SaveLaterAsync(h.Db, balance);

        var anonymous = h.AnonymousDb();
        var candidates = await anonymous.CompoundedCandidatesAsync();

        Assert.Single(candidates);
        Assert.Equal(balance.Id, candidates[0].Id);
        Assert.Equal(1100m, (await anonymous.Unscoped<Balance>().AsNoTracking().FirstAsync(b => b.Id == balance.Id)).BalanceValue);
    }
}
