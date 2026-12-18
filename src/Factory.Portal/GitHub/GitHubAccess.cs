using System.Net.Http.Headers;
using Factory.Portal.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Factory.Portal.GitHub;

/// <summary>Who the portal calls GitHub as in the current request: the signed-in user, the configured token, or nobody.</summary>
/// <param name="http">The current request.</param>
/// <param name="options">The portal settings.</param>
public sealed class GitHubAccess(IHttpContextAccessor http, IOptions<PortalOptions> options)
{
    /// <summary>Gets the signed-in user's GitHub login, or null.</summary>
    public string? Login => options.Value.SignInConfigured ? PortalAuthentication.Login(http.HttpContext?.User) : null;

    /// <summary>
    /// Gets the key that separates cached GitHub answers: a signed-in user can see private repositories that the
    /// configured token, or another user, cannot.
    /// </summary>
    public string CacheScope => Login is { } login ? $"user:{login.ToUpperInvariant()}" : "portal";

    /// <summary>Gets whether GitHub is called with a token, so the rate limit is 5,000 requests an hour, not 60.</summary>
    public bool HasToken => Login is not null || !string.IsNullOrWhiteSpace(options.Value.GitHub.Token);

    /// <summary>Returns the token to call GitHub with: the signed-in user's, else the configured one, else null.</summary>
    /// <returns>The token.</returns>
    public async Task<string?> GetTokenAsync()
    {
        if (Login is not null && http.HttpContext is { } context)
        {
            string? user = await context.GetTokenAsync("access_token").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(user))
            {
                return user;
            }
        }

        string? configured = options.Value.GitHub.Token;
        return string.IsNullOrWhiteSpace(configured) ? null : configured;
    }
}

/// <summary>Adds the token from <see cref="GitHubAccess"/> to each GitHub API request that has none.</summary>
/// <param name="access">Who to call GitHub as.</param>
public sealed class GitHubTokenHandler(GitHubAccess access) : DelegatingHandler
{
    /// <inheritdoc/>
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null && await access.GetTokenAsync().ConfigureAwait(false) is { } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
