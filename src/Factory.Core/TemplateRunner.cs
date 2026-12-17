using System.Diagnostics;
using System.Text;

namespace Factory.Core;

/// <summary>The result of running a process.</summary>
/// <param name="ExitCode">The process exit code.</param>
/// <param name="Output">Standard output and standard error, interleaved; empty when the output was not captured.</param>
public sealed record ProcessResult(int ExitCode, string Output)
{
    /// <summary>Gets whether the process exited with 0.</summary>
    public bool Succeeded => ExitCode == 0;
}

/// <summary>Runs <c>dotnet</c>, either streaming its output to this console or capturing it.</summary>
public static class Dotnet
{
    /// <summary>Runs <c>dotnet</c> with <paramref name="arguments"/>.</summary>
    /// <param name="arguments">The arguments, passed without shell parsing.</param>
    /// <param name="capture">
    /// Capture the output instead of letting the child write to this console. A server that talks over standard
    /// output must capture, or the child's output would corrupt its protocol.
    /// </param>
    /// <param name="workingDirectory">The working directory, or null for this process's.</param>
    /// <param name="cancellationToken">Kills the process tree when cancelled.</param>
    /// <returns>The exit code and, when captured, the output.</returns>
    public static async Task<ProcessResult> RunAsync(
        IEnumerable<string> arguments,
        bool capture,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = new(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = capture,
            RedirectStandardError = capture,
            RedirectStandardInput = capture,
        };
        if (workingDirectory is not null)
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        if (capture)
        {
            // No first-run banner or telemetry notice in captured output.
            startInfo.Environment["DOTNET_NOLOGO"] = "1";
            startInfo.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";

            // Build servers (MSBuild nodes, the compiler server) outlive the command and inherit its output pipes,
            // which would then never close. Start none of them.
            startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            startInfo.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
            startInfo.Environment["UseSharedCompilation"] = "false";
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start dotnet.");

        StringBuilder output = new();
        TaskCompletionSource outputClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource errorClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (capture)
        {
            process.StandardInput.Close();
            process.OutputDataReceived += (_, e) => Append(output, e.Data, outputClosed);
            process.ErrorDataReceived += (_, e) => Append(output, e.Data, errorClosed);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        try
        {
            if (capture)
            {
                // WaitForExitAsync also waits for the pipes to close, which a leftover grandchild can prevent, so
                // wait for the process itself and then give the pipes a moment to drain.
                await WaitForProcessAsync(process, cancellationToken).ConfigureAwait(false);
                await Task.WhenAny(Task.WhenAll(outputClosed.Task, errorClosed.Task), Task.Delay(TimeSpan.FromSeconds(5), cancellationToken))
                    .ConfigureAwait(false);
            }
            else
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        lock (output)
        {
            return new ProcessResult(process.ExitCode, output.ToString());
        }
    }

    private static async Task WaitForProcessAsync(Process process, CancellationToken cancellationToken)
    {
        TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => exited.TrySetResult();
        if (process.HasExited)
        {
            exited.TrySetResult();
        }

        await exited.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        process.WaitForExit(0);
    }

    private static void Append(StringBuilder output, string? line, TaskCompletionSource closed)
    {
        if (line is null)
        {
            closed.TrySetResult();
            return;
        }

        lock (output)
        {
            output.AppendLine(line);
        }
    }
}

/// <summary>Installs the pinned template packs and runs `dotnet new`.</summary>
/// <remarks>
/// Each pack version has its own template folder ("hive"), so a pinned version never replaces the
/// version of the same pack that the user installed with `dotnet new install`.
/// </remarks>
public static class TemplateRunner
{
    /// <summary>Installs the style's pinned template, if needed, and creates a service from it.</summary>
    /// <param name="style">The style.</param>
    /// <param name="name">The service name.</param>
    /// <param name="output">The folder to create it in, or null for <c>./name</c>.</param>
    /// <param name="extraArguments">More `dotnet new` arguments, such as template options.</param>
    /// <param name="capture">Capture the output instead of writing it to this console.</param>
    /// <param name="catalogInfo">
    /// Write the service's <c>catalog-info.yaml</c> (see <see cref="CatalogInfo"/>) after `dotnet new` succeeds.
    /// </param>
    /// <param name="cancellationToken">A token that stops the command.</param>
    /// <returns>The result of the failing step, or of `dotnet new`.</returns>
    public static async Task<ProcessResult> CreateAsync(
        Style style,
        string name,
        string? output,
        IReadOnlyList<string> extraArguments,
        bool capture,
        bool catalogInfo = true,
        CancellationToken cancellationToken = default)
    {
        string hive = HivePath(style);
        ProcessResult install = await EnsureInstalledAsync(style, hive, capture, cancellationToken).ConfigureAwait(false);
        if (!install.Succeeded)
        {
            return install;
        }

        ProcessResult created = await Dotnet.RunAsync(NewArguments(style, name, output, extraArguments, hive), capture, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (created.Succeeded && catalogInfo)
        {
            string folder = Path.GetFullPath(output ?? name);
            bool written = await CatalogInfo.ForNewService(style, name, extraArguments).WriteAsync(folder, cancellationToken).ConfigureAwait(false);
            if (written && !capture)
            {
                Console.WriteLine($"Wrote {CatalogInfo.FileName}. Set spec.owner in it to the service's owner.");
            }
        }

        return install.Output.Length == 0 ? created : created with { Output = install.Output + created.Output };
    }

    /// <summary>Builds the `dotnet new` arguments.</summary>
    /// <param name="style">The style.</param>
    /// <param name="name">The service name.</param>
    /// <param name="output">The output folder, or null.</param>
    /// <param name="extraArguments">More arguments, passed unchanged.</param>
    /// <param name="hive">The template folder the pinned pack is installed in.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> NewArguments(
        Style style, string name, string? output, IReadOnlyList<string> extraArguments, string hive)
    {
        List<string> arguments = ["new", style.ShortName, "--name", name];
        if (output is not null)
        {
            arguments.AddRange(["--output", output]);
        }

        arguments.AddRange(extraArguments);
        arguments.AddRange(["--debug:custom-hive", hive]);
        return arguments;
    }

    private static async Task<ProcessResult> EnsureInstalledAsync(Style style, string hive, bool capture, CancellationToken cancellationToken)
    {
        // Written only after a successful install, so an interrupted install is retried.
        string marker = Path.Combine(hive, ".installed");
        if (File.Exists(marker))
        {
            return new ProcessResult(0, string.Empty);
        }

        if (!capture)
        {
            Console.WriteLine($"Installing {style.PackageId} {style.Version}...");
        }

        Directory.CreateDirectory(hive);
        ProcessResult result = await Dotnet.RunAsync(
            ["new", "install", $"{style.PackageId}@{style.Version}", "--force", "--debug:custom-hive", hive],
            capture,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.Succeeded)
        {
            await File.WriteAllTextAsync(marker, string.Empty, cancellationToken).ConfigureAwait(false);
        }

        return result;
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
}
