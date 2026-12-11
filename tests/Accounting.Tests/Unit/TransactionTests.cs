using Microsoft.EntityFrameworkCore;
using Accounting;
using Accounting.Data;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Transactions;

namespace Accounting.Tests.Unit;

/// <summary>
/// Port of upstream tests/Unit/TransactionTest.php. The transaction is the abstract base of the transaction classes, so the
/// upstream "new Transaction()" cases use a journal entry. The rules that upstream enforces when a line is added (a posted
/// transaction, a main account that is also a line account) are enforced when the transaction is saved here.
/// </summary>
public class TransactionTests
{
    /// <summary>A posted (or saved, when not posted) journal entry on an account, with one line of the amount on a new account.</summary>
    private static async Task<JournalEntry> JournalAsync(Harness h, Account account, decimal amount, bool credited = true, bool post = true)
    {
        var journal = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", Credited = credited };
        journal.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), amount));
        if (post)
        {
            await h.Db.PostAsync(journal);
        }
        else
        {
            h.Db.Transactions.Add(journal);
            await h.Db.SaveChangesAsync();
        }

        return journal;
    }

    /// <summary>A VAT code with the given name and code, at a rate, with its control account.</summary>
    private static async Task<Vat> NamedVatAsync(Harness h, decimal rate, string code, string name)
    {
        var control = await h.AccountAsync(AccountType.Control);
        var vat = new Vat { Name = name, Code = code, Rate = rate, AccountId = control.Id };
        h.Db.Vats.Add(vat);
        await h.Db.SaveChangesAsync();
        return vat;
    }

    /// <summary>Assigns an amount of a transaction against a cleared transaction, saved as the upstream factory does.</summary>
    private static async Task AssignAsync(Harness h, Transaction transaction, Transaction cleared, decimal amount)
    {
        h.Db.Assignments.Add(new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = transaction.Id,
            ClearedId = cleared.Id,
            ClearedType = ClearableType.Transaction,
            Amount = amount,
        });
        await h.Db.SaveChangesAsync();
    }

    /// <summary>Another entity with a reporting currency and a current reporting period, set up with nobody logged in.</summary>
    private static async Task<Entity> OtherEntityAsync(Harness h)
    {
        await using var anonymous = h.AnonymousDb();
        var other = new Entity { Name = "Other entity" };
        anonymous.Entities.Add(other);
        await anonymous.SaveChangesAsync();

        var currency = new Currency { Name = "Other currency", CurrencyCode = "OTH", EntityId = other.Id };
        anonymous.Currencies.Add(currency);
        await anonymous.SaveChangesAsync();
        other.CurrencyId = currency.Id;
        await anonymous.SaveChangesAsync();

        anonymous.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = DateTime.Now.Year, PeriodCount = 1, EntityId = other.Id });
        await anonymous.SaveChangesAsync();
        return other;
    }

    [Fact]
    public async Task TransactionRelationships()
    {
        await using var h = await Harness.CreateAsync();
        var currency = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(1m, currency);
        var account = await h.AccountAsync(AccountType.OperatingExpense);

        var transaction = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
        };
        transaction.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 100m));
        await h.Db.PostAsync(transaction);

        var cleared = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "cleared",
            Credited = false,
            CurrencyId = currency.Id,
            ExchangeRateId = rate.Id,
        };
        cleared.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 50m));
        await h.Db.PostAsync(cleared);

        for (var i = 0; i < 5; i++)
        {
            await AssignAsync(h, transaction, cleared, 10m);
        }

        var loaded = await h.Db.Transactions
            .Include(t => t.Currency)
            .Include(t => t.Account)
            .Include(t => t.ExchangeRate)
            .SingleAsync(t => t.Id == transaction.Id);
        Assert.Equal(currency.Name, loaded.Currency!.Name);
        Assert.Equal(account.Name, loaded.Account!.Name);
        Assert.Equal(rate.Rate, loaded.ExchangeRate!.Rate);
        Assert.Equal(account.Id, (await h.Db.Ledgers.Where(l => l.TransactionId == transaction.Id).OrderBy(l => l.Id).FirstAsync()).PostAccountId);
        Assert.Equal(5, await h.Db.Assignments.CountAsync(a => a.TransactionId == transaction.Id));

        var amount = await h.Db.GetAmountAsync(transaction);
        Assert.Equal($"Journal Entry: {transaction.TransactionNo} for 100.00", Labels.Transaction(h.Options, loaded, amount, withType: true));
        Assert.Equal($"{transaction.TransactionNo} for 100.00", Labels.Transaction(h.Options, loaded, amount));
    }

    [Fact]
    public async Task TransactionEntityScope()
    {
        await using var h = await Harness.CreateAsync();
        var other = await OtherEntityAsync(h);

        // Three journal entries saved for the other entity, which has its own account in its own currency
        await using var otherDb = h.ContextFor(other.Id);
        var account = new Account { Name = "Other bank", AccountType = AccountType.Bank, CurrencyId = other.CurrencyId!.Value, EntityId = other.Id };
        otherDb.Accounts.Add(account);
        await otherDb.SaveChangesAsync();
        for (var i = 0; i < 3; i++)
        {
            otherDb.Transactions.Add(new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal", EntityId = other.Id });
        }

        await otherDb.SaveChangesAsync();

        Assert.Equal(3, await otherDb.Transactions.CountAsync());
        Assert.Equal(0, await h.Db.Transactions.CountAsync());
    }

    [Fact]
    public async Task TransactionRecycling()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var account = await h.AccountAsync(AccountType.Bank);
        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };
        var line = Harness.LineItem(await h.AccountAsync(AccountType.Control), 50m);
        line.AddVat(await h.VatAsync(0m));
        transaction.AddLineItem(line);
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();

        db.Remove(transaction);
        await db.SaveChangesAsync();

        var recycled = await db.RecycledObjects.SingleAsync();
        Assert.Equal(transaction.Id, recycled.RecyclableId);
        Assert.Equal(typeof(JournalEntry).FullName, recycled.RecyclableType);

        Assert.True(await db.RestoreAsync(transaction));
        Assert.Empty(await db.RecycledObjects.ToListAsync());
        Assert.Null(transaction.DeletedAt);

        // Force delete: the transaction is destroyed, and cannot be restored
        await db.ForceDeleteAsync(transaction);
        Assert.Empty(await db.Transactions.ToListAsync());
        Assert.Equal(1, await db.Transactions.IgnoreQueryFilters().CountAsync());
        Assert.NotNull(transaction.DeletedAt);
        Assert.NotNull(transaction.DestroyedAt);
        Assert.False(await db.RestoreAsync(transaction));

        // A posted transaction cannot be deleted
        var posted = await JournalAsync(h, account, 50m);
        db.Remove(posted);
        var error = await Assert.ThrowsAsync<PostedTransaction>(() => db.SaveChangesAsync());
        Assert.Equal("Cannot delete a posted Transaction", error.Message);
    }

    [Fact]
    public async Task TransactionDestroying()
    {
        await using var h = await Harness.CreateAsync();
        var posted = await JournalAsync(h, await h.AccountAsync(AccountType.Bank), 50m);

        var error = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.ForceDeleteAsync(posted));
        Assert.Equal("Cannot delete a posted Transaction", error.Message);
    }

    [Fact]
    public async Task TransactionClassmap()
    {
        await using var h = await Harness.CreateAsync();
        var model = h.Db.Model;

        // The stored transaction type is the discriminator of each class
        Assert.Equal("CS", model.FindEntityType(typeof(CashSale))!.GetDiscriminatorValue());
        Assert.Equal("IN", model.FindEntityType(typeof(ClientInvoice))!.GetDiscriminatorValue());
    }

    [Fact]
    public async Task TransactionNumbers()
    {
        await using var h = await Harness.CreateAsync();
        var receivable = await h.AccountAsync(AccountType.Receivable);

        var first = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        h.Db.Transactions.Add(first);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{h.Period.PeriodCount}/0001", first.TransactionNo);

        var second = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now, Narration = "invoice" };
        h.Db.Transactions.Add(second);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{h.Period.PeriodCount}/0002", second.TransactionNo);

        // A transaction in the next year is numbered in that year's period
        var next = new ReportingPeriod { CalendarYear = DateTime.Now.Year + 1, PeriodCount = 2, EntityId = h.Entity.Id };
        h.Db.ReportingPeriods.Add(next);
        await h.Db.SaveChangesAsync();

        var third = new ClientInvoice { AccountId = receivable.Id, TransactionDate = DateTime.Now.AddYears(1), Narration = "invoice" };
        h.Db.Transactions.Add(third);
        await h.Db.SaveChangesAsync();
        Assert.Equal($"IN0{next.PeriodCount}/0001", third.TransactionNo);
    }

    [Fact]
    public async Task TransactionLineItems()
    {
        await using var h = await Harness.CreateAsync();
        var db = h.Db;
        var transaction = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Receivable)).Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
        };
        Assert.Empty(transaction.GetLineItems());

        var lineItem = Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 50m);
        db.LineItems.Add(lineItem);
        await db.SaveChangesAsync();

        // A line item is added once
        Assert.True(transaction.AddLineItem(lineItem));
        Assert.False(transaction.AddLineItem(lineItem));
        Assert.Equal(new[] { lineItem.Id }, transaction.GetLineItems().Select(l => l.Id).ToArray());

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        var saved = await db.Transactions.Include(t => t.LineItems).SingleAsync(t => t.Id == transaction.Id);
        Assert.Equal(lineItem.Id, saved.GetLineItems()[0].Id);

        Assert.False(saved.AddLineItem(lineItem));
        await db.SaveChangesAsync();
        saved = await db.Transactions.Include(t => t.LineItems).SingleAsync(t => t.Id == transaction.Id);
        Assert.Equal(lineItem.Id, saved.GetLineItems()[0].Id);

        saved.RemoveLineItem(lineItem);
        Assert.Empty(saved.GetLineItems());

        // A line item of a posted transaction cannot be removed
        saved.AddLineItem(lineItem);
        await db.PostAsync(saved);
        var posted = await db.LineItems.Include(l => l.Ledgers).SingleAsync(l => l.Id == lineItem.Id);
        var error = Assert.Throws<PostedTransaction>(() => saved.RemoveLineItem(posted));
        Assert.Equal("Cannot remove LineItems from a posted Transaction", error.Message);
    }

    [Fact]
    public async Task Vat()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var export = await NamedVatAsync(h, 10m, "E", "Export 10%");
        var local = await NamedVatAsync(h, 5m, "L", "Local 5%");

        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var first = Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 20m);
        first.AddVat(export);
        h.Db.LineItems.Add(first);
        await h.Db.SaveChangesAsync();
        transaction.AddLineItem(first);

        var second = Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 100m);
        second.AddVat(local);
        h.Db.LineItems.Add(second);
        await h.Db.SaveChangesAsync();
        transaction.AddLineItem(second);

        await h.Db.PostAsync(transaction);

        var vat = await h.Db.GetVatAsync(transaction);
        Assert.Equal(3, vat.Count);
        Assert.Equal(7m, vat["total"]);
        Assert.Equal(2m, vat["E"]);
        Assert.Equal(5m, vat["L"]);
    }

    [Fact]
    public async Task UnpostedTransactionAssigned()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 125m, credited: false, post: false);
        var cleared = await JournalAsync(h, account, 100m, post: false);

        var error = await Assert.ThrowsAsync<UnpostedAssignment>(() => h.Db.AddAssignedAsync(transaction, cleared.Id, 100m));
        Assert.Equal("An Unposted Transaction cannot be Assigned or Cleared", error.Message);
    }

    [Fact]
    public async Task AssignedTransactions()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 125m, credited: false);
        var cleared = await JournalAsync(h, account, 100m);
        var cleared2 = await JournalAsync(h, account, 100m);

        Assert.Empty(transaction.Assigned);
        await h.Db.AddAssignedAsync(transaction, cleared.Id, 50m);
        await h.Db.AddAssignedAsync(transaction, cleared.Id, 100m);
        await h.Db.AddAssignedAsync(transaction, cleared2.Id, 15m);
        Assert.Equal(new[] { (cleared.Id, 50m), (cleared2.Id, 15m) }, transaction.Assigned);

        await h.Db.ProcessAssignedAsync(transaction);

        Assert.Equal(60m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));
        Assert.Equal(15m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared2.Id));
    }

    [Fact]
    public async Task AssignedTransactionsUnderclearance()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 125m, credited: false);
        var cleared = await JournalAsync(h, account, 100m);
        var cleared2 = await JournalAsync(h, account, 100m);
        var cleared3 = await JournalAsync(h, account, 100m);

        await h.Db.AddAssignedAsync(transaction, cleared.Id, 100m);
        await h.Db.AddAssignedAsync(transaction, cleared2.Id, 100m);
        await h.Db.AddAssignedAsync(transaction, cleared3.Id, 100m);

        // The second is capped at what is left of the transaction, and the third is not staged at all
        Assert.Equal(new[] { (cleared.Id, 100m), (cleared2.Id, 25m) }, transaction.Assigned);
    }

    [Fact]
    public async Task MissingTransactionLineItems()
    {
        await using var h = await Harness.CreateAsync();
        var transaction = new JournalEntry { AccountId = (await h.AccountAsync(AccountType.Bank)).Id, TransactionDate = DateTime.Now };

        var error = await Assert.ThrowsAsync<MissingLineItem>(() => h.Db.PostAsync(transaction));
        Assert.Equal("A Transaction must have at least one LineItem to be posted", error.Message);
    }

    [Fact]
    public async Task ClosedReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var date = DateTime.Now.AddYears(-5);
        h.Db.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Closed, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        var transaction = new JournalEntry { AccountId = (await h.AccountAsync(AccountType.Bank)).Id, TransactionDate = date };
        h.Db.Transactions.Add(transaction);

        var error = await Assert.ThrowsAsync<ClosedReportingPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal($"Transaction cannot be saved because the Reporting Period for {date.Year} is closed", error.Message);
    }

    [Fact]
    public async Task AdjustingReportingPeriod()
    {
        await using var h = await Harness.CreateAsync();
        var date = DateTime.Now.AddYears(-3);
        h.Db.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Adjusting, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        // Only journal entries can be saved to an adjusting period. The message names the journal entry type by its configured label.
        var invoice = new ClientInvoice { AccountId = (await h.AccountAsync(AccountType.Receivable)).Id, TransactionDate = date };
        h.Db.Transactions.Add(invoice);

        var error = await Assert.ThrowsAsync<AdjustingReportingPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Only Journal Entry Transactions can be posted to a reporting period whose status is ADJUSTING", error.Message);
    }

    [Fact]
    public void EntrySideIsFixedByTheTransactionTypeExceptForJournalEntries()
    {
        // A value given for a type with a fixed side is ignored, as it is when the reference library builds the record
        Assert.False(new ClientInvoice { Credited = true }.Credited);
        Assert.True(new CreditNote { Credited = false }.Credited);
        Assert.False(new CashSale { Credited = true }.Credited);
        Assert.True(new SupplierBill { Credited = false }.Credited);

        // A journal entry chooses its side
        Assert.True(new JournalEntry().Credited);
        Assert.False(new JournalEntry { Credited = false }.Credited);
    }

    [Fact]
    public async Task AdjustingReportingPeriodNamesTheConfiguredJournalEntryLabel()
    {
        await using var h = await Harness.CreateAsync(options => options.TransactionNames[TransactionType.JN] = "Adjusting Journal");
        var date = DateTime.Now.AddYears(-3);
        h.Db.ReportingPeriods.Add(new ReportingPeriod { CalendarYear = date.Year, PeriodCount = 1, Status = PeriodStatus.Adjusting, EntityId = h.Entity.Id });
        await h.Db.SaveChangesAsync();

        h.Db.Transactions.Add(new ClientInvoice { AccountId = (await h.AccountAsync(AccountType.Receivable)).Id, TransactionDate = date });

        var error = await Assert.ThrowsAsync<AdjustingReportingPeriod>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Only Adjusting Journal Transactions can be posted to a reporting period whose status is ADJUSTING", error.Message);
    }

    [Fact]
    public async Task PostedTransactionRemoveOrAddLineItem()
    {
        await using var h = await Harness.CreateAsync();
        var reconciliation = await h.AccountAsync(AccountType.Reconciliation);
        var transaction = new JournalEntry { AccountId = (await h.AccountAsync(AccountType.Reconciliation)).Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var lineItem = Harness.LineItem(reconciliation, 100m);
        lineItem.AddVat(await h.VatAsync(16m));
        h.Db.LineItems.Add(lineItem);
        await h.Db.SaveChangesAsync();
        transaction.AddLineItem(lineItem);
        await h.Db.PostAsync(transaction);

        var loaded = await h.Db.LineItems.Include(l => l.Ledgers).SingleAsync(l => l.Id == lineItem.Id);
        var removeError = Assert.Throws<PostedTransaction>(() => transaction.RemoveLineItem(loaded));
        Assert.Equal("Cannot remove LineItems from a posted Transaction", removeError.Message);

        // A line added to a posted transaction is rejected when it is saved
        var added = Harness.LineItem(reconciliation, 100m);
        h.Db.LineItems.Add(added);
        await h.Db.SaveChangesAsync();
        transaction.AddLineItem(added);
        var addError = await Assert.ThrowsAsync<PostedTransaction>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Cannot add LineItem to a posted Transaction", addError.Message);
    }

    [Fact]
    public async Task RedundantTransaction()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Reconciliation);
        var transaction = new JournalEntry { AccountId = account.Id, TransactionDate = DateTime.Now, Narration = "journal" };

        var lineItem = Harness.LineItem(account, 100m);
        lineItem.AddVat(await h.VatAsync(16m));
        h.Db.LineItems.Add(lineItem);
        await h.Db.SaveChangesAsync();
        h.Db.Transactions.Add(transaction);
        transaction.AddLineItem(lineItem);

        // The main account cannot also be a line account. The check runs when the transaction is saved.
        var error = await Assert.ThrowsAsync<RedundantTransaction>(() => h.Db.SaveChangesAsync());
        Assert.Equal("A Transaction Main Account cannot be one of the Line Item Accounts", error.Message);
    }

    [Fact]
    public async Task HangingClearances()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 50m);
        var cleared = await JournalAsync(h, account, 50m, credited: false);
        await AssignAsync(h, transaction, cleared, 50m);

        // The transaction that clears another cannot be deleted while the clearance stands
        h.Db.Remove(transaction);

        var error = await Assert.ThrowsAsync<HangingClearances>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Transaction cannot be deleted because it has been used to to Clear other Transactions", error.Message);
    }

    [Fact]
    public async Task ResetAssignment()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 125m);
        var cleared = await JournalAsync(h, account, 100m, credited: false);

        var assignment = new Assignment
        {
            EntityId = h.Entity.Id,
            AssignmentDate = DateTime.Now,
            TransactionId = transaction.Id,
            ClearedId = cleared.Id,
            ClearedType = ClearableType.Transaction,
            Amount = 50m,
        };
        h.Db.Assignments.Add(assignment);
        await h.Db.SaveChangesAsync();

        Assert.Equal(75m, await h.Db.GetBalanceAsync(transaction));
        Assert.Equal(50m, await h.Db.GetClearedAmountAsync(ClearableType.Transaction, cleared.Id));

        h.Db.Remove(assignment);
        await h.Db.SaveChangesAsync();

        Assert.Equal(125m, await h.Db.GetBalanceAsync(transaction));
    }

    [Fact]
    public async Task IntegrityCheck()
    {
        await using var h = await Harness.CreateAsync();
        var invoice = new ClientInvoice
        {
            AccountId = (await h.AccountAsync(AccountType.Receivable)).Id,
            TransactionDate = DateTime.Now,
            Narration = "invoice",
        };
        invoice.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingRevenue), 125m));
        await h.Db.PostAsync(invoice);

        Assert.Equal(125m, await h.Db.GetAmountAsync(invoice));
        Assert.True(await h.Db.HasIntegrityAsync(invoice.Id));

        // Change the amounts of the transaction's ledger rows behind the library's back
        await h.Db.Ledgers.Where(l => l.TransactionId == invoice.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Amount, 100m));

        Assert.Equal(100m, await h.Db.GetAmountAsync(invoice));
        Assert.False(await h.Db.HasIntegrityAsync(invoice.Id));
    }

    [Fact]
    public Task TransactionTypeNames()
    {
        var options = new AccountingOptions();
        Assert.Equal(new[] { "Client Invoice", "Cash Sale" }, new[] { TransactionType.IN, TransactionType.CS }.Select(t => Labels.TransactionType(options, t)));
        return Task.CompletedTask;
    }

    [Fact]
    public async Task TransactionPredicates()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var transaction = await JournalAsync(h, account, 125m);
        var cleared = await JournalAsync(h, account, 100m, credited: false);

        Assert.True(await h.Db.IsAssignableAsync(transaction));
        Assert.True(await h.Db.IsClearableAsync(transaction));
        Assert.True(await h.Db.IsAssignableAsync(cleared));
        Assert.True(await h.Db.IsClearableAsync(cleared));

        await AssignAsync(h, transaction, cleared, 50m);

        Assert.True(await h.Db.IsAssignableAsync(transaction));
        Assert.False(await h.Db.IsClearableAsync(transaction));
        Assert.False(await h.Db.IsAssignableAsync(cleared));
        Assert.True(await h.Db.IsClearableAsync(cleared));
    }

    [Fact]
    public async Task InvalidTransactionDate()
    {
        await using var h = await Harness.CreateAsync();
        var transaction = new JournalEntry
        {
            AccountId = (await h.AccountAsync(AccountType.Bank)).Id,
            TransactionDate = new DateTime(DateTime.Now.Year, 1, 1),
        };
        h.Db.Transactions.Add(transaction);

        var error = await Assert.ThrowsAsync<InvalidTransactionDate>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Transaction date cannot be at the beginning of the first day of the Reporting Period. Use a Balance object instead", error.Message);
    }

    [Fact]
    public async Task InvalidTransactionCurrency()
    {
        await using var h = await Harness.CreateAsync();
        var euros = await h.CurrencyAsync("EUR");
        var account = await h.AccountAsync(AccountType.Bank, "Test Savings and Loan", currency: euros);
        var dollars = await h.CurrencyAsync("USD");
        var rate = await h.ExchangeRateAsync(1m, dollars);

        var journal = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            CurrencyId = dollars.Id,
            ExchangeRateId = rate.Id,
        };
        h.Db.Transactions.Add(journal);

        var error = await Assert.ThrowsAsync<InvalidCurrency>(() => h.Db.SaveChangesAsync());
        Assert.Equal("Transaction Currency must be the same as the Bank: Test Savings and Loan Account Currency", error.Message);
    }

    [Fact]
    public Task InvalidTransactionType()
    {
        // The type of a transaction is the class it is saved as, so there is no attribute to edit. The rule is checked as
        // the model has it: the type is read only.
        var property = typeof(Transaction).GetProperty(nameof(Transaction.TransactionType));
        Assert.NotNull(property);
        Assert.Null(property.SetMethod);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task TransactionAttachments()
    {
        await using var h = await Harness.CreateAsync();
        var account = await h.AccountAsync(AccountType.Receivable);
        var category = new Category { Name = "Bank attachments", CategoryType = AccountType.Bank, EntityId = h.Entity.Id };
        h.Db.Categories.Add(category);
        await h.Db.SaveChangesAsync();

        var transaction = new JournalEntry
        {
            AccountId = account.Id,
            TransactionDate = DateTime.Now,
            Narration = "journal",
            AttachmentType = typeof(Category).FullName,
            AttachmentId = category.Id,
        };
        transaction.AddLineItem(Harness.LineItem(await h.AccountAsync(AccountType.OperatingExpense), 125m));
        await h.Db.SaveChangesAsync();
        await h.Db.Entry(transaction).ReloadAsync();

        var attachment = Assert.IsType<Category>(await h.Db.GetAttachmentAsync(transaction));
        Assert.Equal(category.Id, attachment.Id);
        Assert.Equal(category.Name, attachment.Name);
    }
}
