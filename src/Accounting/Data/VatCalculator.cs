using Accounting.Models;

namespace Accounting.Data;

/// <summary>The VAT charged on a line item for each of its VATs, in order.</summary>
internal static class VatCalculator
{
    /// <summary>
    /// The tax of each VAT. A VAT-inclusive line carves the tax out of its amount. A compound VAT is charged on the
    /// amount plus the taxes before it. Amounts are rounded to four decimal places, the stored precision.
    /// </summary>
    internal static List<(Vat Vat, decimal Amount)> Compute(LineItem item, IEnumerable<Vat> vats)
    {
        var result = new List<(Vat, decimal)>();
        var itemAmount = item.NetAmount;
        foreach (var vat in vats)
        {
            var tax = item.VatInclusive
                ? itemAmount - itemAmount / (1 + vat.Rate / 100m)
                : itemAmount * vat.Rate / 100m;
            tax = Math.Round(tax, 4, MidpointRounding.AwayFromZero);
            result.Add((vat, tax));
            if (item.CompoundVat)
            {
                itemAmount += tax;
            }
        }

        return result;
    }
}
