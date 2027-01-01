using System.Collections.Concurrent;
using System.Net;
using Factory.Core.Registration;
using Factory.Portal.Auth;
using Factory.Portal.Database;
using Factory.Portal.GitHub;
using Microsoft.AspNetCore.Mvc;

namespace Factory.Portal.Registration;

/// <summary>Keeps reports for an hour, so that a report has an address and the package is not checked twice.</summary>
/// <param name="time">The clock.</param>
public sealed class RegistrationReports(TimeProvider time)
{
    private const int Most = 100;

    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<Guid, (TemplateRegistration Registration, DateTimeOffset At)> reports = new();

    /// <summary>Keeps a report.</summary>
    /// <param name="registration">The report.</param>
    /// <returns>Its ID.</returns>
    public Guid Add(TemplateRegistration registration)
    {
        DateTimeOffset now = time.GetUtcNow();
        foreach (Guid old in reports.OrderByDescending(report => report.Value.At).Where((report, index) => index >= Most - 1 || now - report.Value.At > KeepFor).Select(report => report.Key))
        {
            reports.TryRemove(old, out _);
        }

        Guid id = Guid.NewGuid();
        reports[id] = (registration, now);
        return id;
    }

    /// <summary>Returns a report to the user who asked for it.</summary>
    /// <param name="id">The ID.</param>
    /// <param name="login">The signed-in user, or null without sign-in.</param>
    /// <returns>The report, or null when there is none, or it is too old or someone else's.</returns>
    public TemplateRegistration? Find(Guid id, string? login) =>
        reports.TryGetValue(id, out (TemplateRegistration Registration, DateTimeOffset At) report)
        && time.GetUtcNow() - report.At <= KeepFor
        && string.Equals(report.Registration.Login, login, StringComparison.OrdinalIgnoreCase)
            ? report.Registration
            : null;
}

/// <summary>Adds template registration to the portal.</summary>
public static class RegistrationEndpoints
{
    /// <summary>The page's address.</summary>
    public const string Page = "/templates/register";

    /// <summary>The form field with the style's name.</summary>
    public const string NameField = "name";

    /// <summary>The form field with the style's description.</summary>
    public const string DescriptionField = "description";

    /// <summary>The form field with the package's address.</summary>
    public const string PackageField = "package";

    /// <summary>The form field with the style key.</summary>
    public const string KeyField = "key";

    /// <summary>The form field with a report's ID.</summary>
    public const string ReportField = "report";

    /// <summary>Adds the services.</summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddTemplateRegistration(this IServiceCollection services)
    {
        services.AddSingleton<RegistrationReports>();
        services.AddScoped<TemplateRegistrar>();
        services.AddHttpClient<NuGetGallery>(http =>
            {
                http.Timeout = TimeSpan.FromMinutes(1);
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Factory.Portal/1.0");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
        return services;
    }

    /// <summary>
    /// Maps <c>POST /templates/inspect</c>, which checks a package and goes to its report,
    /// <c>POST /templates/configure</c>, which saves its settings in the database, and <c>POST /templates/propose</c>,
    /// which does that and opens the pull request, and needs a signed-in user.
    /// </summary>
    /// <param name="endpoints">The app.</param>
    /// <param name="options">The portal settings, as configured at startup.</param>
    /// <returns>The app.</returns>
    public static IEndpointRouteBuilder MapTemplateRegistration(this IEndpointRouteBuilder endpoints, PortalOptions options)
    {
        endpoints.MapPost("/templates/inspect", InspectAsync).DisableRequestTimeout();
        endpoints.MapPost("/templates/configure", ConfigureAsync);
        IEndpointConventionBuilder propose = endpoints.MapPost("/templates/propose", ProposeAsync).DisableRequestTimeout();
        if (options.SignInConfigured)
        {
            propose.RequireAuthorization(PortalAuthentication.AllowedLoginPolicy);
        }

        return endpoints;
    }

    private static async Task<IResult> InspectAsync(
        [FromForm] IFormCollection form, TemplateRegistrar registrar, RegistrationReports reports, GitHubAccess access, CancellationToken cancellationToken)
    {
        TemplateRequest request = new(
            form[NameField].ToString().Trim(), form[DescriptionField].ToString().Trim(), form[PackageField].ToString().Trim(), form[KeyField].ToString().Trim());
        try
        {
            TemplateRegistration registration = await registrar.InspectAsync(request, access.Login, cancellationToken).ConfigureAwait(false);
            return Results.LocalRedirect($"{Page}/{reports.Add(registration)}");
        }
        catch (RegistrationException exception)
        {
            return Results.LocalRedirect(Page + QueryString.Create(new Dictionary<string, string?>
            {
                [NameField] = request.Name,
                [DescriptionField] = request.Description,
                [PackageField] = request.PackageAddress,
                [KeyField] = request.Key,
                ["error"] = exception.Message,
            }));
        }
    }

    private static async Task<IResult> ConfigureAsync(
        [FromForm] IFormCollection form, RegistrationReports reports, SettingsStore settings, GitHubAccess access, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(form[ReportField].ToString(), out Guid id) || reports.Find(id, access.Login) is not { } registration)
        {
            return Results.LocalRedirect($"{Page}?error={Uri.EscapeDataString("That report has expired. Check the package again.")}");
        }

        return await SaveSettingsAsync(form, registration, settings, access, cancellationToken).ConfigureAwait(false) is { } problem
            ? Results.LocalRedirect($"{Page}/{id}?error={Uri.EscapeDataString(problem)}")
            : Results.LocalRedirect($"{Page}/{id}?saved=true");
    }

    private static async Task<string?> SaveSettingsAsync(
        IFormCollection form, TemplateRegistration registration, SettingsStore settings, GitHubAccess access, CancellationToken cancellationToken)
    {
        if (!registration.CanRegister)
        {
            return "The report has required changes, so this template cannot be registered yet.";
        }

        try
        {
            await settings.SaveTemplateAsync(registration.Style!, registration.Inspection.Settings, SettingInput.Read(form), access.Login, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception exception) when (exception is SettingsException or DatabaseUnavailableException)
        {
            return $"The settings were not saved. {exception.Message}";
        }
    }

    private static async Task<IResult> ProposeAsync(
        [FromForm] IFormCollection form, TemplateRegistrar registrar, RegistrationReports reports, SettingsStore settings, GitHubAccess access, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(form[ReportField].ToString(), out Guid id) || reports.Find(id, access.Login) is not { } registration)
        {
            return Results.LocalRedirect($"{Page}?error={Uri.EscapeDataString("That report has expired. Check the package again.")}");
        }

        if (access.Login is null)
        {
            return Results.LocalRedirect($"{Page}/{id}?error={Uri.EscapeDataString("Opening a pull request needs GitHub sign-in, which is not set up. See docs/portal.md.")}");
        }

        // First, because saving again does no harm when the pull request fails, and a second pull request would.
        if (await SaveSettingsAsync(form, registration, settings, access, cancellationToken).ConfigureAwait(false) is { } problem)
        {
            return Results.LocalRedirect($"{Page}/{id}?error={Uri.EscapeDataString(problem)}");
        }

        try
        {
            GitHubPullRequest opened = await registrar.ProposeAsync(registration, cancellationToken).ConfigureAwait(false);
            return Results.LocalRedirect($"{Page}/{id}?opened={opened.Number}&saved=true");
        }
        catch (RegistrationException exception)
        {
            return Results.LocalRedirect($"{Page}/{id}?error={Uri.EscapeDataString(exception.Message)}");
        }
    }
}
