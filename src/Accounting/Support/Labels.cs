using System.Globalization;
using Accounting.Data;
using Accounting.Models;
using Accounting.Transactions;

namespace Accounting.Support;

/// <summary>
/// The human-readable names of records, as upstream's <c>toString</c> methods give them: an account is named by its
/// type and name when a type is asked for, and a balance by its account and year.
/// </summary>
public static class Labels
{
    /// <summary>The name of an account type (for example <c>Operating Revenue</c>).</summary>
    public static string AccountType(AccountingOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The name of a transaction type (for example <c>Client Invoice</c>).</summary>
    public static string TransactionType(AccountingOptions options, TransactionType type) =>
        options.TransactionNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The names of several account types, in the order given.</summary>
    public static IReadOnlyList<string> AccountTypes(AccountingOptions options, IEnumerable<AccountType> types) =>
        types.Select(type => AccountType(options, type)).ToList();

    /// <summary>The names of several transaction types, in the order given.</summary>
    public static IReadOnlyList<string> TransactionTypes(AccountingOptions options, IEnumerable<TransactionType> types) =>
        types.Select(type => TransactionType(options, type)).ToList();

    /// <summary>The name of a balance type (for example <c>Debit</c>).</summary>
    public static string BalanceType(AccountingOptions options, EntryType type) =>
        options.BalanceNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The names of several balance types, in the order given.</summary>
    public static IReadOnlyList<string> BalanceTypes(AccountingOptions options, IEnumerable<EntryType> types) =>
        types.Select(type => BalanceType(options, type)).ToList();

    /// <summary>The class that records transactions of a type (for example <see cref="CashSale"/> for <c>CS</c>).</summary>
    public static Type TransactionClass(TransactionType type) => type switch
    {
        Accounting.TransactionType.CS => typeof(CashSale),
        Accounting.TransactionType.IN => typeof(ClientInvoice),
        Accounting.TransactionType.CN => typeof(CreditNote),
        Accounting.TransactionType.RC => typeof(ClientReceipt),
        Accounting.TransactionType.CP => typeof(CashPurchase),
        Accounting.TransactionType.BL => typeof(SupplierBill),
        Accounting.TransactionType.DN => typeof(DebitNote),
        Accounting.TransactionType.PY => typeof(SupplierPayment),
        Accounting.TransactionType.CE => typeof(ContraEntry),
        Accounting.TransactionType.JN => typeof(JournalEntry),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "There is no transaction class for this type."),
    };

    /// <summary>The account's name, or <c>Type: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Account(AccountingOptions options, Account account, bool withType = false) =>
        withType ? $"{AccountType(options, account.AccountType)}: {account.Name}" : account.Name;

    /// <summary>
    /// A balance's description: its account and the year of its reporting period. With <paramref name="withType"/> it
    /// starts with the balance type, as in <c>Debit Balance: Name for year 2026</c>.
    /// </summary>
    public static string Balance(AccountingOptions options, Account account, int calendarYear, EntryType balanceType, bool withType = false)
    {
        var description = $"{Account(options, account)} for year {calendarYear}";
        if (!withType)
        {
            return description;
        }

        var typeLabel = options.BalanceNames.TryGetValue(balanceType, out var label) ? label : balanceType.ToString();
        return $"{typeLabel} Balance: {description}";
    }

    /// <summary>The configured label of a reporting period status (for example <c>Adjusting</c>).</summary>
    public static string PeriodStatus(AccountingOptions options, PeriodStatus status) =>
        options.ReportingPeriodStatusNames.TryGetValue(status, out var label) ? label : status.ToString();

    /// <summary>The category's name, or <c>Type Category: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Category(AccountingOptions options, Category category, bool withType = false) =>
        withType ? $"{AccountType(options, category.CategoryType)} Category: {category.Name}" : category.Name;

    /// <summary>The currency's name and code, or <c>Currency: name (code)</c> when <paramref name="withType"/> is set.</summary>
    public static string Currency(Currency currency, bool withType = false)
    {
        var label = $"{currency.Name} ({currency.CurrencyCode})";
        return withType ? $"Currency: {label}" : label;
    }

    /// <summary>
    /// An exchange rate's description: its rate to two decimals, the currency it is for, and the date it is valid from. With
    /// <paramref name="withType"/> it starts with <c>ExchangeRate: </c>.
    /// </summary>
    public static string ExchangeRate(ExchangeRate rate, Currency currency, bool withType = false)
    {
        var label = $"{rate.Rate.ToString("N2", CultureInfo.InvariantCulture)} for {Currency(currency)} from {rate.ValidFrom:yyyy-MM-dd}";
        return withType ? $"ExchangeRate: {label}" : label;
    }

    /// <summary>The VAT code's name and code, and its rate to two decimals, as <c>name (code) at 20.00%</c>.</summary>
    public static string Vat(Vat vat, bool withType = false)
    {
        var label = $"{vat.Name} ({vat.Code}) at {vat.Rate.ToString("N2", CultureInfo.InvariantCulture)}%";
        return withType ? $"Vat: {label}" : label;
    }

    /// <summary>
    /// A transaction's description: its number and amount, as <c>IN01/0001 for 100.00</c>. With <paramref name="withType"/> it
    /// starts with the transaction type, as <c>Client Invoice: IN01/0001 for 100.00</c>.
    /// </summary>
    public static string Transaction(AccountingOptions options, Transaction transaction, decimal amount, bool withType = false)
    {
        var description = $"{transaction.TransactionNo} for {amount.ToString("N2", CultureInfo.InvariantCulture)}";
        return withType ? $"{TransactionType(options, transaction.TransactionType)}: {description}" : description;
    }

    /// <summary>
    /// A line item's description: its account and net amount (amount times quantity), as <c>Account for 50</c>. The amount
    /// is written as PHP writes a float. With <paramref name="withType"/> it starts with <c>LineItem: </c>. The account of the
    /// line must be loaded.
    /// </summary>
    public static string LineItem(AccountingOptions options, LineItem lineItem, bool withType = false)
    {
        var label = $"{Account(options, lineItem.Account!)} for {PhpFormat.Float(PhpFormat.ToDouble(lineItem.NetAmount))}";
        return withType ? $"LineItem: {label}" : label;
    }

    /// <summary>
    /// An assignment's description: the number of the transaction it assigns and the assignment date, as
    /// <c>Assigning IN01/0001 on 2026-12-08 00:00:00</c>. With <paramref name="withType"/> it starts with <c>Assignment: </c>.
    /// The transaction must be loaded.
    /// </summary>
    public static string Assignment(Assignment assignment, bool withType = false)
    {
        var label = $"Assigning {assignment.Transaction!.TransactionNo} on {ModelConfiguration.FormatTimestamp(assignment.AssignmentDate)}";
        return withType ? $"Assignment: {label}" : label;
    }

    /// <summary>
    /// A closing rate's description: the calendar year of its reporting period, the currency code and the rate, as
    /// <c>2026 USD at 1.5</c>. The rate is written as PHP writes a float. With <paramref name="withType"/> it starts with
    /// <c>ClosingRate: </c>. The reporting period, exchange rate and its currency must be loaded.
    /// </summary>
    public static string ClosingRate(ClosingRate closingRate, bool withType = false)
    {
        var rate = closingRate.ExchangeRate!;
        var label = $"{closingRate.ReportingPeriod!.CalendarYear} {rate.Currency!.CurrencyCode} at {PhpFormat.Float(PhpFormat.ToDouble(rate.Rate))}";
        return withType ? $"ClosingRate: {label}" : label;
    }

    /// <summary>
    /// A closing transaction's description: the calendar year, then the forex translation transaction's description, as
    /// <c>2026 Forex Translation Transaction IN01/0001 for 100.00</c>. The amount is the transaction's amount, which the
    /// caller reads with <c>GetAmountAsync</c>. With <paramref name="withType"/> it starts with <c>ClosingTransaction: </c>.
    /// The reporting period and transaction must be loaded.
    /// </summary>
    public static string ClosingTransaction(AccountingOptions options, ClosingTransaction closingTransaction, decimal transactionAmount, bool withType = false)
    {
        var label = $"{closingTransaction.ReportingPeriod!.CalendarYear} Forex Translation Transaction "
            + Transaction(options, closingTransaction.Transaction!, transactionAmount);
        return withType ? $"ClosingTransaction: {label}" : label;
    }

    /// <summary>The calendar year of a reporting period, or <c>ReportingPeriod: 2026</c> when <paramref name="withType"/> is set.</summary>
    public static string ReportingPeriod(ReportingPeriod period, bool withType = false)
    {
        var label = period.CalendarYear.ToString(CultureInfo.InvariantCulture);
        return withType ? $"ReportingPeriod: {label}" : label;
    }

    /// <summary>The entity's name, or <c>Entity: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Entity(Entity entity, bool withType = false) =>
        withType ? $"Entity: {entity.Name}" : entity.Name;
}
