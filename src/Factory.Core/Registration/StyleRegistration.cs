using System.Text.RegularExpressions;

namespace Factory.Core.Registration;

/// <summary>A registration that cannot go ahead, with the reason to show.</summary>
/// <param name="message">What is wrong.</param>
public sealed class RegistrationException(string message) : Exception(message);

/// <summary>Turns an inspected template into an entry of the style catalog.</summary>
public static partial class StyleRegistration
{
    /// <summary>The longest name.</summary>
    public const int MaxNameLength = 100;

    /// <summary>The longest description.</summary>
    public const int MaxDescriptionLength = 300;

    // The keys that services created before the catalog was emptied record in their catalog-info.yaml. Each belongs to
    // its package whether or not that is registered at the moment; onion's short name, for one, is not its key.
    private static readonly Dictionary<string, string> KeysInUse = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Vercuski.Vertical_Slice-Clean_Architecture.Templates"] = "vsca",
        ["Vercuski.OnionArch.Templates"] = "onion",
        ["Vercuski.EventDriven.Templates"] = "eda",
        ["Vercuski.Microservice.Templates"] = "microservice",
    };

    /// <summary>
    /// Builds the style. Without a key it is the one existing services know the package by, or else the template's
    /// short name. Services record the key they were created from, so a package never changes its key.
    /// </summary>
    /// <param name="inspection">The inspected package.</param>
    /// <param name="name">The display name.</param>
    /// <param name="description">What the style produces.</param>
    /// <param name="key">The style key, or null or empty to choose it.</param>
    /// <param name="catalog">The current catalog.</param>
    /// <returns>The style.</returns>
    /// <exception cref="RegistrationException">A field is not valid, or clashes with a registered style.</exception>
    public static Style Create(TemplateInspection inspection, string name, string description, string? key, StyleCatalog catalog)
    {
        if (inspection.ShortName is not { } shortName)
        {
            throw new RegistrationException("The package has no template the factory can use.");
        }

        Style? registered = catalog.Styles.FirstOrDefault(style => string.Equals(style.PackageId, inspection.PackageId, StringComparison.OrdinalIgnoreCase));
        string? ownKey = registered?.Key ?? KeysInUse.GetValueOrDefault(inspection.PackageId);
        string chosen = string.IsNullOrWhiteSpace(key) ? ownKey ?? KeyFrom(shortName) : key.Trim();
        if (!Key().IsMatch(chosen))
        {
            throw new RegistrationException($"'{chosen}' is not a valid key. Use up to 40 lower-case letters, digits and hyphens, starting with a letter.");
        }

        if (ownKey is not null && ownKey != chosen)
        {
            throw new RegistrationException(
                $"{inspection.PackageId} is registered as '{ownKey}'. Use that key: services created from it are recorded under '{ownKey}'.");
        }

        if (catalog.Find(chosen) is { } taken && registered is null)
        {
            throw new RegistrationException($"The key '{chosen}' belongs to {taken.Name} ({taken.PackageId}). Choose another one.");
        }

        if (ownKey is null && KeysInUse.FirstOrDefault(entry => entry.Value == chosen).Key is { } owner)
        {
            throw new RegistrationException($"The key '{chosen}' belongs to {owner}, which existing services were created from. Choose another one.");
        }

        return new Style(
            chosen,
            Line(name, "name", MaxNameLength),
            Line(description, "description", MaxDescriptionLength),
            inspection.PackageId,
            inspection.Version,
            shortName,
            InOrderOf(inspection.Options, registered?.Options ?? []));
    }

    // Keeps a registered style's option order, so that registering it again changes only what is different.
    private static List<StyleOption> InOrderOf(IReadOnlyList<StyleOption> options, IReadOnlyList<StyleOption> before)
    {
        List<string> order = [.. before.Select(option => option.Name)];
        return [.. options.OrderBy(option => order.IndexOf(option.Name) is >= 0 and int index ? index : int.MaxValue)];
    }

    private static string Line(string value, string field, int longest)
    {
        string line = value.Trim();
        return line.Length > 0 && line.Length <= longest && !line.Any(char.IsControl)
            ? line
            : throw new RegistrationException($"Enter a {field} of one line, up to {longest} characters.");
    }

#pragma warning disable CA1308 // Keys are lower case.
    private static string KeyFrom(string shortName) => NotInKey().Replace(shortName.ToLowerInvariant(), "-").Trim('-');
#pragma warning restore CA1308

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,39}\z")]
    private static partial Regex Key();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotInKey();
}
