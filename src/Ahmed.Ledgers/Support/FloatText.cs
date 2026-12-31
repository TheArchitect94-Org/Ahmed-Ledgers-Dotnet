using System.Globalization;

namespace Ahmed.Ledgers.Support;

internal static class FloatText
{
    private const int Precision = 14;

    internal static string Float(double value)
    {
        if (double.IsNaN(value))
        {
            return "NAN";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "INF" : "-INF";
        }

        if (value == 0)
        {
            return double.IsNegative(value) ? "-0" : "0";
        }

        // "E13" gives the mantissa rounded to 14 significant digits, and the decimal exponent.
        var scientific = value.ToString("E" + (Precision - 1), CultureInfo.InvariantCulture);
        var split = scientific.IndexOf('E');
        var negative = scientific[0] == '-';
        var digits = scientific[(negative ? 1 : 0)..split].Replace(".", "");
        var exponent = int.Parse(scientific[(split + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var sign = negative ? "-" : "";

        if (exponent < -4 || exponent >= Precision)
        {
            var fraction = digits[1..].TrimEnd('0');
            var mantissa = digits[0] + "." + (fraction.Length == 0 ? "0" : fraction);
            return $"{sign}{mantissa}E{(exponent < 0 ? "-" : "+")}{Math.Abs(exponent)}";
        }

        if (exponent >= 0)
        {
            var whole = digits[..(exponent + 1)];
            var fraction = digits[(exponent + 1)..].TrimEnd('0');
            return sign + (fraction.Length == 0 ? whole : whole + "." + fraction);
        }

        var leadingZeros = new string('0', -exponent - 1);
        return sign + "0." + (leadingZeros + digits).TrimEnd('0');
    }

    internal static double ToDouble(decimal value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
}
