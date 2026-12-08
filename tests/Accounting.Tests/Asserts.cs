namespace Accounting.Tests;

/// <summary>Assertions shared by the ported tests.</summary>
internal static class Asserts
{
    /// <summary>Balances keyed by currency id must have the same currencies and the same amounts.</summary>
    public static void Balances(IReadOnlyDictionary<long, decimal> expected, IReadOnlyDictionary<long, decimal> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k), actual.Keys.OrderBy(k => k));
        foreach (var (currency, amount) in expected)
        {
            Assert.Equal(amount, actual[currency]);
        }
    }
}
