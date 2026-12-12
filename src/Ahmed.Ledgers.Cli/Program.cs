namespace Ahmed.Ledgers.Cli;

/// <summary>The entry point.</summary>
public static class Program
{
    /// <summary>Runs the command and returns its exit code.</summary>
    public static Task<int> Main(string[] args) =>
        LedgerCommands.RunAsync(args, Console.Out, Console.Error);
}
