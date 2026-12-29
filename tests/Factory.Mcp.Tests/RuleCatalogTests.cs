using Factory.Core;
using Factory.Mcp;
using Factory.Tests;
using ModelContextProtocol;
using Vercuski.BuildingBlocks.Analyzers;

namespace Factory.Mcp.Tests;

[TestFixture]
internal sealed class RuleCatalogTests
{
    private static readonly RuleCatalog Rules = new();

    private static readonly string[] ExpectedIds =
        ["VBB0001", "VBB0101", "VBB0102", "VBB0103", "VBB1001", "VBB1002", "VBB1003", "VBB1004", "VBB1005", "VBB1006", "VBB1007"];

    [Test]
    public void Every_analyzer_and_generator_rule_is_loaded() =>
        Assert.That(Rules.All.Select(rule => rule.Id), Is.EqualTo(ExpectedIds));

    [Test]
    public void Analyzer_rules_match_their_descriptors()
    {
        RuleDescriptor rule = Rules.Find("vbb1004")!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(rule.Title, Is.EqualTo(Vercuski.BuildingBlocks.Analyzers.Rules.MustBeSealed.Title.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(rule.Description, Is.EqualTo(Vercuski.BuildingBlocks.Analyzers.Rules.MustBeSealed.Description.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(rule.Source, Is.EqualTo("analyzer"));
            Assert.That(rule.DefaultSeverity, Is.EqualTo("Warning"));
            Assert.That(rule.HelpLink, Does.EndWith("#vbb1004"));
        }
    }

    [Test]
    public void Generator_rules_are_loaded_with_their_severity()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Rules.Find("VBB0103")!.Source, Is.EqualTo("generator"));
            Assert.That(Rules.Find("VBB0103")!.DefaultSeverity, Is.EqualTo("Error"));
            Assert.That(Rules.Find("VBB0102")!.DefaultSeverity, Is.EqualTo("Warning"));
        }
    }

    [Test]
    public void Only_sealing_and_suffix_rules_have_code_fixes() =>
        Assert.That(Rules.All.Where(rule => rule.HasCodeFix).Select(rule => rule.Id), Is.EqualTo(new[] { "VBB1004", "VBB1006" }));

    [Test]
    public void Every_rule_has_fix_guidance_and_no_guidance_names_a_missing_rule() =>
        Assert.That(RuleGuidance.Fixes.Keys.Order(StringComparer.Ordinal), Is.EqualTo(Rules.All.Select(rule => rule.Id)));

    [Test]
    public void Analyzer_rules_name_their_editorconfig_key_and_generator_rules_none()
    {
        foreach (RuleDescriptor rule in Rules.All)
        {
            string? key = RuleGuidance.Fixes[rule.Id].ConfigurationKey;
            Assert.That(key is null, Is.EqualTo(rule.Source == "generator"), rule.Id);
        }
    }

    [Test]
    public void Explain_rule_returns_the_descriptor_and_the_fix()
    {
        RuleExplanation explanation = Tools().ExplainRule("VBB1007");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(explanation.Rule.Title, Is.EqualTo("Handler does not depend on a port"));
            Assert.That(explanation.ConfigurationKey, Is.EqualTo("vbb_handler_ports"));
            Assert.That(explanation.HowToFix, Does.Contain("constructor"));
        }
    }

    [Test]
    public void Explain_rule_lists_the_known_rules_for_an_unknown_id() =>
        Assert.That(() => Tools().ExplainRule("VBB9999"), Throws.TypeOf<McpException>().With.Message.Contains("VBB1007"));

    private static FactoryTools Tools() => new(new Workspace(Path.GetTempPath()), SampleStyles.Catalog, Rules);
}
