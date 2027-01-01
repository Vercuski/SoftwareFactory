using System.ComponentModel.DataAnnotations;

namespace Factory.Portal;

/// <summary>The portal's settings, from the <c>Portal</c> configuration section.</summary>
public sealed class PortalOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Portal";

    /// <summary>Gets the GitHub settings.</summary>
    [Required]
    public GitHubOptions GitHub { get; init; } = new();

    /// <summary>Gets the configuration database's settings.</summary>
    [Required]
    public DatabaseOptions Database { get; init; } = new();

    /// <summary>Gets the factory's repository, as <c>owner/name</c>, whose workflows services call.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    public string FactoryRepository { get; init; } = "Vercuski/SoftwareFactory";

    /// <summary>
    /// Gets whether the templates come from the factory repository's current <c>templates.json</c>, so that a merged
    /// registration shows up without a new release of the portal. False uses the copy built into the portal.
    /// </summary>
    public bool LiveTemplates { get; init; } = true;

    /// <summary>Gets how long GitHub's answers are kept before they are read again, in minutes.</summary>
    [Range(0, 1440)]
    public int CacheMinutes { get; init; } = 10;

    /// <summary>
    /// Gets the GitHub logins that may use the portal once sign-in is set up. Empty lets nobody in, so that a
    /// forgotten setting does not open the portal to every GitHub user.
    /// </summary>
    public IReadOnlyList<string> AllowedLogins { get; init; } = [];

    /// <summary>Gets whether GitHub sign-in is set up, with both a client ID and a client secret.</summary>
    public bool SignInConfigured => !string.IsNullOrWhiteSpace(GitHub.ClientId) && !string.IsNullOrWhiteSpace(GitHub.ClientSecret);

    /// <summary>Returns whether <paramref name="login"/> is one of <see cref="AllowedLogins"/>, ignoring case.</summary>
    /// <param name="login">A GitHub login.</param>
    /// <returns>True when the login may use the portal.</returns>
    public bool IsAllowed(string? login) =>
        login is { Length: > 0 } && AllowedLogins.Any(allowed => string.Equals(allowed.Trim(), login, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Where the configuration database is.</summary>
public sealed class DatabaseOptions
{
    /// <summary>
    /// Gets the SQL Server connection string, or empty to enter it on the portal's setup page. Set it with user secrets
    /// or <c>Portal__Database__ConnectionString</c>; it then wins over the one from the setup page.
    /// </summary>
    public string? ConnectionString { get; init; }

    /// <summary>
    /// Gets the folder that keeps the connection string from the setup page, encrypted, or empty for <c>portal</c> in
    /// <c>FACTORY_HOME</c> (<c>~/.factory</c> unless it is set).
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>Gets <see cref="Folder"/>, or its default.</summary>
    internal string EffectiveFolder
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Folder))
            {
                return Path.GetFullPath(Folder);
            }

            string? home = Environment.GetEnvironmentVariable("FACTORY_HOME");
            return Path.GetFullPath(Path.Combine(
                string.IsNullOrWhiteSpace(home) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".factory") : home, "portal"));
        }
    }
}

/// <summary>Where the portal finds services on GitHub.</summary>
public sealed class GitHubOptions
{
    /// <summary>Gets the user or organization whose repositories are listed.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9-]+$")]
    public string Owner { get; init; } = string.Empty;

    /// <summary>
    /// Gets a token for the GitHub API, or empty. Without one, GitHub allows 60 requests an hour and only public
    /// repositories are listed. Set it with user secrets or the <c>Portal__GitHub__Token</c> environment variable.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>Gets the client ID of the GitHub OAuth app that signs users in, or empty to run without sign-in.</summary>
    public string? ClientId { get; init; }

    /// <summary>Gets the OAuth app's client secret. Set it with user secrets or <c>Portal__GitHub__ClientSecret</c>.</summary>
    public string? ClientSecret { get; init; }

    /// <summary>Gets the API's address. Tests point it elsewhere.</summary>
    public Uri ApiUrl { get; init; } = new("https://api.github.com/");
}
