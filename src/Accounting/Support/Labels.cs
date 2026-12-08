using System.Globalization;
using Accounting.Models;

namespace Accounting.Support;

/// <summary>
/// The human-readable names of records, as the Laravel package's <c>toString</c> methods give them: an account is named by its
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
    /// A line item's description: its account and amount, as <c>Account for 50</c>. With <paramref name="withType"/> it starts
    /// with <c>LineItem: </c>. The account of the line must be loaded.
    /// </summary>
    public static string LineItem(AccountingOptions options, LineItem lineItem, bool withType = false)
    {
        var label = $"{Account(options, lineItem.Account!)} for {lineItem.Amount.ToString("0.##", CultureInfo.InvariantCulture)}";
        return withType ? $"LineItem: {label}" : label;
    }

    /// <summary>The entity's name, or <c>Entity: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Entity(Entity entity, bool withType = false) =>
        withType ? $"Entity: {entity.Name}" : entity.Name;
}
