using Factory.Core;
using Factory.Portal.GitHub;
using Factory.Portal.Scorecards;
using Factory.Tests;

namespace Factory.Portal.Tests;

[TestFixture]
internal sealed class ScorecardTests
{
    private const string Factory = "Vercuski/SoftwareFactory";

    private static readonly StyleCatalog Styles = SampleStyles.Catalog;

    private static readonly DateOnly Today = new(2026, 12, 17);

    private static readonly GitHubRepository Repository = new(
        "orders", "acme/orders", null, new Uri("https://github.com/acme/orders"), "main", false, false, false, new GitHubAccount("acme"));

    private static string Pin => Styles.Find("vsca")!.Version;

    private static ServiceFacts Healthy() => new(
        Repository,
        CatalogInfo.ForNewService(Styles.Find("vsca")!, "Acme.Orders", []) with { Owner = "group:default/shop" },
        null,
        new GitHubWorkflowRun("Pipeline", "completed", "success", new Uri("https://github.com/acme/orders/actions/runs/1"), "main", new DateTimeOffset(2026, 12, 16, 0, 0, 0, TimeSpan.Zero)),
        Pipeline("v1.2.1", "v1.2.1"),
        "v1.2.1",
        HasAgentsFile: true,
        "CVE-2026-1 exp:2027-01-14\n");

    private static string Pipeline(params string[] refs) =>
        string.Join('\n', refs.Select((tag, index) => $"  job{index}:\n    uses: {Factory}/.github/workflows/dotnet-ci.yml@{tag}"));

    private static Dictionary<string, CheckResult> Evaluate(ServiceFacts facts) =>
        new Scorecard(Styles, Factory).Evaluate(facts, Today).ToDictionary(check => check.Name);

    private static CheckResult Check(ServiceFacts facts, string name) => Evaluate(facts)[name];

    [Test]
    public void A_service_that_is_up_to_date_passes_every_check()
    {
        IReadOnlyList<CheckResult> checks = new Scorecard(Styles, Factory).Evaluate(Healthy(), Today);

        Assert.That(checks.Select(check => check.Name), Is.EqualTo(Scorecard.CheckNames));
        Assert.That(checks.Where(check => check.Status != CheckStatus.Pass), Is.Empty);
    }

    [Test]
    public void A_missing_catalog_entry_fails_and_leaves_the_template_unknown()
    {
        ServiceFacts facts = Healthy() with { Catalog = null };

        Assert.That(Check(facts, "Catalog entry").Status, Is.EqualTo(CheckStatus.Fail));
        Assert.That(Check(facts, "Template version").Status, Is.EqualTo(CheckStatus.Warn));
    }

    [Test]
    public void An_unreadable_catalog_entry_says_why()
    {
        CheckResult check = Check(Healthy() with { Catalog = null, CatalogError = "kind is 'API', not Component." }, "Catalog entry");

        Assert.That(check.Status, Is.EqualTo(CheckStatus.Fail));
        Assert.That(check.Reason, Does.Contain("kind is 'API'"));
    }

    [Test]
    public void A_catalog_entry_without_an_owner_is_a_warning() =>
        Assert.That(Check(Healthy() with { Catalog = Healthy().Catalog! with { Owner = CatalogInfo.UnknownOwner } }, "Catalog entry").Status, Is.EqualTo(CheckStatus.Warn));

    [TestCase("1.0.0.0", CheckStatus.Warn, "now pins")]
    [TestCase("99.0.0", CheckStatus.Pass, "newer than")]
    [TestCase("not-a-version", CheckStatus.Warn, "the factory pins")]
    public void The_template_version_is_compared_with_the_pin(string version, CheckStatus status, string reason)
    {
        CatalogInfo catalog = Healthy().Catalog!;
        CatalogInfo changed = catalog with
        {
            Annotations = new Dictionary<string, string>(catalog.Annotations) { [CatalogInfo.TemplateVersionAnnotation] = version },
        };

        CheckResult check = Check(Healthy() with { Catalog = changed }, "Template version");

        Assert.That(check.Status, Is.EqualTo(status));
        Assert.That(check.Reason, Does.Contain(reason).And.Contain(Pin));
    }

    [Test]
    public void A_style_the_factory_does_not_know_fails()
    {
        CatalogInfo catalog = Healthy().Catalog!;
        CatalogInfo changed = catalog with
        {
            Annotations = new Dictionary<string, string>(catalog.Annotations) { [CatalogInfo.StyleAnnotation] = "hexagonal" },
        };

        Assert.That(Check(Healthy() with { Catalog = changed }, "Template version").Status, Is.EqualTo(CheckStatus.Fail));
    }

    [TestCase("failure", CheckStatus.Fail)]
    [TestCase("timed_out", CheckStatus.Fail)]
    [TestCase("cancelled", CheckStatus.Warn)]
    [TestCase(null, CheckStatus.Warn)]
    public void Continuous_integration_follows_the_latest_run(string? conclusion, CheckStatus status) =>
        Assert.That(Check(Healthy() with { LatestRun = Healthy().LatestRun! with { Conclusion = conclusion } }, "Continuous integration").Status, Is.EqualTo(status));

    [Test]
    public void No_run_at_all_is_a_warning() =>
        Assert.That(Check(Healthy() with { LatestRun = null }, "Continuous integration").Reason, Does.Contain("No workflow run has completed on main"));

    [TestCase(new[] { "v1.0.0", "v1.0.0" }, "v1.2.1", CheckStatus.Warn, "the newest is v1.2.1")]
    [TestCase(new[] { "v1.0.0", "v1.2.1" }, "v1.2.1", CheckStatus.Fail, "different factory releases")]
    [TestCase(new[] { "main" }, "v1.2.1", CheckStatus.Warn, "not at a release tag")]
    [TestCase(new[] { "v1.2.1" }, null, CheckStatus.Pass, "could not be read")]
    [TestCase(new[] { "v1.10.0" }, "v1.9.0", CheckStatus.Pass, "newest factory release")]
    public void Factory_workflows_are_compared_with_the_newest_release(string[] refs, string? latest, CheckStatus status, string reason)
    {
        CheckResult check = Check(Healthy() with { Pipeline = Pipeline(refs), LatestFactoryTag = latest }, "Factory workflows");

        Assert.That(check.Status, Is.EqualTo(status));
        Assert.That(check.Reason, Does.Contain(reason));
    }

    [Test]
    public void A_pipeline_that_does_not_call_the_factory_is_a_warning()
    {
        Assert.That(Check(Healthy() with { Pipeline = null }, "Factory workflows").Status, Is.EqualTo(CheckStatus.Warn));
        Assert.That(Check(Healthy() with { Pipeline = "jobs:\n  build:\n    uses: someone/else/.github/workflows/ci.yml@v1.0.0" }, "Factory workflows").Reason, Does.Contain("does not call"));
    }

    [Test]
    public void A_missing_agents_file_is_a_warning() =>
        Assert.That(Check(Healthy() with { HasAgentsFile = false }, "Agent instructions").Status, Is.EqualTo(CheckStatus.Warn));

    [TestCase(null, CheckStatus.Pass, "no .trivyignore")]
    [TestCase("# only comments\n\n", CheckStatus.Pass, "no exceptions")]
    [TestCase("CVE-1 exp:2026-12-16 # expired yesterday\nCVE-2 exp:2027-02-01", CheckStatus.Fail, "CVE-1 (2026-12-16)")]
    [TestCase("CVE-1 exp:2026-12-17\nCVE-2", CheckStatus.Warn, "without an exp: date: CVE-2")]
    [TestCase("CVE-1 exp:2027-03-01\r\nCVE-2 exp:2027-02-01\r\n", CheckStatus.Pass, "2 exceptions, all dated; the first expires 2027-02-01")]
    public void Scan_exceptions_must_have_dates_that_have_not_passed(string? trivyIgnore, CheckStatus status, string reason)
    {
        CheckResult check = Check(Healthy() with { TrivyIgnore = trivyIgnore }, "Scan exceptions");

        Assert.That(check.Status, Is.EqualTo(status));
        Assert.That(check.Reason, Does.Contain(reason));
    }

    [Test]
    public void The_newest_release_tag_is_chosen_by_version_not_by_name() =>
        Assert.That(Scorecard.NewestReleaseTag(["v1.9.0", "v1.10.0", "v2.0.0-rc.1", "latest", "v1.2.1"]), Is.EqualTo("v1.10.0"));
}
