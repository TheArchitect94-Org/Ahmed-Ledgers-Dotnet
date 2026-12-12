using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Accounting.Exceptions;
using Accounting.Models;
using Accounting.Services;
using Accounting.Support;
using Accounting.Entries;
using Accounting.Data;

namespace Accounting.Data.Rules;

internal sealed class BalanceRule : ISaveRule
{
    public bool Applies(EntityEntry entry) => entry.State != EntityState.Deleted && entry.Entity is Balance;

    public Task ApplyAsync(AccountingDbContext db, EntityEntry entry, DateTime now, CancellationToken ct) =>
        ProcessBalanceAsync(db, entry, (Balance)entry.Entity, ct);


    private static readonly EntryKind[] BalanceTypes = [EntryKind.Invoice, EntryKind.Bill, EntryKind.Journal];


    private static async Task ProcessBalanceAsync(AccountingDbContext db, EntityEntry tracked, Balance balance, CancellationToken ct)
    {
        var options = db.AccountingOptions;
        var entity = await db.RequireEntityAsync(balance.EntityId, ct);

        if (balance.ExchangeRateId == 0 && balance.ExchangeRate is null)
        {
            balance.ExchangeRate = await db.FindOrAddDefaultRateAsync(entity, ct);
        }
        else if (balance.ExchangeRate is null)
        {
            balance.ExchangeRate = await db.Unscoped<ExchangeRate>().FirstAsync(r => r.Id == balance.ExchangeRateId, ct);
        }

        if (balance.PeriodId == 0 && balance.Period is null)
        {
            balance.Period = await db.FindOrAddPeriodAsync(DateTime.Now, entity, ct);
        }

        if (balance.BalanceValue < 0)
        {
            throw new NegativeAmount("Balance");
        }

        if (!BalanceTypes.Contains(balance.EntryKind))
        {
            throw new InvalidBalanceEntry(string.Join(", ", BalanceTypes.Select(t => db.AccountingOptions.EntryNames[t])));
        }

        if (!Enum.IsDefined(balance.BalanceType))
        {
            throw new InvalidBalanceType(string.Join(", ", db.AccountingOptions.BalanceNames.Values));
        }

        var account = balance.Account is { } loaded && loaded.Id == balance.AccountId
            ? loaded
            : await db.Unscoped<Account>().FirstAsync(a => a.Id == balance.AccountId, ct);
        if (await AccountRule.HasChildrenAsync(db, account.Id, ct))
        {
            throw new GroupAccount(Labels.Account(options, account, true));
        }

        if (IsIncomeStatementAccount(account.AccountType))
        {
            throw new InvalidAccountClassBalance();
        }

        if (balance.CurrencyId == 0)
        {
            balance.CurrencyId = account.CurrencyId;
        }

        if (options.SingleCurrency.Contains(account.AccountType) && account.CurrencyId != balance.CurrencyId)
        {
            throw new InvalidCurrency("Balance", Labels.Account(db.AccountingOptions, account, true));
        }

        balance.EntryDate = PeriodMath.ToSecond(balance.EntryDate);
        var period = balance.Period ?? await db.Unscoped<Period>().FirstAsync(p => p.Id == balance.PeriodId, ct);

        var dateChanged = tracked.State == EntityState.Added
            || tracked.Property(nameof(Balance.EntryDate)).IsModified
            || tracked.Property(nameof(Balance.PeriodId)).IsModified;
        if (dateChanged && PeriodMath.YearStart(period.CalendarYear, entity.YearStart) < balance.EntryDate && !entity.MidYearBalances)
        {
            throw new InvalidBalanceDate();
        }

        var valueChanged = tracked.State == EntityState.Added || tracked.Property(nameof(Balance.BalanceValue)).IsModified;
        if (period.Status == PeriodStatus.Closed
            && (tracked.State == EntityState.Added || valueChanged || tracked.Property(nameof(Balance.PeriodId)).IsModified))
        {
            throw new ClosedPeriod(period.CalendarYear);
        }

        if (string.IsNullOrEmpty(balance.Number))
        {
            var currency = await db.Unscoped<Currency>().FirstAsync(c => c.Id == balance.CurrencyId, ct);
            balance.Number = $"{balance.AccountId}{currency.CurrencyCode}{period.CalendarYear}";
        }

        // The balance is entered in its own currency and stored in the reporting currency.
        if (valueChanged)
        {
            balance.BalanceValue *= balance.ExchangeRate!.Rate;
        }
    }

    private static bool IsIncomeStatementAccount(AccountType type) =>
        type is AccountType.OperatingRevenue or AccountType.NonOperatingRevenue or AccountType.OperatingExpense
            or AccountType.DirectExpense or AccountType.OverheadExpense or AccountType.OtherExpense;
}
