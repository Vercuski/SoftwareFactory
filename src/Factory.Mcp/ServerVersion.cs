using System.Reflection;

namespace Factory.Mcp;

/// <summary>
/// The version the server reports in <c>serverInfo</c>: the package version, such as <c>1.1.0</c> or
/// <c>1.1.1-alpha.0.3</c>. The assembly version is not used, because MinVer sets it to <c>Major.0.0.0</c>.
/// </summary>
public static class ServerVersion
{
    /// <summary>Gets this server's package version.</summary>
    public static string Current { get; } =
        FromInformationalVersion(typeof(ServerVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Returns an informational version without its build metadata (the <c>+commit</c> part).</summary>
    /// <param name="informationalVersion">The informational version, such as <c>1.1.0+3f2a9c1</c>.</param>
    /// <returns>The version before the <c>+</c>, or <c>0.0.0</c> when there is none.</returns>
    public static string FromInformationalVersion(string? informationalVersion)
    {
        string version = informationalVersion?.Split('+', 2)[0].Trim() ?? string.Empty;
        return version.Length == 0 ? "0.0.0" : version;
    }
}
