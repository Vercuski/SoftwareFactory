using Factory.Mcp;

namespace Factory.Mcp.Tests;

[TestFixture]
internal sealed class ServiceVerifierTests
{
    private static readonly string Base = OperatingSystem.IsWindows() ? @"C:\work\Shop.Orders" : "/work/Shop.Orders";

    private static string In(params string[] parts) => Path.Combine([Base, .. parts]);

    [Test]
    public void Diagnostics_are_parsed_with_their_position_and_project()
    {
        string output = $"""
            {In("Shop.Orders.Presentation.API", "Features", "Orders", "GetOrder.cs")}(12,18): error VBB1004: 'Handler' implements 'ISliceHandler' and must be sealed [{In("Shop.Orders.Presentation.API", "Shop.Orders.Presentation.API.csproj")}]
            {In("Shop.Orders.Domain", "Order.cs")}(3,1): warning CS1591: Missing XML comment for publicly visible type or member 'Order' [{In("Shop.Orders.Domain", "Shop.Orders.Domain.csproj")}]
            """;

        IReadOnlyList<BuildDiagnostic> diagnostics = ServiceVerifier.ParseDiagnostics(output, Base);

        Assert.That(diagnostics, Is.EqualTo(new[]
        {
            new BuildDiagnostic("VBB1004", "error", "'Handler' implements 'ISliceHandler' and must be sealed",
                "Shop.Orders.Presentation.API/Features/Orders/GetOrder.cs", 12, 18, "Shop.Orders.Presentation.API/Shop.Orders.Presentation.API.csproj"),
            new BuildDiagnostic("CS1591", "warning", "Missing XML comment for publicly visible type or member 'Order'",
                "Shop.Orders.Domain/Order.cs", 3, 1, "Shop.Orders.Domain/Shop.Orders.Domain.csproj"),
        }));
        Assert.That(diagnostics.Select(d => d.IsArchitectureRule), Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void Repeated_diagnostics_are_reported_once()
    {
        string line = $"{In("A", "B.cs")}(1,1): error CS0246: The type or namespace name 'X' could not be found [{In("A", "A.csproj")}]";

        Assert.That(ServiceVerifier.ParseDiagnostics(line + "\n" + line + "\r\n" + line, Base), Has.Count.EqualTo(1));
    }

    [Test]
    public void Project_and_msbuild_level_diagnostics_have_no_file()
    {
        string output = $"""
            {In("A", "A.csproj")} : error NU1101: Unable to find package Nope. No packages exist with this id in source(s): nuget.org
            MSBUILD : error MSB1009: Project file does not exist.
            """;

        IReadOnlyList<BuildDiagnostic> diagnostics = ServiceVerifier.ParseDiagnostics(output, Base);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "NU1101", "MSB1009" }));
            Assert.That(diagnostics.Select(d => d.File), Is.All.Null);
            Assert.That(diagnostics[0].Project, Is.EqualTo("A/A.csproj"));
        }
    }

    [Test]
    public void Other_output_is_ignored() =>
        Assert.That(ServiceVerifier.ParseDiagnostics("  Determining projects to restore...\nBuild succeeded.\n    0 Warning(s)", Base), Is.Empty);

    [Test]
    public void Test_totals_are_summed_over_assemblies_and_failures_keep_their_message()
    {
        const string output = """
              Failed Shop.Orders.Tests.OrderTests.Create_Should_Fail [12 ms]
              Error Message:
               Expected: 2
              But was:  3
              Stack Trace:
                 at Shop.Orders.Tests.OrderTests.Create_Should_Fail()
            Failed!  - Failed:     1, Passed:    10, Skipped:     2, Total:    13, Duration: 1 s - Shop.Orders.Tests.dll (net11.0)
            Passed!  - Failed:     0, Passed:     5, Skipped:     0, Total:     5, Duration: 1 s - Shop.Orders.Other.Tests.dll (net11.0)
            """;

        TestSummary summary = ServiceVerifier.ParseTests(output, succeeded: false);

        Assert.That(summary, Is.EqualTo(new TestSummary(true, false, 15, 1, 2, summary.FailedTests)));
        Assert.That(summary.FailedTests, Has.Count.EqualTo(1));
        Assert.That(summary.FailedTests[0].Name, Is.EqualTo("Shop.Orders.Tests.OrderTests.Create_Should_Fail"));
        Assert.That(summary.FailedTests[0].Message, Is.EqualTo("Expected: 2 But was:  3"));
    }
}
