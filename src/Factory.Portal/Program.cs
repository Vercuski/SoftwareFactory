using Factory.Core;
using Factory.Portal;
using Factory.Portal.Auth;
using Factory.Portal.Catalog;
using Factory.Portal.Components;
using Factory.Portal.Creation;
using Factory.Portal.Database;
using Factory.Portal.GitHub;
using Factory.Portal.Registration;
using Microsoft.Extensions.Options;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// User secrets hold the OAuth app's client secret on a developer's machine. The host reads them only in Development,
// and `dotnet run` runs this portal in Production, so read them in every environment; a container has none. Environment
// variables and the command line are added again after them, so they still win, as in Development.
if (!builder.Environment.IsDevelopment())
{
    builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true, reloadOnChange: false);
    builder.Configuration.AddEnvironmentVariables();
    builder.Configuration.AddCommandLine(args);
}

// `dotnet run` serves wwwroot from the project folders in every environment, not only Development; a published app
// (and its container image) has no such manifest and serves its own wwwroot.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddOptions<PortalOptions>()
    .Bind(builder.Configuration.GetSection(PortalOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(options => !string.IsNullOrWhiteSpace(options.GitHub.Owner), "Set Portal:GitHub:Owner to the GitHub user or organization to list.")
    .ValidateOnStart();

// Sign-in is set up, or not, once at startup: it decides which endpoints need a signed-in user.
PortalOptions startupOptions = builder.Configuration.GetSection(PortalOptions.SectionName).Get<PortalOptions>() ?? new PortalOptions();
builder.Services.AddPortalAuthentication(startupOptions);

// The catalog comes from the configuration database. Each request sees one version of it: the middleware below reads a
// new one when it is due, before the request's services ask for it.
builder.Services.AddSingleton<CurrentStyles>();
builder.Services.AddScoped(services => services.GetRequiredService<CurrentStyles>().Catalog);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<GitHubClient>((services, http) =>
{
    GitHubOptions github = services.GetRequiredService<IOptions<PortalOptions>>().Value.GitHub;
    GitHubClient.Configure(http, github);
}).AddHttpMessageHandler<GitHubTokenHandler>();
builder.Services.AddScoped<GitHubAccess>();
builder.Services.AddTransient<GitHubTokenHandler>();
builder.Services.AddScoped<ServiceCatalog>();
builder.Services.AddSingleton(services => new ServiceGenerator(
    () => services.GetRequiredService<CurrentStyles>().Catalog, services.GetRequiredService<ILogger<ServiceGenerator>>()));
builder.Services.AddScoped<RepositoryPublisher>();
builder.Services.AddConfigurationDatabase();
builder.Services.AddTemplateRegistration();

builder.Services.AddRazorComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks();

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.UseDatabaseSetup();
app.UseCurrentStyles();

app.MapStaticAssets().AllowAnonymous();
app.MapHealthChecks("/health").AllowAnonymous();
app.MapPortalSignIn(startupOptions);
app.MapDatabaseSetup(startupOptions);
app.MapServiceGeneration();
app.MapRepositoryCreation(startupOptions);
app.MapTemplateRegistration(startupOptions);
app.MapStyleCatalog();
app.MapRefresh();
app.MapRazorComponents<App>();

await app.RunAsync();

/// <summary>The portal's entry point, visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
