namespace Factory.Core;

/// <summary>A style catalog, and why it is the embedded one when the current one could not be read.</summary>
/// <param name="Catalog">The catalog.</param>
/// <param name="Problem">Why the current catalog could not be read, or null.</param>
public sealed record LoadedCatalog(StyleCatalog Catalog, string? Problem);

/// <summary>
/// Reads the catalog the command and the MCP server use: the factory repository's current <c>templates.json</c>, so a
/// template registered after they were built is there too, or the copy built into them when that cannot be read.
/// </summary>
public static class LiveStyleCatalog
{
    /// <summary>
    /// The environment variable that says where the catalog comes from: an https address, a file, or
    /// <c>embedded</c>. Empty means <see cref="DefaultAddress"/>.
    /// </summary>
    public const string Variable = "FACTORY_CATALOG";

    /// <summary>The value of <see cref="Variable"/> that uses only the built-in copy.</summary>
    public const string Embedded = "embedded";

    /// <summary>The path of the catalog in the factory's repository.</summary>
    public const string RepositoryPath = "src/Factory.Core/templates.json";

    /// <summary>The factory repository's current catalog.</summary>
    public const string DefaultAddress = "https://raw.githubusercontent.com/Vercuski/SoftwareFactory/main/" + RepositoryPath;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>Reads the catalog from where <see cref="Variable"/> says.</summary>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The catalog.</returns>
    public static async Task<LoadedCatalog> LoadAsync(CancellationToken cancellationToken = default)
    {
        using HttpClient http = new() { Timeout = Timeout };
        return await LoadAsync(Environment.GetEnvironmentVariable(Variable), http, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the catalog from <paramref name="source"/>.</summary>
    /// <param name="source">An https address, a file, <see cref="Embedded"/>, or null for the default address.</param>
    /// <param name="http">The client.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The catalog.</returns>
    internal static async Task<LoadedCatalog> LoadAsync(string? source, HttpClient http, CancellationToken cancellationToken)
    {
        source = string.IsNullOrWhiteSpace(source) ? DefaultAddress : source.Trim();
        if (string.Equals(source, Embedded, StringComparison.OrdinalIgnoreCase))
        {
            return new LoadedCatalog(StyleCatalog.Load(), null);
        }

        try
        {
            string json = source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? await http.GetStringAsync(new Uri(source), cancellationToken).ConfigureAwait(false)
                : await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false);
            return new LoadedCatalog(StyleCatalog.Parse(json), null);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or FormatException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new LoadedCatalog(StyleCatalog.Load(), $"The current template catalog could not be read from {source}, so the built-in one is used: {exception.Message}");
        }
    }
}
