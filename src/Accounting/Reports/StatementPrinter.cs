using System.Globalization;
using System.Text;
using Accounting.Support;

namespace Accounting.Reports;

/// <summary>
/// Lays out a statement as text, as upstream's print methods do: a title, sections of account lines, totals and results
/// set off by a separator rule, and a grand total rule. Each line ends with "\n". Names come from
/// <see cref="AccountingOptions.StatementNames"/>, then <see cref="AccountingOptions.AccountNames"/>, as upstream merges its
/// account and statement names.
/// </summary>
internal sealed class StatementPrinter
{
    private const string Indent = "    ";
    private const string Separator = "                        ---------------";
    private const string GrandTotal = "                        ===============";
    private const string DateFormat = "MMM dd yyyy";

    private readonly AccountingOptions _options;
    private readonly StringBuilder _text = new();

    internal StatementPrinter(AccountingOptions options)
    {
        _options = options;
    }

    /// <summary>The text printed so far.</summary>
    internal string Text => _text.ToString();

    /// <summary>The title block: a blank line, the entity name, the statement title and the period.</summary>
    internal void Title(string entityName, string titleKey, DateTime startDate, DateTime endDate)
    {
        _text.Append('\n')
            .Append(entityName).Append('\n')
            .Append(Label(titleKey)).Append('\n')
            .Append("For the Period: ")
            .Append(startDate.ToString(DateFormat, CultureInfo.InvariantCulture))
            .Append(" to ")
            .Append(endDate.ToString(DateFormat, CultureInfo.InvariantCulture))
            .Append('\n');
    }

    /// <summary>A section heading: a blank line, then the section's name.</summary>
    internal void Heading(string key) => _text.Append('\n').Append(Label(key)).Append('\n');

    /// <summary>A section heading followed by one line per account type of the section, in the order of the balances map.</summary>
    internal void Section(string key, IReadOnlyDictionary<string, Dictionary<string, decimal>> balances, int amountFactor)
    {
        Heading(key);
        if (!balances.TryGetValue(key, out var accounts))
        {
            return;
        }

        foreach (var (name, balance) in accounts)
        {
            Line(name, balance, amountFactor);
        }
    }

    /// <summary>One line: the name, then the amount, each set off by the indent.</summary>
    internal void Line(string key, decimal amount, int amountFactor)
    {
        _text.Append(Indent).Append(Label(key)).Append(Indent)
            .Append(Indent).Append(Amount(amount, amountFactor)).Append('\n');
    }

    /// <summary>
    /// The separator, then "Total" and the section's name with its total, as upstream's <c>printTotal</c> prints it.
    /// </summary>
    internal void Total(string key, IReadOnlyDictionary<string, decimal> totals, int amountFactor, int indentFactor)
    {
        var total = totals.TryGetValue(key, out var value) ? value : 0m;
        _text.Append(Separator).Append('\n')
            .Append("Total ").Append(Label(key)).Append(Repeat(indentFactor))
            .Append(Amount(total, amountFactor)).Append('\n');
    }

    /// <summary>
    /// The separator, then a result's name and value. Upstream's <c>printResult</c> does not negate a result. The cash flow
    /// statement prefixes "Total " to its totals, so it passes <paramref name="totalPrefix"/>.
    /// </summary>
    internal void Result(string key, IReadOnlyDictionary<string, decimal> results, int indentFactor, bool totalPrefix = false)
    {
        var value = results.TryGetValue(key, out var result) ? result : 0m;
        _text.Append(Separator).Append('\n');
        if (totalPrefix)
        {
            _text.Append("Total ");
        }

        _text.Append(Label(key)).Append(Repeat(indentFactor)).Append(Amount(value, 1)).Append('\n');
    }

    /// <summary>The grand total rule, which closes a statement or a part of one.</summary>
    internal void GrandTotalRule() => _text.Append(GrandTotal).Append('\n');

    /// <summary>A blank line.</summary>
    internal void BlankLine() => _text.Append('\n');

    private string Label(string key)
    {
        if (_options.StatementNames.TryGetValue(key, out var name))
        {
            return name;
        }

        foreach (var (type, label) in _options.AccountNames)
        {
            if (FinancialStatement.Key(type) == key)
            {
                return label;
            }
        }

        return key;
    }

    /// <summary>
    /// An amount times the factor, written as PHP writes a float. A zero is written as 0: upstream can write -0 where it
    /// negates a float zero, which this port does not reproduce.
    /// </summary>
    private static string Amount(decimal amount, int factor) =>
        amount == 0 ? "0" : PhpFormat.Float(PhpFormat.ToDouble(amount) * factor);

    private static string Repeat(int count) => string.Concat(Enumerable.Repeat(Indent, count));
}
