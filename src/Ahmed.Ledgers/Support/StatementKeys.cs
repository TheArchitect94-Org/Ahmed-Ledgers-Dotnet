namespace Ahmed.Ledgers.Support;

internal static class StatementKeys
{
    public static IReadOnlyList<string> Union(IEnumerable<(IReadOnlyDictionary<string, decimal> Totals, IReadOnlyDictionary<string, decimal> Results)> columns)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>();
        foreach (var (totals, results) in columns)
        {
            foreach (var key in totals.Keys.Concat(results.Keys))
            {
                if (seen.Add(key))
                {
                    keys.Add(key);
                }
            }
        }

        return keys;
    }
}
