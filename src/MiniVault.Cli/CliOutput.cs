using System.Globalization;
using System.Text;

namespace MiniVault.Cli;

/// <summary>Consistent console output with optional colour and shared formatting.</summary>
public static class CliOutput
{
    private static readonly bool UseColor =
        !Console.IsOutputRedirected
        && Environment.GetEnvironmentVariable("NO_COLOR") is null;

    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static void Info(string message) => Write(message, null);

    public static void Success(string message) => Write(message, ConsoleColor.Green);

    public static void Warn(string message) => Write(message, ConsoleColor.Yellow);

    public static void Error(string message) => Write($"error: {message}", ConsoleColor.Red, error: true);

    public static string Bytes(long bytes)
    {
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {Units[unit]}");
    }

    public static string Age(DateTimeOffset timestamp)
    {
        if (timestamp == default)
        {
            return "never";
        }

        var age = DateTimeOffset.UtcNow - timestamp;
        return age.TotalSeconds switch
        {
            < 5 => "just now",
            < 60 => $"{age.TotalSeconds:0}s ago",
            _ when age.TotalMinutes < 60 => $"{age.TotalMinutes:0}m ago",
            _ when age.TotalHours < 24 => $"{age.TotalHours:0.#}h ago",
            _ => $"{age.TotalDays:0.#}d ago",
        };
    }

    private static void Write(string message, ConsoleColor? color, bool error = false)
    {
        var writer = error ? Console.Error : Console.Out;
        if (!UseColor || color is null)
        {
            writer.WriteLine(message);
            return;
        }

        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color.Value;
        writer.WriteLine(message);
        Console.ForegroundColor = previous;
    }
}

/// <summary>Reads command input from the terminal, hiding passwords when possible.</summary>
public static class CliPrompt
{
    public static string Ask(string label)
    {
        Console.Write(label);
        return Console.ReadLine()?.Trim() ?? string.Empty;
    }

    public static string ReadPassword(string label)
    {
        Console.Write(label);

        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var builder = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return builder.ToString();
                case ConsoleKey.Backspace:
                    if (builder.Length > 0)
                    {
                        builder.Length--;
                    }

                    break;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        builder.Append(key.KeyChar);
                    }

                    break;
            }
        }
    }
}
