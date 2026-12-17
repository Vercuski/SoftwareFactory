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

    /// <summary>Gets the factory's repository, as <c>owner/name</c>, whose workflows services call.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    public string FactoryRepository { get; init; } = "Vercuski/SoftwareFactory";

    /// <summary>Gets how long GitHub's answers are kept before they are read again, in minutes.</summary>
    [Range(0, 1440)]
    public int CacheMinutes { get; init; } = 10;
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

    /// <summary>Gets the API's address. Tests point it elsewhere.</summary>
    public Uri ApiUrl { get; init; } = new("https://api.github.com/");
}
