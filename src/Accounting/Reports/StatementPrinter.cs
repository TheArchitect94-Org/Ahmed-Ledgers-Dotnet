using System.Globalization;
using System.Text;
using Accounting.Support;

namespace Accounting.Reports;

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

    internal string Text => _text.ToString();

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

    internal void Heading(string key) => _text.Append('\n').Append(Label(key)).Append('\n');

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

    internal void Line(string key, decimal amount, int amountFactor)
    {
        _text.Append(Indent).Append(Label(key)).Append(Indent)
            .Append(Indent).Append(Amount(amount, amountFactor)).Append('\n');
    }

    internal void Total(string key, IReadOnlyDictionary<string, decimal> totals, int amountFactor, int indentFactor)
    {
        var total = totals.TryGetValue(key, out var value) ? value : 0m;
        _text.Append(Separator).Append('\n')
            .Append("Total ").Append(Label(key)).Append(Repeat(indentFactor))
            .Append(Amount(total, amountFactor)).Append('\n');
    }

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

    internal void GrandTotalRule() => _text.Append(GrandTotal).Append('\n');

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

    private static string Amount(decimal amount, int factor) =>
        amount == 0 ? "0" : PhpFormat.Float(PhpFormat.ToDouble(amount) * factor);

    private static string Repeat(int count) => string.Concat(Enumerable.Repeat(Indent, count));
}
