using System.Text;

namespace MiniVault.Cli;

/// <summary>A command line split into a command name and its arguments.</summary>
public sealed record ShellCommand(string Name, IReadOnlyList<string> Arguments)
{
    public static ShellCommand Parse(string line)
    {
        var tokens = Tokenize(line);
        if (tokens.Count == 0)
        {
            throw new CliException("Type a command. Use 'help' to list them.");
        }

        return new ShellCommand(
            tokens[0].ToLowerInvariant(),
            tokens.Skip(1).ToArray());
    }

    private static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var quote = '\0';
        var hasToken = false;

        for (var i = 0; i < line.Length; i++)
        {
            var character = line[i];

            if (quote != '\0')
            {
                if (character == quote)
                {
                    quote = '\0';
                }
                else if (character == '\\' && quote == '"' && i + 1 < line.Length)
                {
                    current.Append(line[++i]);
                }
                else
                {
                    current.Append(character);
                }

                continue;
            }

            if (character is '"' or '\'')
            {
                quote = character;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(character))
            {
                if (hasToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else if (character == '\\' && i + 1 < line.Length)
            {
                current.Append(line[++i]);
                hasToken = true;
            }
            else
            {
                current.Append(character);
                hasToken = true;
            }
        }

        if (quote != '\0')
        {
            throw new CliException("Unterminated quote in the command line.");
        }

        if (hasToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
