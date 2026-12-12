using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Entries;

namespace Ahmed.Ledgers.Support;

public static class Labels
{
    /// <summary>The name of an account type (for example <c>Operating Revenue</c>).</summary>
    public static string AccountType(LedgerOptions options, AccountType type) =>
        options.AccountNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The name of an entry kind (for example <c>Client Invoice</c>).</summary>
    public static string EntryKind(LedgerOptions options, EntryKind type) =>
        options.EntryNames.TryGetValue(type, out var label) ? label : Ahmed.Ledgers.EntryKinds.Code(type);

    /// <summary>The names of several account types, in the order given.</summary>
    public static IReadOnlyList<string> AccountTypes(LedgerOptions options, IEnumerable<AccountType> types) =>
        types.Select(type => AccountType(options, type)).ToList();

    /// <summary>The names of several entry kinds, in the order given.</summary>
    public static IReadOnlyList<string> EntryKinds(LedgerOptions options, IEnumerable<EntryKind> types) =>
        types.Select(type => EntryKind(options, type)).ToList();

    /// <summary>The name of a balance type (for example <c>Debit</c>).</summary>
    public static string BalanceType(LedgerOptions options, Side type) =>
        options.BalanceNames.TryGetValue(type, out var label) ? label : type.ToString();

    /// <summary>The names of several balance types, in the order given.</summary>
    public static IReadOnlyList<string> BalanceTypes(LedgerOptions options, IEnumerable<Side> types) =>
        types.Select(type => BalanceType(options, type)).ToList();

    /// <summary>The account's name, or <c>Type: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Account(LedgerOptions options, Account account, bool withType = false) =>
        withType ? $"{AccountType(options, account.AccountType)}: {account.Name}" : account.Name;

    /// <summary>A cost centre's code and name, for example <c>CC1: Head office</c>.</summary>
    /// <summary>The document's kind and number, or its kind and id when it has no number.</summary>
    public static string SourceDocument(SourceDocument document) =>
        string.IsNullOrWhiteSpace(document.Number) ? $"{document.Kind} document {document.Id}" : $"{document.Kind} {document.Number}";

    public static string CostCentre(CostCentre costCentre) =>
        string.IsNullOrEmpty(costCentre.Name) ? costCentre.Code : costCentre.Code + ": " + costCentre.Name;

    /// <summary>A party's code and name, for example <c>P1: Acme Ltd</c>.</summary>
    public static string Party(Party party) =>
        string.IsNullOrEmpty(party.Name) ? party.Code : party.Code + ": " + party.Name;

    /// <summary>A balance's description: its account and the year of its period.</summary>
    public static string Balance(LedgerOptions options, Account account, int calendarYear, Side balanceType, bool withType = false)
    {
        var description = $"{Account(options, account)} for year {calendarYear}";
        if (!withType)
        {
            return description;
        }

        var typeLabel = options.BalanceNames.TryGetValue(balanceType, out var label) ? label : balanceType.ToString();
        return $"{typeLabel} Balance: {description}";
    }

    /// <summary>The configured label of a period status (for example <c>Adjusting</c>).</summary>
    public static string PeriodStatus(LedgerOptions options, PeriodStatus status) =>
        options.PeriodStatusNames.TryGetValue(status, out var label) ? label : status.ToString();

    /// <summary>The category's name, or <c>Type Category: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Category(LedgerOptions options, Category category, bool withType = false) =>
        withType ? $"{AccountType(options, category.CategoryType)} Category: {category.Name}" : category.Name;

    /// <summary>The currency's name and code, or <c>Currency: name (code)</c> when <paramref name="withType"/> is set.</summary>
    public static string Currency(Currency currency, bool withType = false)
    {
        var label = $"{currency.Name} ({currency.CurrencyCode})";
        return withType ? $"Currency: {label}" : label;
    }

    /// <summary>An exchange rate's description.</summary>
    public static string ExchangeRate(ExchangeRate rate, Currency currency, bool withType = false)
    {
        var label = $"{rate.Rate.ToString("N2", CultureInfo.InvariantCulture)} for {Currency(currency)} from {rate.ValidFrom:yyyy-MM-dd}";
        return withType ? $"ExchangeRate: {label}" : label;
    }

    /// <summary>The tax code's name and code, and its rate to two decimals, as <c>name (code) at 20.00%</c>.</summary>
    public static string Tax(Tax tax, bool withType = false)
    {
        var label = $"{tax.Name} ({tax.Code}) at {tax.Rate.ToString("N2", CultureInfo.InvariantCulture)}%";
        return withType ? $"Tax: {label}" : label;
    }

    /// <summary>An entry's description: its number and amount, as <c>IN01/0001 for 100.00</c>.</summary>
    public static string Entry(LedgerOptions options, Entry entry, decimal amount, bool withType = false)
    {
        var description = $"{entry.Number} for {amount.ToString("N2", CultureInfo.InvariantCulture)}";
        return withType ? $"{EntryKind(options, entry.EntryKind)}: {description}" : description;
    }

    /// <summary>A line's description.</summary>
    public static string EntryLine(LedgerOptions options, EntryLine entryLine, bool withType = false)
    {
        var label = $"{Account(options, entryLine.Account!)} for {FloatText.Float(FloatText.ToDouble(entryLine.NetAmount))}";
        return withType ? $"EntryLine: {label}" : label;
    }

    /// <summary>A settlement's description.</summary>
    public static string Settlement(Settlement settlement, bool withType = false)
    {
        var label = $"Settling {settlement.Entry!.Number} on {ModelConfiguration.FormatTimestamp(settlement.SettlementDate)}";
        return withType ? $"Settlement: {label}" : label;
    }

    /// <summary>A period rate's description.</summary>
    public static string PeriodRate(PeriodRate periodRate, bool withType = false)
    {
        var rate = periodRate.ExchangeRate!;
        var label = $"{periodRate.Period!.CalendarYear} {rate.Currency!.CurrencyCode} at {FloatText.Float(FloatText.ToDouble(rate.Rate))}";
        return withType ? $"PeriodRate: {label}" : label;
    }

    /// <summary>A translation's description.</summary>
    public static string Translation(LedgerOptions options, Translation translation, decimal entryAmount, bool withType = false)
    {
        var label = $"{translation.Period!.CalendarYear} Forex Translation Entry "
            + Entry(options, translation.Entry!, entryAmount);
        return withType ? $"Translation: {label}" : label;
    }

    /// <summary>The calendar year of a period.</summary>
    public static string Period(Period period, bool withType = false)
    {
        var label = period.CalendarYear.ToString(CultureInfo.InvariantCulture);
        return withType ? $"Period: {label}" : label;
    }

    /// <summary>The entity's name, or <c>Entity: name</c> when <paramref name="withType"/> is set.</summary>
    public static string Entity(Entity entity, bool withType = false) =>
        withType ? $"Entity: {entity.Name}" : entity.Name;
}
