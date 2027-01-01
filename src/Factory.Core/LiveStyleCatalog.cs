namespace Factory.Core;

/// <summary>A style catalog, and why it is empty when it could not be read.</summary>
/// <param name="Catalog">The catalog.</param>
/// <param name="Problem">Why the catalog could not be read, or null.</param>
public sealed record LoadedCatalog(StyleCatalog Catalog, string? Problem);

/// <summary>Reads the catalog the command and the MCP server use: the templates registered in the portal.</summary>
public static class LiveStyleCatalog
{
    /// <summary>
    /// The environment variable that says where the catalog comes from: the portal's address followed by
    /// <see cref="PortalPath"/>, or a file with the same JSON. Empty means <see cref="DefaultAddress"/>.
    /// </summary>
    public const string Variable = "FACTORY_CATALOG";

    /// <summary>The path the portal serves the catalog at.</summary>
    public const string PortalPath = "/templates/catalog.json";

    /// <summary>The catalog of a portal on this computer, at its usual port.</summary>
    public const string DefaultAddress = "http://localhost:5000" + PortalPath;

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
    /// <param name="source">An address, a file, or null for the default address.</param>
    /// <param name="http">The client.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The catalog.</returns>
    internal static async Task<LoadedCatalog> LoadAsync(string? source, HttpClient http, CancellationToken cancellationToken)
    {
        source = string.IsNullOrWhiteSpace(source) ? DefaultAddress : source.Trim();
        try
        {
            string json;
            if (Uri.TryCreate(source, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https")
            {
                // The catalog decides which packages are installed and run here, so nobody on the network may change it.
                if (address.Scheme == "http" && !address.IsLoopback)
                {
                    return Unreadable($"{Variable} is {source}, but http is only accepted for a portal on this computer. Use its https address.");
                }

                json = await http.GetStringAsync(address, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                json = await File.ReadAllTextAsync(source, cancellationToken).ConfigureAwait(false);
            }

            return new LoadedCatalog(StyleCatalog.Parse(json), null);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or UnauthorizedAccessException or FormatException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Unreadable($"The registered templates could not be read from {source}. Start the portal, or set {Variable} to its address followed by {PortalPath}. {exception.Message}");
        }
    }

    private static LoadedCatalog Unreadable(string problem) => new(StyleCatalog.Empty with { Problem = problem }, problem);
}
