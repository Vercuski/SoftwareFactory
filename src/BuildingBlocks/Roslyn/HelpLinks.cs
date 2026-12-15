namespace Vercuski.BuildingBlocks.Roslyn;

/// <summary>Help links for the diagnostics, one anchor per diagnostic ID.</summary>
internal static class HelpLinks
{
    private const string Base = "https://github.com/Vercuski/SoftwareFactory/blob/main/docs/generators-analyzers.md#";

    /// <summary>Returns the help link for <paramref name="id"/>.</summary>
    public static string For(string id) => Base + id.ToLowerInvariant();
}
