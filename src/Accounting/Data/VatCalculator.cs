using Accounting.Models;

namespace Accounting.Data;

internal static class VatCalculator
{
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
