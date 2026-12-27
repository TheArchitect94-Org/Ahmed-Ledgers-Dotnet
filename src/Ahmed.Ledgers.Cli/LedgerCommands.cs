using System.Globalization;
using Ahmed.Ledgers.Data;
using Ahmed.Ledgers.Models;
using Ahmed.Ledgers.Support;
using Microsoft.EntityFrameworkCore;

namespace Ahmed.Ledgers.Cli;

/// <summary>The command-line commands.</summary>
public static class LedgerCommands
{
    /// <summary>The exit code of a command that ran.</summary>
    public const int Success = 0;

    /// <summary>The exit code of a command that failed, such as an unknown entity.</summary>
    public const int Failure = 1;

    /// <summary>The exit code of a command line that could not be understood.</summary>
    public const int UsageError = 2;

    /// <summary>The default database provider.</summary>
    public const string SupportedProvider = "sqlite";

    private const string PostgreSqlProvider = "postgresql";
    private const string AuditCommand = "audit-balances";
    private const string RepairCommand = "repair-balances";

    /// <summary>The help text of the program.</summary>
    public static string Usage =>
        """
        Usage:
          ledgers-cli audit-balances [--entity <id>] --connection <text> [--provider <name>] [--table-prefix <prefix>]
          ledgers-cli repair-balances [--entity <id>] --connection <text> [--provider <name>] [--table-prefix <prefix>] [--apply]

        Options:
          --entity <id>        The entity to check. Without it, every entity is checked.
          --connection <text>  The database connection string (required), for example Data Source=ledgers.db for SQLite.
          --provider <name>    The database provider. Choose sqlite (default) or postgresql.
          --table-prefix <p>   The prefix of the library's tables (default accounting_). Set it to the prefix your existing tables use.
          --apply              repair-balances only: move the Balances instead of only listing them.

        Commands:
          audit-balances       List Balances and clearances whose amounts do not add up, without changing anything.
          repair-balances      List, and with --apply move, Balances attached to the wrong Period.

        """;

    /// <summary>Runs a command line and returns its exit code.</summary>
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Length == 0)
        {
            error.Write(Usage);
            return UsageError;
        }

        if (args[0] is "help" or "--help" or "-h")
        {
            output.Write(Usage);
            return Success;
        }

        var command = args[0];
        if (command is not (AuditCommand or RepairCommand))
        {
            error.WriteLine($"Unknown command '{command}'.");
            error.Write(Usage);
            return UsageError;
        }

        var (request, exitCode) = Parse(command, args[1..], output, error);
        if (request is null)
        {
            return exitCode;
        }

        try
        {
            return await ExecuteAsync(command, request, output, error, ct);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            error.WriteLine($"The database could not be read: {exception.Message}");
            return Failure;
        }
    }

    /// <summary>Synchronous form of <see cref="RunAsync"/>.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error) =>
        RunAsync(args, output, error).GetAwaiter().GetResult();

    private sealed record Request(long? EntityId, string Connection, string Provider, string TablePrefix, bool Apply);

    private static (Request? Request, int ExitCode) Parse(string command, string[] options, TextWriter output, TextWriter error)
    {
        long? entityId = null;
        string? connection = null;
        var provider = SupportedProvider;
        var tablePrefix = new LedgerOptions().TablePrefix;
        var apply = false;

        for (var i = 0; i < options.Length; i++)
        {
            var option = options[i];

            // Both "--name value" and "--name=value" are accepted.
            string? inlineValue = null;
            var equals = option.IndexOf('=');
            if (option.StartsWith("--", StringComparison.Ordinal) && equals > 0)
            {
                inlineValue = option[(equals + 1)..];
                option = option[..equals];
            }

            switch (option)
            {
                case "--entity":
                {
                    var value = inlineValue ?? (i + 1 < options.Length ? options[++i] : null);
                    if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                    {
                        error.WriteLine("--entity needs the id of an entity.");
                        return (null, UsageError);
                    }

                    entityId = id;
                    break;
                }

                case "--connection":
                {
                    connection = inlineValue ?? (i + 1 < options.Length ? options[++i] : null);
                    if (string.IsNullOrWhiteSpace(connection))
                    {
                        error.WriteLine("--connection needs a connection string.");
                        return (null, UsageError);
                    }

                    break;
                }

                case "--provider":
                {
                    var value = inlineValue ?? (i + 1 < options.Length ? options[++i] : null);
                    if (string.Equals(value, SupportedProvider, StringComparison.OrdinalIgnoreCase))
                    {
                        provider = SupportedProvider;
                    }
                    else if (string.Equals(value, PostgreSqlProvider, StringComparison.OrdinalIgnoreCase))
                    {
                        provider = PostgreSqlProvider;
                    }
                    else
                    {
                        error.WriteLine($"Unsupported provider '{value}'. Choose {SupportedProvider} or {PostgreSqlProvider}.");
                        return (null, UsageError);
                    }

                    break;
                }

                case "--table-prefix":
                {
                    tablePrefix = inlineValue ?? (i + 1 < options.Length ? options[++i] : "");
                    break;
                }

                case "--apply" when command == RepairCommand && inlineValue is null:
                {
                    apply = true;
                    break;
                }

                case "--help" or "-h":
                {
                    output.Write(Usage);
                    return (null, Success);
                }

                default:
                {
                    error.WriteLine($"Unknown option '{option}' for {command}.");
                    error.Write(Usage);
                    return (null, UsageError);
                }
            }
        }

        if (connection is null)
        {
            error.WriteLine("--connection is required.");
            return (null, UsageError);
        }

        return (new Request(entityId, connection, provider, tablePrefix, apply), Success);
    }

    private static async Task<int> ExecuteAsync(string command, Request request, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var options = new LedgerOptions { TablePrefix = request.TablePrefix };
        var builder = new DbContextOptionsBuilder();
        if (request.Provider == PostgreSqlProvider)
        {
            builder.UseNpgsql(request.Connection);
        }
        else
        {
            builder.UseSqlite(request.Connection);
        }

        await using var db = new LedgerDbContext(builder.Options, options);

        Entity? entity = null;
        if (request.EntityId is { } entityId)
        {
            entity = await db.Entities.FirstOrDefaultAsync(e => e.Id == entityId, ct);
            if (entity is null)
            {
                error.WriteLine($"There is no Entity with the id {entityId}");
                return Failure;
            }
        }

        return command == AuditCommand
            ? await AuditAsync(db, entity, output, ct)
            : await RepairAsync(db, entity, request.Apply, output, ct);
    }

    private static async Task<int> AuditAsync(LedgerDbContext db, Entity? entity, TextWriter output, CancellationToken ct)
    {
        var candidates = await BalanceAudit.CompoundedCandidatesAsync(db, entity, ct);
        var overCleared = await BalanceAudit.OverClearedAsync(db, entity, ct);

        if (candidates.Count == 0 && overCleared.Count == 0)
        {
            output.WriteLine("Nothing to review.");
            return Success;
        }

        if (candidates.Count > 0)
        {
            output.WriteLine("Foreign currency Balances saved after they were created. Check each against its source: a Balance that was re-entered may be correct.");
            WriteTable(output, ["Balance", "Entity", "Account", "Stored", "Rate", "Saved", "Created"],
                candidates.Select(balance => new[]
                {
                    Text(balance.Id),
                    Text(balance.EntityId),
                    Text(balance.AccountId),
                    Number(balance.BalanceValue),
                    Number(balance.ExchangeRate!.Rate),
                    Date(balance.UpdatedAt),
                    Date(balance.CreatedAt),
                }).ToList());
        }

        if (overCleared.Count > 0)
        {
            output.WriteLine("Entries and Balances cleared by more than their amount.");
            WriteTable(output, ["Type", "Id", "Amount", "Cleared"],
                overCleared.Select(finding => new[]
                {
                    finding.TargetType,
                    Text(finding.Id),
                    Number(finding.Amount),
                    Number(finding.Cleared),
                }).ToList());
        }

        output.WriteLine("Nothing was changed.");
        return Success;
    }

    private static async Task<int> RepairAsync(LedgerDbContext db, Entity? entity, bool apply, TextWriter output, CancellationToken ct)
    {
        var findings = await MisattachedBalances.FindAsync(db, entity, ct);
        if (findings.Count == 0)
        {
            output.WriteLine("No misattached Balances found.");
            return Success;
        }

        WriteTable(output, ["Balance", "Entity", "Account", "Amount", "Saved", "From", "To", "Blocked"],
            findings.Select(finding => new[]
            {
                Text(finding.Balance.Id),
                Text(finding.Balance.EntityId),
                Text(finding.Balance.AccountId),
                Number(finding.Balance.BalanceValue),
                Date(finding.Balance.CreatedAt),
                Text(finding.From.CalendarYear),
                Text(finding.From.CalendarYear - 1),
                finding.Blocked ?? "",
            }).ToList());

        if (!apply)
        {
            output.WriteLine("Nothing was changed. Check that none of these Balances were given their period on purpose, then run again with --apply.");
            return Success;
        }

        var moved = await MisattachedBalances.RepairAsync(db, findings, ct);
        output.WriteLine($"{moved} of {findings.Count} Balances moved. Blocked Balances were left as they are.");
        return Success;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static void WriteTable(TextWriter output, string[] headers, IReadOnlyList<string[]> rows)
    {
        var widths = headers.Select((header, column) =>
            Math.Max(header.Length, rows.Count == 0 ? 0 : rows.Max(row => row[column].Length))).ToArray();

        void WriteRow(IEnumerable<string> cells) =>
            output.WriteLine(string.Join("  ", cells.Select((cell, column) => cell.PadRight(widths[column]))).TrimEnd());

        WriteRow(headers);
        WriteRow(widths.Select(width => new string('-', width)));
        foreach (var row in rows)
        {
            WriteRow(row);
        }
    }
}
