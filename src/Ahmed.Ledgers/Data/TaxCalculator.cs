using Ahmed.Ledgers.Models;

namespace Ahmed.Ledgers.Data;

internal static class TaxCalculator
{
    internal static List<(Tax Tax, decimal Amount)> Compute(EntryLine item, IEnumerable<Tax> taxes)
    {
        var result = new List<(Tax, decimal)>();
        var itemAmount = item.NetAmount;
        foreach (var tax in taxes)
        {
            var amount = item.TaxInclusive
                ? itemAmount - itemAmount / (1 + tax.Rate / 100m)
                : itemAmount * tax.Rate / 100m;
            amount = Math.Round(amount, 4, MidpointRounding.AwayFromZero);
            result.Add((tax, amount));
            if (item.CompoundTax)
            {
                itemAmount += amount;
            }
        }

        return result;
    }
}
