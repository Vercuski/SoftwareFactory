using System.Net;
using System.Security.Claims;
using Factory.Portal.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.Portal.Tests;

// With an OAuth app configured, every page needs a signed-in user with an allowed login.
[TestFixture]
internal sealed class SignInTests
{
    private FakeGitHub github = null!;
    private WebApplicationFactory<Program> portal = null!;

    [SetUp]
    public void SetUp()
    {
        github = PortalPagesTests.Acme();
        portal = PortalPagesTests.Portal(
            github,
            ("Portal:GitHub:ClientId", "test-client"),
            ("Portal:GitHub:ClientSecret", "test-secret"),
            ("Portal:AllowedLogins:0", "octocat"),
            ("Portal:AllowedLogins:1", "Hubot"));
    }

    [TearDown]
    public void TearDown()
    {
        portal.Dispose();
        github.Dispose();
    }

    private HttpClient Client() => portal.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [TestCase("/")]
    [TestCase("/services/orders")]
    [TestCase("/create/vsca")]
    [TestCase("/templates/register")]
    [TestCase("/setup")]
    [TestCase("/setup/2-create-schema.sql")]
    [TestCase("/services/orders/settings")]
    public async Task Pages_send_a_visitor_to_GitHub_to_sign_in(string path)
    {
        using HttpClient client = Client();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        string location = response.Headers.Location!.ToString();
        Assert.That(location, Does.StartWith("https://github.com/login/oauth/authorize"));
        Assert.That(location, Does.Contain("client_id=test-client").And.Contain("scope=repo workflow"));
        Assert.That(github.Requests, Is.Empty, "Nothing is read from GitHub for a visitor.");
    }

    [TestCase("/create/repository")]
    [TestCase("/templates/inspect")]
    [TestCase("/templates/propose")]
    [TestCase("/templates/configure")]
    [TestCase("/setup/connect")]
    [TestCase("/setup/check")]
    [TestCase("/services/orders/settings")]
    public async Task Forms_need_sign_in_too(string path)
    {
        using HttpClient client = Client();
        using FormUrlEncodedContent form = new([KeyValuePair.Create("style", "vsca"), KeyValuePair.Create("name", "Acme.Orders")]);

        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), form);

        Assert.That(response.StatusCode, Is.AnyOf(HttpStatusCode.Redirect, HttpStatusCode.BadRequest));
        Assert.That(github.Calls, Is.Empty);
    }

    [TestCase("/health", HttpStatusCode.OK)]
    [TestCase("/access-denied", HttpStatusCode.OK)]
    public async Task Health_and_the_access_denied_page_stay_open(string path, HttpStatusCode status)
    {
        using HttpClient client = Client();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));

        Assert.That(response.StatusCode, Is.EqualTo(status));
    }

    [TestCase("octocat", true)]
    [TestCase("OctoCat", true)]
    [TestCase("hubot", true)]
    [TestCase("mallory", false)]
    public async Task Only_allowed_logins_pass_the_policy(string login, bool allowed)
    {
        IAuthorizationService authorization = portal.Services.GetRequiredService<IAuthorizationService>();
        ClaimsPrincipal user = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, login)], "GitHub"));

        AuthorizationResult result = await authorization.AuthorizeAsync(user, PortalAuthentication.AllowedLoginPolicy);

        Assert.That(result.Succeeded, Is.EqualTo(allowed));
    }

    [Test]
    public async Task A_visitor_who_is_not_signed_in_fails_the_policy()
    {
        IAuthorizationService authorization = portal.Services.GetRequiredService<IAuthorizationService>();

        AuthorizationResult result = await authorization.AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), PortalAuthentication.AllowedLoginPolicy);

        Assert.That(result.Succeeded, Is.False);
    }

    [Test]
    public void No_allowed_logins_lets_nobody_in()
    {
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme", ClientId = "id", ClientSecret = "secret" } };

        Assert.That(options.SignInConfigured, Is.True);
        Assert.That(options.IsAllowed("acme"), Is.False);
        Assert.That(new PortalOptions().SignInConfigured, Is.False);
    }

    [TestCase("/services/orders", "/services/orders")]
    [TestCase("//evil.example", "/")]
    [TestCase("/\\evil.example", "/")]
    [TestCase("https://evil.example", "/")]
    [TestCase(null, "/")]
    public void Return_paths_stay_in_the_portal(string? path, string expected) =>
        Assert.That(PortalAuthentication.LocalPath(path), Is.EqualTo(expected));

    [TestCase("repo,workflow", true)]
    [TestCase("workflow,repo,read:org", true)]
    [TestCase("repo", false)]
    [TestCase(null, false)]
    public void A_sign_in_needs_every_scope(string? granted, bool enough)
    {
        ClaimsIdentity identity = new([new Claim(ClaimTypes.Name, "octocat")], "Cookies");
        if (granted is not null)
        {
            identity.AddClaim(new Claim(PortalAuthentication.ScopesClaim, granted));
        }

        Assert.That(PortalAuthentication.HasScopes(new ClaimsPrincipal(identity)), Is.EqualTo(enough));
    }
}
