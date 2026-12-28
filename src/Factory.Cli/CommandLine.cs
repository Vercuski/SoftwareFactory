using Factory.Core;

namespace Factory.Cli;

internal abstract record Command;

internal sealed record HelpCommand : Command;

internal sealed record StylesCommand : Command;

internal sealed record NewCommand(string Name, Style Style, string? Output, IReadOnlyList<string> ExtraArguments, bool CatalogInfo = true) : Command;

internal sealed record InvalidCommand(string Message) : Command;

internal static class CommandLine
{
    public const string Usage = """
        Usage:
          factory styles
          factory new NAME --style STYLE [-o PATH] [--no-catalog] [-- EXTRA...]

        Commands:
          styles            List the architecture styles and their options.
          new               Create a service from a style.

        Options for new:
          -s, --style       The architecture style, such as vsca. `factory styles` lists them.
          -o, --output      The folder to create the service in. Default: ./NAME
          --no-catalog      Do not write catalog-info.yaml, the service's entry in the
                            software catalog that the factory's portal reads.
          --                Everything after this goes to `dotnet new` unchanged.

        Example:
          factory new Orders --style vsca -- --data-access Dapper --database PostgreSql
        """;

    public static Command Parse(IReadOnlyList<string> args, StyleCatalog catalog)
    {
        if (args.Count == 0 || IsHelp(args[0]) || args[0] == "help")
        {
            return new HelpCommand();
        }

        string[] rest = [.. args.Skip(1)];
        return args[0] switch
        {
            "new" => ParseNew(rest, catalog),
            "styles" when rest.Length == 0 => new StylesCommand(),
            "styles" when IsHelp(rest[0]) => new HelpCommand(),
            "styles" => new InvalidCommand($"Unexpected argument '{rest[0]}'."),
            _ => new InvalidCommand($"Unknown command '{args[0]}'."),
        };
    }

    private static Command ParseNew(string[] args, StyleCatalog catalog)
    {
        string? name = null;
        string? styleKey = null;
        string? output = null;
        bool catalogInfo = true;
        string[] extra = [];

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--")
            {
                extra = args[(i + 1)..];
                break;
            }

            if (IsHelp(args[i]))
            {
                return new HelpCommand();
            }

            if (!args[i].StartsWith('-'))
            {
                if (name is not null)
                {
                    return new InvalidCommand($"Unexpected argument '{args[i]}'. Put `dotnet new` options after --.");
                }

                name = args[i];
                continue;
            }

            if (args[i] == "--no-catalog")
            {
                catalogInfo = false;
                continue;
            }

            string[] parts = args[i].Split('=', 2);
            string option = parts[0];
            if (option is not ("-s" or "--style" or "-o" or "--output"))
            {
                return new InvalidCommand($"Unknown option '{option}'. Put `dotnet new` options after --.");
            }

            string? value = parts.Length == 2 ? parts[1] : null;
            if (value is null && i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                value = args[++i];
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                return new InvalidCommand($"Option '{option}' needs a value.");
            }

            if (option is "-s" or "--style")
            {
                styleKey = value;
            }
            else
            {
                output = value;
            }
        }

        if (name is null)
        {
            return new InvalidCommand("A service name is required.");
        }

        if (!StyleCatalog.IsValidServiceName(name))
        {
            return new InvalidCommand(
                $"'{name}' is not a valid service name. Start each dot-separated part with a letter or underscore, then use letters, digits, underscores or hyphens.");
        }

        string styles = string.Join(", ", catalog.Styles.Select(style => style.Key));
        if (styleKey is null)
        {
            return new InvalidCommand($"Option '--style' is required. Choose one of: {styles}.");
        }

        return catalog.Find(styleKey) is { } found
            ? new NewCommand(name, found, output, extra, catalogInfo)
            : new InvalidCommand($"Unknown style '{styleKey}'. Choose one of: {styles}.");
    }

    private static bool IsHelp(string arg) => arg is "-h" or "--help";
}
