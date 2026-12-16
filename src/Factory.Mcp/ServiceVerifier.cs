using System.Globalization;
using System.Text.RegularExpressions;
using Factory.Core;

namespace Factory.Mcp;

/// <summary>A compiler, analyzer or MSBuild diagnostic from a build.</summary>
/// <param name="Id">The diagnostic ID, for example CS0246 or VBB1004.</param>
/// <param name="Severity">"error" or "warning".</param>
/// <param name="Message">The message.</param>
/// <param name="File">The file, relative to the service folder when it is inside it; null for a project-level diagnostic.</param>
/// <param name="Line">The line, or null.</param>
/// <param name="Column">The column, or null.</param>
/// <param name="Project">The project, relative to the service folder, or null.</param>
public sealed record BuildDiagnostic(string Id, string Severity, string Message, string? File, int? Line, int? Column, string? Project)
{
    /// <summary>Gets whether this is one of the factory's architecture or generator rules (VBB....).</summary>
    public bool IsArchitectureRule => Id.StartsWith("VBB", StringComparison.Ordinal);
}

/// <summary>A test that failed.</summary>
/// <param name="Name">The test name.</param>
/// <param name="Message">The first lines of its error message.</param>
public sealed record FailedTest(string Name, string Message);

/// <summary>What the test run reported.</summary>
/// <param name="Ran">Whether the tests ran (they do not when the build fails).</param>
/// <param name="Succeeded">Whether `dotnet test` exited with 0.</param>
/// <param name="Passed">Tests passed.</param>
/// <param name="Failed">Tests failed.</param>
/// <param name="Skipped">Tests skipped.</param>
/// <param name="FailedTests">Up to 25 failed tests, with their messages.</param>
public sealed record TestSummary(bool Ran, bool Succeeded, int Passed, int Failed, int Skipped, IReadOnlyList<FailedTest> FailedTests);

/// <summary>The result of verify_service.</summary>
/// <param name="Path">The verified folder or file, relative to the workspace.</param>
/// <param name="BuildSucceeded">Whether the build succeeded.</param>
/// <param name="Errors">Distinct errors.</param>
/// <param name="Warnings">Distinct warnings.</param>
/// <param name="ArchitectureFindings">The VBB findings: architecture rules and generator diagnostics.</param>
/// <param name="OtherDiagnostics">Up to 100 other errors and warnings.</param>
/// <param name="Tests">The test results.</param>
/// <param name="Summary">One line that says how it went.</param>
/// <param name="OutputTail">The last lines of the output when something failed without a parsed diagnostic.</param>
public sealed record VerifyResult(
    string Path,
    bool BuildSucceeded,
    int Errors,
    int Warnings,
    IReadOnlyList<BuildDiagnostic> ArchitectureFindings,
    IReadOnlyList<BuildDiagnostic> OtherDiagnostics,
    TestSummary Tests,
    string Summary,
    string? OutputTail);

/// <summary>Builds and tests a service with the .NET CLI and turns the output into structured results.</summary>
public static partial class ServiceVerifier
{
    private const int MaxOtherDiagnostics = 100;
    private const int MaxFailedTests = 25;

    /// <summary>Runs `dotnet build` (not incremental, so analyzer findings are always reported) and `dotnet test`.</summary>
    /// <param name="target">The full path of a folder, solution or project.</param>
    /// <param name="relativePath">The path to report.</param>
    /// <param name="runTests">Whether to run the tests after a successful build.</param>
    /// <param name="progress">Receives "building" and "testing".</param>
    /// <param name="cancellationToken">Stops the build or test run.</param>
    /// <returns>The result.</returns>
    public static async Task<VerifyResult> VerifyAsync(
        string target, string relativePath, bool runTests, Action<string>? progress, CancellationToken cancellationToken)
    {
        string baseFolder = Directory.Exists(target) ? target : System.IO.Path.GetDirectoryName(target)!;

        progress?.Invoke("building");
        ProcessResult build = await Dotnet.RunAsync(
            ["build", target, "--no-incremental", "-nologo", "-clp:NoSummary", "-v:quiet"],
            capture: true,
            workingDirectory: baseFolder,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        IReadOnlyList<BuildDiagnostic> diagnostics = ParseDiagnostics(build.Output, baseFolder);

        TestSummary tests = new(Ran: false, Succeeded: false, 0, 0, 0, []);
        string? tail = null;
        if (build.Succeeded && runTests)
        {
            progress?.Invoke("testing");
            ProcessResult test = await Dotnet.RunAsync(
                ["test", target, "--no-build", "-nologo"],
                capture: true,
                workingDirectory: baseFolder,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            tests = ParseTests(test.Output, test.Succeeded);
            if (!test.Succeeded && tests.Failed == 0)
            {
                tail = Tail(test.Output);
            }
        }
        else if (!build.Succeeded && !diagnostics.Any(d => d.Severity == "error"))
        {
            tail = Tail(build.Output);
        }

        int errors = diagnostics.Count(d => d.Severity == "error");
        int warnings = diagnostics.Count(d => d.Severity == "warning");
        List<BuildDiagnostic> architecture = [.. diagnostics.Where(d => d.IsArchitectureRule)];
        List<BuildDiagnostic> other = [.. diagnostics.Where(d => !d.IsArchitectureRule).OrderBy(d => d.Severity == "error" ? 0 : 1).Take(MaxOtherDiagnostics)];

        string summary = !build.Succeeded
            ? $"Build failed: {errors} error(s), {warnings} warning(s), {architecture.Count} architecture finding(s)."
            : !runTests
                ? $"Build succeeded: {warnings} warning(s), {architecture.Count} architecture finding(s). Tests not run."
                : tests.Succeeded
                    ? $"Build succeeded and {tests.Passed} test(s) passed ({tests.Skipped} skipped)."
                    : $"Build succeeded; tests failed: {tests.Failed} failed, {tests.Passed} passed.";

        return new VerifyResult(relativePath, build.Succeeded, errors, warnings, architecture, other, tests, summary, tail);
    }

    /// <summary>Parses MSBuild's canonical error and warning lines, without duplicates.</summary>
    /// <param name="output">The build output.</param>
    /// <param name="baseFolder">Paths inside this folder are made relative to it.</param>
    /// <returns>The diagnostics, in order of appearance.</returns>
    internal static IReadOnlyList<BuildDiagnostic> ParseDiagnostics(string output, string baseFolder)
    {
        List<BuildDiagnostic> diagnostics = [];
        HashSet<BuildDiagnostic> seen = [];
        foreach (string line in output.Split('\n'))
        {
            Match match = DiagnosticLine().Match(line.TrimEnd('\r'));
            if (!match.Success)
            {
                continue;
            }

            string origin = match.Groups["origin"].Value.Trim();
            bool hasPosition = match.Groups["line"].Success;
            string? project = match.Groups["project"].Success ? RelativeTo(baseFolder, match.Groups["project"].Value) : null;
            bool originIsProject = !hasPosition && origin.EndsWith("proj", StringComparison.OrdinalIgnoreCase);
            BuildDiagnostic diagnostic = new(
                match.Groups["id"].Value,
                match.Groups["severity"].Value,
                match.Groups["message"].Value.Trim(),
                hasPosition || (!originIsProject && origin.Length > 0 && origin != "MSBUILD" && origin != "CSC") ? RelativeTo(baseFolder, origin) : null,
                hasPosition ? int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture) : null,
                hasPosition ? int.Parse(match.Groups["column"].Value, CultureInfo.InvariantCulture) : null,
                project ?? (originIsProject ? RelativeTo(baseFolder, origin) : null));
            if (seen.Add(diagnostic))
            {
                diagnostics.Add(diagnostic);
            }
        }

        return diagnostics;
    }

    /// <summary>Parses `dotnet test` (VSTest) console output.</summary>
    /// <param name="output">The test output.</param>
    /// <param name="succeeded">Whether `dotnet test` exited with 0.</param>
    /// <returns>The totals over every test assembly, and the failed tests.</returns>
    internal static TestSummary ParseTests(string output, bool succeeded)
    {
        int passed = 0, failed = 0, skipped = 0;
        List<FailedTest> failedTests = [];
        string[] lines = output.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        for (int i = 0; i < lines.Length; i++)
        {
            Match totals = TestTotalsLine().Match(lines[i]);
            if (totals.Success)
            {
                failed += int.Parse(totals.Groups["failed"].Value, CultureInfo.InvariantCulture);
                passed += int.Parse(totals.Groups["passed"].Value, CultureInfo.InvariantCulture);
                skipped += int.Parse(totals.Groups["skipped"].Value, CultureInfo.InvariantCulture);
                continue;
            }

            Match failedTest = FailedTestLine().Match(lines[i]);
            if (failedTest.Success && failedTests.Count < MaxFailedTests)
            {
                failedTests.Add(new FailedTest(failedTest.Groups["name"].Value, ErrorMessageAfter(lines, i + 1)));
            }
        }

        return new TestSummary(Ran: true, succeeded, passed, failed, skipped, failedTests);
    }

    private static string ErrorMessageAfter(string[] lines, int start)
    {
        int index = Array.FindIndex(lines, start, line => line.Trim() == "Error Message:");
        if (index < 0 || index > start + 3)
        {
            return string.Empty;
        }

        IEnumerable<string> message = lines.Skip(index + 1)
            .TakeWhile(line => line.Trim() is not ("Stack Trace:" or "") && !FailedTestLine().IsMatch(line))
            .Take(5)
            .Select(line => line.Trim());
        return string.Join(" ", message);
    }

    private static string RelativeTo(string baseFolder, string path)
    {
        string trimmed = path.Trim();
        if (!System.IO.Path.IsPathFullyQualified(trimmed))
        {
            return trimmed.Replace('\\', '/');
        }

        string relative = System.IO.Path.GetRelativePath(baseFolder, trimmed);
        return (relative.StartsWith("..", StringComparison.Ordinal) ? trimmed : relative).Replace('\\', '/');
    }

    private static string Tail(string output)
    {
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("\n", lines.TakeLast(30));
    }

    // path(line,col[,endLine,endCol]): error|warning ID: message [project]
    [GeneratedRegex(@"^\s*(?<origin>[^:(]*?(?::[\\/][^:(]*?)?)(?:\((?<line>\d+),(?<column>\d+)(?:,\d+,\d+)?\))?\s*:\s*(?<severity>error|warning)\s+(?<id>[A-Za-z]+\d+)\s*:\s*(?<message>.*?)(?:\s+\[(?<project>[^\[\]]+)\])?\s*$")]
    private static partial Regex DiagnosticLine();

    // Passed!  - Failed:     0, Passed:   132, Skipped:     0, Total:   132, Duration: 29 s - Name.Tests.dll (net11.0)
    [GeneratedRegex(@"^\s*(?:Passed|Failed)!\s+-\s+Failed:\s+(?<failed>\d+),\s+Passed:\s+(?<passed>\d+),\s+Skipped:\s+(?<skipped>\d+),\s+Total:\s+\d+")]
    private static partial Regex TestTotalsLine();

    //   Failed Namespace.Class.Test(args) [446 ms]
    [GeneratedRegex(@"^\s{2}Failed\s+(?<name>\S.*?)\s+\[[^\]]+\]\s*$")]
    private static partial Regex FailedTestLine();
}
