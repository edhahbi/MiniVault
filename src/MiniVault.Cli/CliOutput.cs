using System.Globalization;

namespace MiniVault.Cli;

/// <summary>Console output helpers with optional colour and shared formatting.</summary>
public static class CliOutput
{
    private static readonly bool UseColor =
        !Console.IsOutputRedirected
        && Environment.GetEnvironmentVariable("NO_COLOR") is null;

    private static readonly string[] Units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    public static bool IsInteractive => !Console.IsInputRedirected && !Console.IsOutputRedirected;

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
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B")
            : string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {Units[unit]}");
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
