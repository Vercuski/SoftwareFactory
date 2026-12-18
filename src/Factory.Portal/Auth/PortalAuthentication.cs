using System.Security.Claims;
using AspNet.Security.OAuth.GitHub;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

namespace Factory.Portal.Auth;

/// <summary>
/// GitHub sign-in. When <see cref="PortalOptions.SignInConfigured"/> is false the portal runs as before, without
/// sign-in, and cannot create repositories. When it is true, every page needs a signed-in user whose login is in
/// <see cref="PortalOptions.AllowedLogins"/>, and the portal calls GitHub with that user's token.
/// </summary>
public static class PortalAuthentication
{
    /// <summary>The policy that admits signed-in users with an allowed login.</summary>
    public const string AllowedLoginPolicy = "AllowedLogin";

    /// <summary>
    /// The OAuth scopes requested at sign-in. <c>repo</c> lets the portal list private repositories and create a
    /// private repository for a new service; it is the narrowest GitHub OAuth scope that does both. <c>workflow</c>
    /// lets it write the service's <c>.github/workflows</c> files: without it GitHub answers 404 to the push.
    /// </summary>
    public static readonly IReadOnlyList<string> Scopes = ["repo", "workflow"];

    /// <summary>The claim that records the scopes GitHub granted at sign-in, as GitHub lists them (comma-separated).</summary>
    public const string ScopesClaim = "urn:github:scopes";

    /// <summary>Adds cookie authentication with GitHub sign-in when it is configured, and authorization.</summary>
    /// <param name="services">The services.</param>
    /// <param name="options">The portal settings, as configured at startup.</param>
    /// <returns>The services.</returns>
    public static IServiceCollection AddPortalAuthentication(this IServiceCollection services, PortalOptions options)
    {
        services.AddHttpContextAccessor();
        if (!options.SignInConfigured)
        {
            services.AddAuthentication();
            services.AddAuthorization();
            return services;
        }

        services.AddAuthentication(authentication =>
            {
                authentication.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                authentication.DefaultChallengeScheme = GitHubAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(cookie =>
            {
                cookie.LoginPath = "/signin";
                cookie.AccessDeniedPath = "/access-denied";
                cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
                cookie.SlidingExpiration = true;
                cookie.Cookie.Name = "factory-portal";
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;

                // A sign-in from before a scope was added has a token without it: sign in again to grant it.
                cookie.Events.OnValidatePrincipal = async context =>
                {
                    if (!HasScopes(context.Principal))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                    }
                };
            })
            .AddGitHub(github =>
            {
                github.ClientId = options.GitHub.ClientId!;
                github.ClientSecret = options.GitHub.ClientSecret!;
                foreach (string scope in Scopes)
                {
                    github.Scope.Add(scope);
                }

                github.Events.OnCreatingTicket = context =>
                {
                    if (context.TokenResponse.Response?.RootElement.TryGetProperty("scope", out System.Text.Json.JsonElement granted) == true
                        && granted.GetString() is { } scopes)
                    {
                        context.Identity?.AddClaim(new Claim(ScopesClaim, scopes));
                    }

                    return Task.CompletedTask;
                };

                // The access token goes into the authentication cookie, which Data Protection encrypts, so that
                // GitHub calls are made as the signed-in user.
                github.SaveTokens = true;
            });

        services.AddAuthorization(authorization =>
        {
            AuthorizationPolicy allowed = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireAssertion(context => options.IsAllowed(Login(context.User)))
                .Build();
            authorization.AddPolicy(AllowedLoginPolicy, allowed);
            authorization.FallbackPolicy = allowed;
        });
        return services;
    }

    /// <summary>Whether GitHub granted a signed-in user every scope in <see cref="Scopes"/>.</summary>
    /// <param name="user">The user.</param>
    /// <returns>True when the user's token has them all.</returns>
    public static bool HasScopes(ClaimsPrincipal? user)
    {
        string[] granted = user?.FindFirstValue(ScopesClaim)?.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        return Scopes.All(scope => granted.Contains(scope, StringComparer.Ordinal));
    }

    /// <summary>Returns the GitHub login of a signed-in user, or null.</summary>
    /// <param name="user">The user.</param>
    /// <returns>The login.</returns>
    public static string? Login(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.Name) : null;

    /// <summary>Maps <c>GET /signin</c> and <c>POST /signout</c>.</summary>
    /// <param name="endpoints">The app.</param>
    /// <param name="options">The portal settings, as configured at startup.</param>
    /// <returns>The app.</returns>
    public static IEndpointRouteBuilder MapPortalSignIn(this IEndpointRouteBuilder endpoints, PortalOptions options)
    {
        if (!options.SignInConfigured)
        {
            return endpoints;
        }

        endpoints.MapGet("/signin", (string? returnUrl) =>
                Results.Challenge(new AuthenticationProperties { RedirectUri = LocalPath(returnUrl) }, [GitHubAuthenticationDefaults.AuthenticationScheme]))
            .AllowAnonymous();

        // A form post, so another site cannot sign the user out with a link; the antiforgery check applies.
        endpoints.MapPost("/signout", async (HttpContext context) =>
            {
                await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
                return Results.LocalRedirect("/");
            })
            .AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Antiforgery.RequireAntiforgeryTokenAttribute());
        return endpoints;
    }

    /// <summary>Returns <paramref name="path"/> when it is a path in this app, otherwise <c>/</c>.</summary>
    /// <param name="path">A path from a query string.</param>
    /// <returns>A path that cannot lead to another site.</returns>
    public static string LocalPath(string? path) =>
        path is { Length: > 0 } && path[0] == '/' && (path.Length == 1 || (path[1] != '/' && path[1] != '\\')) ? path : "/";
}
