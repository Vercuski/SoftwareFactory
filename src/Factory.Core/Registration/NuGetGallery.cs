using System.Net;
using System.Net.Http.Json;

namespace Factory.Core.Registration;

/// <summary>A package that cannot be read from nuget.org, with the reason to show.</summary>
/// <param name="message">What is wrong.</param>
public sealed class PackageUnavailableException(string message) : Exception(message);

/// <summary>A downloaded package.</summary>
/// <param name="Id">The package ID, as nuget.org spells it.</param>
/// <param name="Version">The version.</param>
/// <param name="Content">The <c>.nupkg</c>.</param>
public sealed record DownloadedPackage(string Id, string Version, byte[] Content);

/// <summary>Finds and downloads packages through nuget.org's API.</summary>
/// <param name="http">The client. It must decompress gzip, which the registration resource always uses.</param>
public sealed class NuGetGallery(HttpClient http)
{
    /// <summary>The largest package that is downloaded.</summary>
    public const int MaxPackageBytes = 50 * 1024 * 1024;

    private const string Api = "https://api.nuget.org/v3";

    /// <summary>Downloads the version the reference names, or the latest listed stable version.</summary>
    /// <param name="package">The package.</param>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>The package.</returns>
    /// <exception cref="PackageUnavailableException">There is no such package or version, or nuget.org did not answer.</exception>
    public async Task<DownloadedPackage> DownloadAsync(NuGetPackageReference package, CancellationToken cancellationToken)
    {
        try
        {
            CatalogEntry entry = await FindAsync(package, cancellationToken).ConfigureAwait(false);

            // Build metadata (+abc) is not part of the version that a package is stored and installed under.
            string version = entry.Version.Split('+')[0];
            string id = Lower(entry.Id);
            Uri address = new($"{Api}-flatcontainer/{id}/{Lower(version)}/{id}.{Lower(version)}.nupkg");
            return new DownloadedPackage(entry.Id, version, await ReadAsync(address, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new PackageUnavailableException($"nuget.org could not be read: {exception.Message}");
        }
    }

    private async Task<CatalogEntry> FindAsync(NuGetPackageReference package, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri($"{Api}/registration5-gz-semver2/{Lower(package.Id)}/index.json"), cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new PackageUnavailableException($"There is no package named {package.Id} on nuget.org.");
        }

        response.EnsureSuccessStatusCode();
        Page[] pages = (await response.Content.ReadFromJsonAsync<Page>(cancellationToken).ConfigureAwait(false))?.Pages() ?? [];

        // Oldest first, so the search goes backwards. A package with many versions has its pages in files of their own.
        foreach (Page page in pages.Reverse())
        {
            Page? full = page.Items is null && page.Id is not null && page.Id.StartsWith(Api, StringComparison.Ordinal)
                ? await http.GetFromJsonAsync<Page>(new Uri(page.Id), cancellationToken).ConfigureAwait(false)
                : page;
            CatalogEntry? match = (full?.Items ?? []).Select(item => item.CatalogEntry).OfType<CatalogEntry>().LastOrDefault(entry =>
                package.Version is { } version
                    ? string.Equals(entry.Version.Split('+')[0], version, StringComparison.OrdinalIgnoreCase)
                    : entry.Listed != false && !entry.Version.Split('+')[0].Contains('-', StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }
        }

        throw new PackageUnavailableException(package.Version is null
            ? $"{package.Id} has no stable version on nuget.org. Put a version in the address to register a prerelease."
            : $"{package.Id} has no version {package.Version} on nuget.org.");
    }

    private async Task<byte[]> ReadAsync(Uri address, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using MemoryStream content = new();
        byte[] buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            content.Write(buffer, 0, read);
            if (content.Length > MaxPackageBytes)
            {
                throw new PackageUnavailableException($"The package is larger than {MaxPackageBytes / (1024 * 1024)} MB.");
            }
        }

        return content.ToArray();
    }

#pragma warning disable CA1308 // nuget.org's addresses are lower case.
    private static string Lower(string value) => value.ToLowerInvariant();
#pragma warning restore CA1308

    private sealed record CatalogEntry(string Id, string Version, bool? Listed);

    // The index, its pages and a page's packages all have "items"; only a package has a catalogEntry.
    private sealed record Page(
        [property: System.Text.Json.Serialization.JsonPropertyName("@id")] string? Id, Page[]? Items, CatalogEntry? CatalogEntry)
    {
        public Page[] Pages() => Items ?? [];
    }
}
