using System.Diagnostics;

namespace Factory.Cli;

/// <summary>Installs the pinned template packs and runs `dotnet new`.</summary>
/// <remarks>
/// Each pack version has its own template folder ("hive"), so a pinned version never replaces the
/// version of the same pack that the user installed with `dotnet new install`.
/// </remarks>
internal static class TemplateRunner
{
    public static int Create(NewCommand command)
    {
        string hive = HivePath(command.Style);
        int exitCode = EnsureInstalled(command.Style, hive);
        return exitCode != 0 ? exitCode : RunDotnet(NewArguments(command, hive));
    }

    internal static IReadOnlyList<string> NewArguments(NewCommand command, string hive)
    {
        List<string> arguments = ["new", command.Style.ShortName, "--name", command.Name];
        if (command.Output is not null)
        {
            arguments.AddRange(["--output", command.Output]);
        }

        arguments.AddRange(command.ExtraArguments);
        arguments.AddRange(["--debug:custom-hive", hive]);
        return arguments;
    }

    private static int EnsureInstalled(Style style, string hive)
    {
        // Written only after a successful install, so an interrupted install is retried.
        string marker = Path.Combine(hive, ".installed");
        if (File.Exists(marker))
        {
            return 0;
        }

        Console.WriteLine($"Installing {style.PackageId} {style.Version}...");
        Directory.CreateDirectory(hive);
        int exitCode = RunDotnet(
            ["new", "install", $"{style.PackageId}@{style.Version}", "--force", "--debug:custom-hive", hive]);
        if (exitCode == 0)
        {
            File.WriteAllText(marker, string.Empty);
        }

        return exitCode;
    }

    private static string HivePath(Style style)
    {
        string? home = Environment.GetEnvironmentVariable("FACTORY_HOME");
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".factory");
        }

        return Path.GetFullPath(Path.Combine(home, "templates", style.PackageId, style.Version));
    }

    private static int RunDotnet(IEnumerable<string> arguments)
    {
        ProcessStartInfo startInfo = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", arguments)
        {
            UseShellExecute = false,
        };
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start dotnet.");
        process.WaitForExit();
        return process.ExitCode;
    }
}
