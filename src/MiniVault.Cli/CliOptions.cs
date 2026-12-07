namespace MiniVault.Cli;

/// <summary>Global options parsed from the command line before the shell starts.</summary>
public sealed record CliOptions(
    string? Server,
    string? SessionPath,
    IReadOnlyList<string>? Command,
    bool ShowHelp,
    bool ShowVersion)
{
    public const string Version = "MiniVault CLI 1.0";

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        string? server = null;
        string? session = null;
        var command = new List<string>();
        var showHelp = false;
        var showVersion = false;
        var optionsEnded = false;

        for (var i = 0; i < args.Count; i++)
        {
            var argument = args[i];
            var parsingOptions = !optionsEnded && command.Count == 0;

            if (parsingOptions && argument == "--")
            {
                optionsEnded = true;
            }
            else if (parsingOptions && argument is "--server" or "-s")
            {
                server = NextValue(args, ref i, argument);
            }
            else if (parsingOptions && argument == "--session")
            {
                session = NextValue(args, ref i, argument);
            }
            else if (parsingOptions && argument is "--help" or "-h" or "-?")
            {
                showHelp = true;
            }
            else if (parsingOptions && argument == "--version")
            {
                showVersion = true;
            }
            else if (parsingOptions && argument.StartsWith('-'))
            {
                throw new CliException($"Unknown option '{argument}'. Use --help for usage.");
            }
            else
            {
                command.Add(argument);
            }
        }

        return new CliOptions(
            server,
            session,
            command.Count == 0 ? null : command,
            showHelp,
            showVersion);
    }

    public static void PrintHelp()
    {
        CliOutput.Info("Usage: minivault [options] [command [arguments...]]");
        CliOutput.Info(string.Empty);
        CliOutput.Info("Options:");
        CliOutput.Info("  -s, --server <url>    Coordinator base URL (default: MINIVAULT_COORDINATOR,");
        CliOutput.Info("                        the saved session, then http://localhost:5000)");
        CliOutput.Info("      --session <file>  Session file (default: ~/.minivault/session.json)");
        CliOutput.Info("  -h, --help            Show this help");
        CliOutput.Info("      --version         Show the version");
        CliOutput.Info(string.Empty);
        CliOutput.Info("Run without a command to start the interactive shell.");
    }

    private static string NextValue(IReadOnlyList<string> args, ref int index, string option)
    {
        if (index + 1 >= args.Count)
        {
            throw new CliException($"Option '{option}' requires a value.");
        }

        return args[++index];
    }
}
