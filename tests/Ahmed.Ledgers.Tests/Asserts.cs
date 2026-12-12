namespace Ahmed.Ledgers.Tests;

internal static class Asserts
{
    public static void Balances(IReadOnlyDictionary<long, decimal> expected, IReadOnlyDictionary<long, decimal> actual)
    {
        Assert.Equal(expected.Keys.OrderBy(k => k), actual.Keys.OrderBy(k => k));
        foreach (var (currency, amount) in expected)
        {
            Assert.Equal(amount, actual[currency]);
        }
    }
}
