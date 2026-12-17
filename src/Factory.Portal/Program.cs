using Factory.Core;
using Factory.Portal;
using Factory.Portal.Catalog;
using Factory.Portal.Components;
using Factory.Portal.Creation;
using Factory.Portal.GitHub;
using Microsoft.Extensions.Options;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// `dotnet run` serves wwwroot from the project folders in every environment, not only Development; a published app
// (and its container image) has no such manifest and serves its own wwwroot.
builder.WebHost.UseStaticWebAssets();

builder.Services.AddOptions<PortalOptions>()
    .Bind(builder.Configuration.GetSection(PortalOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(options => !string.IsNullOrWhiteSpace(options.GitHub.Owner), "Set Portal:GitHub:Owner to the GitHub user or organization to list.")
    .ValidateOnStart();

builder.Services.AddSingleton(StyleCatalog.Load());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<GitHubClient>((services, http) =>
{
    GitHubOptions github = services.GetRequiredService<IOptions<PortalOptions>>().Value.GitHub;
    GitHubClient.Configure(http, github);
});
builder.Services.AddScoped<ServiceCatalog>();
builder.Services.AddSingleton<ServiceGenerator>();

builder.Services.AddRazorComponents();
builder.Services.AddHealthChecks();

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseAntiforgery();

app.MapStaticAssets();
app.MapHealthChecks("/health");
app.MapServiceGeneration();
app.MapRefresh();
app.MapRazorComponents<App>();

await app.RunAsync();

/// <summary>The portal's entry point, visible to the tests' WebApplicationFactory.</summary>
public partial class Program;
