using System.Globalization;

namespace Accounting.Support;

/// <summary>
/// Number formatting that matches PHP's string conversion of a float, which upstream's hashes and labels depend on. A PHP
/// float becomes text with 14 significant digits (the <c>precision</c> setting), trailing zeros removed, and exponent form
/// outside the range 1e-4 to 1e14: <c>100</c>, <c>12.5</c>, <c>0.33333333333333</c> and <c>1.0E+25</c>.
/// </summary>
internal static class PhpFormat
{
    private const int Precision = 14;

    /// <summary>The text PHP gives a float when it is converted to a string.</summary>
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

    /// <summary>
    /// The double PHP reads from the decimal's text (<c>floatval</c> of the stored value). It is the nearest double to the
    /// decimal, as PHP's own parsing gives.
    /// </summary>
    internal static double ToDouble(decimal value) =>
        double.Parse(value.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
}
