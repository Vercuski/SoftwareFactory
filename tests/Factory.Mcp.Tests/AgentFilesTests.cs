using System.Text.RegularExpressions;
using System.Text.Json;
using Factory.Core;
using Factory.Mcp;

namespace Factory.Mcp.Tests;

/// <summary>
/// Keeps agents/ in step with the analyzers and the catalog: each style's AGENTS.md names every VBB rule and no
/// other, each skill is well formed, and nothing assumes this repository exists.
/// </summary>
[TestFixture]
internal sealed partial class AgentFilesTests
{
    private static readonly string Agents = Path.Combine(RepositoryRoot(), "agents");
    private static readonly RuleCatalog Rules = new();

    private static readonly Dictionary<string, string[]> Skills = new(StringComparer.Ordinal)
    {
        ["vsca"] = ["add-ef-migration", "add-endpoint", "add-feature-slice", "fix-analyzer-findings"],
        ["onion"] = ["add-ef-migration", "add-endpoint", "add-use-case", "fix-analyzer-findings"],
    };

    private static IEnumerable<string> Styles() => StyleCatalog.Load().Styles.Select(style => style.Key);

    [Test]
    public void Every_style_in_the_catalog_has_agent_files() =>
        Assert.That(Directory.GetDirectories(Agents).Select(Path.GetFileName).Order(StringComparer.Ordinal), Is.EqualTo(Styles().Order(StringComparer.Ordinal)));

    [TestCaseSource(nameof(Styles))]
    public void Agents_md_names_exactly_the_rules_the_analyzers_and_generators_report(string style)
    {
        string text = File.ReadAllText(Path.Combine(Agents, style, "AGENTS.md"));
        Assert.That(RuleIds(text), Is.EqualTo(Rules.All.Select(rule => rule.Id)), "AGENTS.md must list every VBB rule, and only those.");
    }

    [TestCaseSource(nameof(Styles))]
    public void Every_rule_id_in_any_agent_file_exists(string style)
    {
        HashSet<string> known = [.. Rules.All.Select(rule => rule.Id)];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Agents, style), "*.md", SearchOption.AllDirectories))
        {
            Assert.That(RuleIds(File.ReadAllText(file)).Where(id => !known.Contains(id)), Is.Empty, file);
        }
    }

    [TestCaseSource(nameof(Styles))]
    public void Agents_md_uses_the_style_s_real_layer_order(string style)
    {
        // The same order the template's .editorconfig gives vbb_layers.
        string expected = style == "vsca" ? "Domain > Infrastructure > Presentation" : "Domain | Infrastructure > Application > Persistence > Presentation";
        Assert.That(File.ReadAllText(Path.Combine(Agents, style, "AGENTS.md")), Does.Contain(expected));
    }

    [TestCaseSource(nameof(Styles))]
    public void Claude_md_imports_agents_md_and_names_only_skills_that_exist(string style)
    {
        string text = File.ReadAllText(Path.Combine(Agents, style, "CLAUDE.md"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(text, Does.Contain("\n@AGENTS.md\n"));
            Assert.That(SkillMention().Matches(text).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal), Is.EqualTo(Skills[style]));
        }
    }

    [TestCaseSource(nameof(Styles))]
    public void Each_skill_has_frontmatter_with_its_folder_name_and_a_description(string style)
    {
        string folder = Path.Combine(Agents, style, ".claude", "skills");
        Assert.That(Directory.GetDirectories(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal), Is.EqualTo(Skills[style]));
        foreach (string skill in Skills[style])
        {
            Match frontmatter = Frontmatter().Match(File.ReadAllText(Path.Combine(folder, skill, "SKILL.md")).ReplaceLineEndings("\n"));
            Assert.That(frontmatter.Success, Is.True, $"{skill}: SKILL.md must start with --- frontmatter ---");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(frontmatter.Groups["name"].Value, Is.EqualTo(skill));
                Assert.That(frontmatter.Groups["description"].Value, Has.Length.InRange(40, 1024), skill);
            }
        }
    }

    [TestCaseSource(nameof(Styles))]
    public void Mcp_json_starts_the_factory_server_on_the_service_folder(string style)
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Agents, style, ".mcp.json")));
        JsonElement server = json.RootElement.GetProperty("mcpServers").GetProperty("factory");
        string[] args = [.. server.GetProperty("args").EnumerateArray().Select(a => a.GetString()!)];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(server.GetProperty("type").GetString(), Is.EqualTo("stdio"));
            Assert.That(args, Does.Contain("Vercuski.Factory.Mcp"));
            Assert.That(args.SkipWhile(a => a != "--workspace").Skip(1).FirstOrDefault(), Is.EqualTo("."));
        }
    }

    [TestCaseSource(nameof(Styles))]
    public void Agent_files_do_not_assume_the_factory_repository(string style)
    {
        // They are copied into generated services, which have no factory checkout.
        foreach (string file in Directory.EnumerateFiles(Path.Combine(Agents, style), "*", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            Assert.That(text, Does.Not.Match(@"\.\./|SoftwareFactory|Factory\.Cli|src/|docs/"), file);
        }
    }

    private static IEnumerable<string> RuleIds(string text) =>
        RuleId().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? folder = new(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Factory.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("Factory.slnx not found above " + AppContext.BaseDirectory);
    }

    [GeneratedRegex(@"\bVBB\d{4}\b")]
    private static partial Regex RuleId();

    [GeneratedRegex(@"`(add-[a-z-]+|fix-[a-z-]+)`")]
    private static partial Regex SkillMention();

    [GeneratedRegex(@"\A---\nname: (?<name>[a-z0-9-]+)\ndescription: (?<description>[^\n]+)\n---\n")]
    private static partial Regex Frontmatter();
}
