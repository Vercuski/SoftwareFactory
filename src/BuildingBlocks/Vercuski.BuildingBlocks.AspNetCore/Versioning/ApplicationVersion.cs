using System.Reflection;

namespace Vercuski.BuildingBlocks.AspNetCore.Versioning;

/// <summary>
/// The semantic version of an application, read from the metadata stamped on one of its assemblies at
/// build time, for example by MinVer.
/// </summary>
public sealed class ApplicationVersion
{
    private ApplicationVersion(string informationalVersion)
    {
        InformationalVersion = informationalVersion;

        var separator = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        SemanticVersion = separator >= 0 ? informationalVersion[..separator] : informationalVersion;
        BuildMetadata = separator >= 0 ? informationalVersion[(separator + 1)..] : null;
    }

    /// <summary>Gets the version without build metadata, for example <c>1.4.1-alpha.0.3</c>.</summary>
    public string SemanticVersion { get; }

    /// <summary>Gets the full version, for example <c>1.4.1-alpha.0.3+2057147a69</c>.</summary>
    public string InformationalVersion { get; }

    /// <summary>Gets the part after <c>+</c>, usually the commit, or <see langword="null"/> if there is none.</summary>
    public string? BuildMetadata { get; }

    /// <summary>Gets a value indicating whether this is a pre-release version.</summary>
    public bool IsPreRelease => SemanticVersion.Contains('-', StringComparison.Ordinal);

    /// <summary>
    /// Reads the version stamped on <paramref name="assembly"/>.
    /// </summary>
    /// <param name="assembly">An assembly of the application, not of a package it uses.</param>
    /// <returns>The informational version, else the assembly version, else <c>0.0.0</c>.</returns>
    public static ApplicationVersion FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return new ApplicationVersion(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3)
            ?? "0.0.0");
    }

    /// <summary>
    /// Parses an informational version string.
    /// </summary>
    /// <param name="informationalVersion">The version, optionally followed by <c>+</c> and build metadata.</param>
    /// <returns>The parsed version.</returns>
    /// <exception cref="ArgumentException"><paramref name="informationalVersion"/> is null, empty or whitespace.</exception>
    public static ApplicationVersion FromInformationalVersion(string informationalVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(informationalVersion);
        return new ApplicationVersion(informationalVersion);
    }

    /// <summary>Returns <see cref="SemanticVersion"/>.</summary>
    /// <returns>The semantic version.</returns>
    public override string ToString() => SemanticVersion;
}
