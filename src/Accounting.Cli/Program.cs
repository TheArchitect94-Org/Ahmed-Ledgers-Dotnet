namespace Accounting.Cli;

/// <summary>The entry point. It only forwards the command line to <see cref="AccountingCommands"/>.</summary>
public static class Program
{
    /// <summary>Runs the command and returns its exit code.</summary>
    /// <param name="args">The command line.</param>
    public static Task<int> Main(string[] args) =>
        AccountingCommands.RunAsync(args, Console.Out, Console.Error);
}
