using System.Net.Mime;
using System.Text;
using Factory.Core;
using Factory.Portal.Auth;
using Factory.Portal.Catalog;
using Factory.Portal.GitHub;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Factory.Portal.Database;

/// <summary>Adds the configuration database and its setup page's forms to the portal.</summary>
public static class SetupEndpoints
{
    /// <summary>The setup page's address.</summary>
    public const string Page = "/setup";

    /// <summary>The form field with the connection string.</summary>
    public const string ConnectionField = "connection";

    /// <summary>Adds the services.</summary>
    /// <param name="services">The services.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddConfigurationDatabase(this IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddSingleton<IConfigurationDatabase, SqlConfigurationDatabase>();
        services.AddSingleton<DatabaseSetup>();
        services.AddSingleton<SettingsStore>();
        return services;
    }

    /// <summary>
    /// Leads every page to the setup page until the database is set up. It goes after authorization, so with sign-in
    /// only an allowed user gets to enter a connection string.
    /// </summary>
    /// <param name="app">The app.</param>
    /// <returns>The app builder.</returns>
    public static IApplicationBuilder UseDatabaseSetup(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && !context.Request.Path.StartsWithSegments(Page, StringComparison.OrdinalIgnoreCase)
                && !context.Request.Path.StartsWithSegments("/Error", StringComparison.OrdinalIgnoreCase)
                && !context.Request.Path.StartsWithSegments("/not-found", StringComparison.OrdinalIgnoreCase)
                && !await context.RequestServices.GetRequiredService<DatabaseSetup>().EnsureAsync(context.RequestAborted).ConfigureAwait(false))
            {
                context.Response.Redirect(Page);
                return;
            }

            await next(context).ConfigureAwait(false);
        });

    /// <summary>Maps the setup page's forms and the scripts as files.</summary>
    /// <param name="endpoints">The app.</param>
    /// <param name="options">The portal settings, as configured at startup.</param>
    /// <returns>The app.</returns>
    public static IEndpointRouteBuilder MapDatabaseSetup(this IEndpointRouteBuilder endpoints, PortalOptions options)
    {
        RouteGroupBuilder setup = endpoints.MapGroup(Page);
        if (options.SignInConfigured)
        {
            setup.RequireAuthorization(PortalAuthentication.AllowedLoginPolicy);
        }

        setup.MapPost("/connect", async ([FromForm] IFormCollection form, DatabaseSetup database, CancellationToken cancellationToken) =>
            await database.ConnectAsync(form[ConnectionField].ToString(), cancellationToken).ConfigureAwait(false) is { } problem
                ? Results.LocalRedirect($"{Page}?change=true&error={Uri.EscapeDataString(problem)}")
                : Results.LocalRedirect(Page));
        setup.MapPost("/check", async ([FromForm] IFormCollection form, DatabaseSetup database, CancellationToken cancellationToken) =>
        {
            await database.CheckAsync(cancellationToken).ConfigureAwait(false);
            return Results.LocalRedirect(Page);
        });
        setup.MapGet("/1-create-database.sql", (DatabaseSetup database) =>
            Script(database, "1-create-database.sql", DatabaseScripts.CreateDatabase));
        setup.MapGet("/2-create-schema.sql", (DatabaseSetup database, StyleCatalog styles) =>
            Script(database, "2-create-schema.sql", connection => DatabaseScripts.CreateSchema(connection, styles)));
        IEndpointConventionBuilder save = endpoints.MapPost("/services/{name}/settings", SaveServiceAsync);
        if (options.SignInConfigured)
        {
            save.RequireAuthorization(PortalAuthentication.AllowedLoginPolicy);
        }

        return endpoints;
    }

    private static async Task<IResult> SaveServiceAsync(
        string name, [FromForm] IFormCollection form, ServiceCatalog catalog, SettingsStore settings, GitHubAccess access, CancellationToken cancellationToken)
    {
        string page = $"/services/{Uri.EscapeDataString(name)}/settings";
        try
        {
            if (await catalog.GetServiceAsync(name, cancellationToken).ConfigureAwait(false) is not { } service)
            {
                return Results.LocalRedirect(page);
            }

            await settings.SaveServiceAsync(service.Facts.Repository.FullName, service.Facts.Catalog?.Style, SettingInput.Read(form), access.Login, cancellationToken).ConfigureAwait(false);
            return Results.LocalRedirect($"{page}?saved=true");
        }
        catch (Exception exception) when (exception is SettingsException or DatabaseUnavailableException or GitHubApiException)
        {
            return Results.LocalRedirect($"{page}?error={Uri.EscapeDataString(exception.Message)}");
        }
    }

    // With a byte order mark, so that sqlcmd and SSMS read names outside ASCII correctly.
    private static IResult Script(DatabaseSetup database, string name, Func<DatabaseConnection, string> write) =>
        database.Connection is { } connection
            ? Results.File([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(write(connection))], MediaTypeNames.Application.Octet, name)
            : Results.LocalRedirect(Page);
}
