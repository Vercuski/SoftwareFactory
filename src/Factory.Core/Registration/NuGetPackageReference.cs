using System.Text.RegularExpressions;

namespace Factory.Core.Registration;

/// <summary>A package on nuget.org, and the version when the address names one.</summary>
/// <param name="Id">The package ID.</param>
/// <param name="Version">The version, or null for the latest stable one.</param>
public sealed partial record NuGetPackageReference(string Id, string? Version)
{
    /// <summary>
    /// Reads a package page's address, such as <c>https://www.nuget.org/packages/Vercuski.OnionArch.Templates/</c>,
    /// optionally with a version after the ID.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The package, or null when it is not the address of a package on nuget.org.</returns>
    public static NuGetPackageReference? Parse(string? address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort
            || uri.Host is not ("www.nuget.org" or "nuget.org"))
        {
            return null;
        }

        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts is [string packages, string id, ..] && parts.Length <= 3
            && packages.Equals("packages", StringComparison.OrdinalIgnoreCase)
            && id.Length <= 100 && PackageId().IsMatch(id)
            && (parts.Length == 2 || PackageVersion().IsMatch(parts[2]))
            ? new NuGetPackageReference(id, parts.Length == 3 ? parts[2] : null)
            : null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_]+([.-][A-Za-z0-9_]+)*\z")]
    private static partial Regex PackageId();

    [GeneratedRegex(@"\A\d+(\.\d+){1,3}(-[0-9A-Za-z.-]+)?\z")]
    private static partial Regex PackageVersion();
}
