using Factory.Core;
using Factory.Core.Registration;
using NUnit.Framework;

namespace Factory.Cli.Tests;

[TestFixture]
internal sealed class TemplateInspectorTests
{
    private const string Json = "content/.template.config/template.json";

    private static TemplateInspection Inspect(params (string Path, string? Text)[] changes) =>
        new TemplateInspector("Vercuski/SoftwareFactory").Inspect("Acme.Hexagonal", "1.2.0", TemplatePackage.Pack(changes));

    private static TemplateFinding Finding(TemplateInspection inspection, string check, FindingLevel level) =>
        inspection.Findings.First(finding => finding.Check == check && finding.Level == level);

    [Test]
    public void A_template_with_everything_passes_every_check()
    {
        TemplateInspection inspection = Inspect();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inspection.Findings.Where(finding => finding.Level != FindingLevel.Pass), Is.Empty);
            Assert.That(inspection.Usable, Is.True);
            Assert.That(inspection.GeneratesWithoutActions, Is.True);
            Assert.That(inspection.ShortName, Is.EqualTo("hexagonal"));
            Assert.That(inspection.WorkflowReferences, Is.EqualTo(new[] { "v1.3.1" }));
            Assert.That(inspection.Options, Is.EqualTo(new StyleOption[]
            {
                new("--database", "SqlServer|PostgreSql", "SqlServer"),
                new("--aspire", "true|false", "false"),
                new("--shared-packages", "true|false", "false"),
                new("--source-generators", "true|false", "false"),
                new("--ci", "none|github", "none"),
                new("--codeql", "true|false", "true"),
                new("--agents", "none|generic|claude", "none"),
            }));
        }
    }

    [Test]
    public void A_template_without_the_factory_features_is_usable_and_says_how_to_add_each()
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(symbols: string.Empty)), ("content/.github/workflows/pipeline.yml", null));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inspection.Usable, Is.True);
            Assert.That(inspection.Options, Is.Empty);
            Assert.That(
                inspection.Findings.Where(finding => finding.Level == FindingLevel.Recommended).Select(finding => finding.Check),
                Is.EqualTo(new[] { "Delivery pipeline", "CodeQL switch", "Agent files", "Shared packages", "Source generators and analyzers", "Aspire" }));
            Assert.That(inspection.Findings.Where(finding => finding.Level != FindingLevel.Pass).Select(finding => finding.Fix), Has.All.Not.Null);
        }
    }

    [Test]
    public void A_factory_option_with_other_values_is_reported()
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(symbols: """
            "ci": { "type": "parameter", "datatype": "choice", "defaultValue": "none", "choices": [ { "choice": "none" }, { "choice": "azure" } ] }
            """)));

        Assert.That(Finding(inspection, "Delivery pipeline", FindingLevel.Recommended).Detail, Does.Contain("none|azure"));
    }

    [TestCase("\"datatype\": \"string\", \"defaultValue\": \"x\"", "free text")]
    [TestCase("\"defaultValue\": \"x\"", "free text")]
    [TestCase("\"datatype\": \"choice\", \"choices\": [ { \"choice\": \"a\" } ]", "no default")]
    [TestCase("\"datatype\": \"choice\", \"defaultValue\": \"a|b\", \"choices\": [ { \"choice\": \"a|b\" } ]", "characters")]
    [TestCase("\"datatype\": \"choice\", \"defaultValue\": \"--force\", \"choices\": [ { \"choice\": \"--force\" } ]", "characters")]
    public void An_option_the_form_cannot_offer_is_left_out_and_blocks_only_when_it_must_be_given(string symbol, string reason)
    {
        TemplateInspection optional = Inspect((Json, TemplatePackage.TemplateJson(symbols: $"\"Region\": {{ \"type\": \"parameter\", {symbol} }}")));
        TemplateInspection required = Inspect((Json, TemplatePackage.TemplateJson(symbols: $"\"Region\": {{ \"type\": \"parameter\", \"isRequired\": true, {symbol} }}")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(optional.Options, Is.Empty);
            Assert.That(optional.Usable, Is.True);
            Assert.That(Finding(optional, "Options", FindingLevel.Recommended).Detail, Does.Contain("--Region").And.Contain(reason));
            Assert.That(required.Usable, Is.False);
            Assert.That(Finding(required, "Options", FindingLevel.Required).Detail, Does.Contain("--Region"));
        }
    }

    [Test]
    public void Hidden_options_are_not_offered_and_a_name_dotnet_new_uses_gets_its_prefix()
    {
        TemplateInspection inspection = Inspect(
            (Json, TemplatePackage.TemplateJson(symbols: "\"Secret\": { \"type\": \"parameter\", \"datatype\": \"bool\" }, \"force\": { \"type\": \"parameter\", \"datatype\": \"bool\" }")),
            ("content/.template.config/dotnetcli.host.json", "{ \"symbolInfo\": { \"Secret\": { \"isHidden\": \"true\" } } }"));

        Assert.That(inspection.Options.Select(option => option.Name), Is.EqualTo(new[] { "--param:force" }));
    }

    [TestCase("\"install\"")]
    [TestCase("\"--force\"")]
    [TestCase("\"a b\"")]
    [TestCase("null")]
    public void A_short_name_that_cannot_be_passed_to_dotnet_new_blocks(string shortName)
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(shortName: shortName)));

        Assert.That(inspection.Usable, Is.False);
    }

    [Test]
    public void The_first_of_several_short_names_is_used() =>
        Assert.That(Inspect((Json, TemplatePackage.TemplateJson(shortName: "[\"hex\", \"hexagonal\"]"))).ShortName, Is.EqualTo("hex"));

    [Test]
    public void A_template_without_a_source_name_blocks() =>
        Assert.That(Finding(Inspect((Json, TemplatePackage.TemplateJson(sourceName: "null"))), "Service name", FindingLevel.Required).Fix, Does.Contain("sourceName"));

    [Test]
    public void A_script_post_action_blocks()
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(extra: "\"postActions\": [ { \"actionId\": \"3a7c4b45-1f5d-4a30-959a-51b88e82b5d2\" } ],")));

        Assert.That(Finding(inspection, "Post-actions", FindingLevel.Required).Detail, Does.Contain("script"));
    }

    [TestCase("210D431B-A78B-4D2F-B762-4ED3E3EA9025", false)]
    [TestCase("AC1156F7-BB77-4DB8-B28F-24EEBCCA1E5C", true)]
    public void A_restore_is_allowed_but_not_run_here(string action, bool runsNothing)
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(extra: $"\"postActions\": [ {{ \"actionId\": \"{action}\" }} ],")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inspection.Usable, Is.True);
            Assert.That(inspection.GeneratesWithoutActions, Is.EqualTo(runsNothing));
        }
    }

    [TestCase("\"target\": \"../elsewhere\"")]
    [TestCase("\"target\": \"/etc\"")]
    [TestCase("\"modifiers\": [ { \"rename\": { \"a.txt\": \"..\\\\..\\\\a.txt\" } } ]")]
    public void Writing_outside_the_service_blocks(string source)
    {
        TemplateInspection inspection = Inspect((Json, TemplatePackage.TemplateJson(extra: $"\"sources\": [ {{ {source} }} ],")));

        Assert.That(Finding(inspection, "Output", FindingLevel.Required).Detail, Does.Contain("outside"));
    }

    [Test]
    public void An_item_template_next_to_the_solution_is_ignored_and_a_second_solution_blocks()
    {
        TemplateInspection item = Inspect(("slice/.template.config/template.json", "{ \"shortName\": \"slice\", \"tags\": { \"type\": \"item\" } }"));
        TemplateInspection second = Inspect(("other/.template.config/template.json", TemplatePackage.TemplateJson(shortName: "\"other\"")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(item.ShortName, Is.EqualTo("hexagonal"));
            Assert.That(item.Usable, Is.True);
            Assert.That(second.Usable, Is.False);
            Assert.That(Finding(second, "Template", FindingLevel.Required).Detail, Does.Contain("`hexagonal`").And.Contain("`other`"));
        }
    }

    [Test]
    public void A_package_with_no_template_blocks() =>
        Assert.That(Inspect((Json, null)).Findings, Has.Some.Matches<TemplateFinding>(finding => finding is { Check: "Template", Level: FindingLevel.Required }));

    [TestCase("not json")]
    [TestCase("[]")]
    [TestCase("{ \"shortName\": 5, \"tags\": 7 }")]
    public void A_template_that_cannot_be_read_blocks(string json) => Assert.That(Inspect((Json, json)).Usable, Is.False);

    [Test]
    public void A_file_that_is_not_a_package_blocks() =>
        Assert.That(new TemplateInspector("Vercuski/SoftwareFactory").Inspect("Acme", "1.0.0", [1, 2, 3]).Usable, Is.False);

    [Test]
    public void Another_target_framework_no_tests_and_no_package_type_are_recommendations()
    {
        TemplateInspection inspection = Inspect(
            ("content/Hexagonal.Api/Hexagonal.Api.csproj", "<Project><PropertyGroup><TargetFrameworks>net8.0;net9.0</TargetFrameworks></PropertyGroup></Project>"),
            ("content/Hexagonal.Tests/Hexagonal.Tests.csproj", null),
            ("Acme.Hexagonal.nuspec", "<package><metadata /></package>"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(inspection.Usable, Is.True);
            Assert.That(Finding(inspection, "Target framework", FindingLevel.Recommended).Detail, Does.Contain("net8.0").And.Contain("net9.0"));
            Assert.That(Finding(inspection, "Tests", FindingLevel.Recommended).Fix, Does.Contain("Microsoft.NET.Test.Sdk"));
            Assert.That(Finding(inspection, "Package type", FindingLevel.Recommended).Fix, Does.Contain("PackageType"));
        }
    }
}
