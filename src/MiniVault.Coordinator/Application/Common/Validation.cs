using System.Text.RegularExpressions;

namespace MiniVault.Coordinator.Application.Common;

public static partial class Validation
{
    public static bool IsValidUsername(string? username) =>
        username is { Length: >= 3 and <= 32 } && UsernamePattern().IsMatch(username);

    public static bool IsValidPassword(string? password) =>
        password is { Length: >= 8 and <= 128 };

    public static bool IsValidContentHash(string? hash) =>
        hash is { Length: 64 } && hash.All(Uri.IsHexDigit);

    public static string NormalizeUsername(string username) => username.Trim().ToUpperInvariant();

    [GeneratedRegex("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();
}
