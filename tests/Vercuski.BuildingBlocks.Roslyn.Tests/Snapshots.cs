using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;

namespace Vercuski.BuildingBlocks.Roslyn.Tests;

/// <summary>
/// Compares generated sources with the reviewed copies under Snapshots/. A missing or different snapshot fails the
/// test and writes the new output next to it as .received.cs; review it, then rename it to .verified.cs (or run the
/// tests with VBB_ACCEPT_SNAPSHOTS=1 to do that for every snapshot).
/// </summary>
internal static class Snapshots
{
    public static void Match(GeneratorDriver driver, string name, [CallerFilePath] string callerPath = "")
    {
        var result = driver.GetRunResult();
        Assert.That(result.Diagnostics, Is.Empty, "The generators reported diagnostics.");

        var directory = Path.Combine(Path.GetDirectoryName(callerPath)!, "Snapshots");
        Directory.CreateDirectory(directory);
        var accept = Environment.GetEnvironmentVariable("VBB_ACCEPT_SNAPSHOTS") == "1";
        var mismatches = new List<string>();

        // The attribute definitions are fixed text; the snapshots cover what the generators write per method.
        foreach (var generated in result.Results.SelectMany(r => r.GeneratedSources).Where(s => !s.HintName.Contains("Attribute", StringComparison.Ordinal)))
        {
            var stem = $"{name}.{Path.GetFileNameWithoutExtension(generated.HintName)}";
            var verified = Path.Combine(directory, stem + ".verified.cs");
            var received = Path.Combine(directory, stem + ".received.cs");
            var actual = Normalize(generated.SourceText.ToString());

            if (File.Exists(verified) && Normalize(File.ReadAllText(verified)) == actual)
            {
                File.Delete(received);
                continue;
            }

            File.WriteAllText(accept ? verified : received, actual);
            if (!accept)
            {
                mismatches.Add(received);
            }
        }

        Assert.That(mismatches, Is.Empty, "Generated code differs from its snapshot; review the .received.cs files.");
    }

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd() + "\n";
}
