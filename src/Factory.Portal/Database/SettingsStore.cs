using System.Security.Cryptography;
using Factory.Core;
using Factory.Core.Registration;
using Microsoft.AspNetCore.DataProtection;

namespace Factory.Portal.Database;

/// <summary>Settings that cannot be saved as entered, with the reason to show.</summary>
/// <param name="message">What is wrong.</param>
public sealed class SettingsException(string message) : Exception(message);

/// <summary>A line of a settings form.</summary>
/// <param name="Name">The .NET configuration key.</param>
/// <param name="Value">The value to show, or null when there is none or it is a saved secret.</param>
/// <param name="IsSecret">Whether the value is encrypted and never shown again.</param>
/// <param name="IsSaved">Whether a value is saved here, for this template or this service.</param>
/// <param name="IsRequired">Whether services do not work without a value.</param>
/// <param name="IsKnown">Whether the name comes from the template, so that it cannot be changed here.</param>
/// <param name="IsInherited">Whether the service uses the template's saved value.</param>
/// <param name="Hint">What applies when the field is left empty, or null.</param>
public sealed record SettingLine(
    string Name, string? Value, bool IsSecret, bool IsSaved, bool IsRequired, bool IsKnown, bool IsInherited = false, string? Hint = null)
{
    /// <summary>Gets whether a service needs a value and has none.</summary>
    public bool IsMissing => IsRequired && !IsSaved && !IsInherited;
}

/// <summary>A line of a settings form as it was posted.</summary>
/// <param name="Name">The name.</param>
/// <param name="Value">The value; empty keeps a saved secret.</param>
/// <param name="IsSecret">Whether to encrypt it.</param>
/// <param name="Clear">Whether to remove a saved secret.</param>
public sealed record SettingInput(string Name, string Value, bool IsSecret, bool Clear)
{
    /// <summary>The form field with the number of lines.</summary>
    public const string CountField = "settings";

    private const int MaxLines = 500;

    /// <summary>Returns the name of a line's form field.</summary>
    /// <param name="line">The line's number.</param>
    /// <param name="field"><c>name</c>, <c>value</c>, <c>secret</c> or <c>clear</c>.</param>
    /// <returns>The field's name.</returns>
    public static string Field(int line, string field) => $"setting-{line}-{field}";

    /// <summary>Reads the lines of a posted form, without the ones left empty.</summary>
    /// <param name="form">The form.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<SettingInput> Read(IFormCollection form)
    {
        _ = int.TryParse(form[CountField].ToString(), out int count);
        return [.. Enumerable.Range(0, Math.Clamp(count, 0, MaxLines))
            .Select(line => new SettingInput(
                form[Field(line, "name")].ToString().Trim().Replace("__", ":", StringComparison.Ordinal),
                form[Field(line, "value")].ToString().Trim(),
                form[Field(line, "secret")] == "true",
                form[Field(line, "clear")] == "true"))
            .Where(input => input.Name.Length > 0 || input.Value.Length > 0)];
    }
}

/// <summary>
/// The configuration values in the database: a template's, which its services share, and a service's own, which take
/// their place. Secrets are encrypted with the portal's keys before they leave it.
/// </summary>
/// <param name="setup">Which database to use.</param>
/// <param name="database">The database.</param>
/// <param name="protection">Encrypts secrets.</param>
public sealed class SettingsStore(DatabaseSetup setup, IConfigurationDatabase database, IDataProtectionProvider protection)
{
    private readonly IDataProtector protector = protection.CreateProtector("Factory.Portal.Database.Setting");

    private DatabaseConnection Connection => setup.Connection ?? throw new DatabaseUnavailableException("The configuration database is not set up.");

    /// <summary>Returns the lines of a template's form: what the package needs, with what is saved, then what was added by hand.</summary>
    /// <param name="styleKey">The template's key.</param>
    /// <param name="found">The settings found in the package.</param>
    /// <param name="cancellationToken">A token that stops the read.</param>
    /// <returns>The lines.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be read.</exception>
    public async Task<IReadOnlyList<SettingLine>> ReadTemplateAsync(string styleKey, IReadOnlyList<TemplateSetting> found, CancellationToken cancellationToken)
    {
        Dictionary<string, StoredSetting> saved = ByName(await database.ReadTemplateAsync(Connection, styleKey, cancellationToken).ConfigureAwait(false));
        return [
            .. found.Select(setting => saved.Remove(setting.Name, out StoredSetting? stored)
                ? Line(stored, setting.Required, known: true)
                : new SettingLine(setting.Name, setting.Default, setting.Secret, IsSaved: false, setting.Required, IsKnown: true)),
            .. saved.Values.Select(stored => Line(stored, stored.IsRequired, known: false))];
    }

    /// <summary>Removes a template and its settings.</summary>
    /// <param name="styleKey">The template's key.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when it is removed.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    public Task RemoveTemplateAsync(string styleKey, CancellationToken cancellationToken) => database.RemoveTemplateAsync(Connection, styleKey, cancellationToken);

    /// <summary>Registers a template, or changes it, with its settings.</summary>
    /// <param name="style">The template.</param>
    /// <param name="found">The settings found in the package.</param>
    /// <param name="input">The form.</param>
    /// <param name="login">Who saves them, or null.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when they are saved.</returns>
    /// <exception cref="SettingsException">A line is not valid.</exception>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    public async Task SaveTemplateAsync(
        Style style, IReadOnlyList<TemplateSetting> found, IReadOnlyList<SettingInput> input, string? login, CancellationToken cancellationToken)
    {
        Validate(input);
        HashSet<string> required = found.Where(setting => setting.Required).Select(setting => setting.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, StoredSetting> saved = ByName(await database.ReadTemplateAsync(Connection, style.Key, cancellationToken).ConfigureAwait(false));
        await database.SaveTemplateAsync(
            Connection, style, [.. input.Select(line => Store(line, saved) with { IsRequired = required.Contains(line.Name) })], login, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the lines of a service's form: what its template has, with the service's own values, then its other settings.</summary>
    /// <param name="repository">The service's repository, as <c>owner/name</c>.</param>
    /// <param name="styleKey">The key of its template, or null.</param>
    /// <param name="cancellationToken">A token that stops the read.</param>
    /// <returns>The lines.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be read.</exception>
    public async Task<IReadOnlyList<SettingLine>> ReadServiceAsync(string repository, string? styleKey, CancellationToken cancellationToken)
    {
        Dictionary<string, StoredSetting> own = ByName(await database.ReadServiceAsync(Connection, repository, cancellationToken).ConfigureAwait(false));
        IReadOnlyList<StoredSetting> shared = styleKey is null ? [] : await database.ReadTemplateAsync(Connection, styleKey, cancellationToken).ConfigureAwait(false);
        return [
            .. shared.Select(setting =>
            {
                string? hint = setting.Value is null ? null : setting.IsSecret ? "The template's saved secret" : setting.Value;
                return own.Remove(setting.Name, out StoredSetting? stored)
                    ? Line(stored, setting.IsRequired, known: true) with { Hint = hint }
                    : new SettingLine(setting.Name, null, setting.IsSecret, IsSaved: false, setting.IsRequired, IsKnown: true, IsInherited: setting.Value is not null, hint);
            }),
            .. own.Values.Select(stored => Line(stored, required: false, known: false))];
    }

    /// <summary>Saves a service's own values. A setting left empty goes back to the template's value.</summary>
    /// <param name="repository">The service's repository, as <c>owner/name</c>.</param>
    /// <param name="styleKey">The key of its template, or null.</param>
    /// <param name="input">The form.</param>
    /// <param name="login">Who saves them, or null.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when they are saved.</returns>
    /// <exception cref="SettingsException">A line is not valid.</exception>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    public async Task SaveServiceAsync(string repository, string? styleKey, IReadOnlyList<SettingInput> input, string? login, CancellationToken cancellationToken)
    {
        Validate(input);
        Dictionary<string, StoredSetting> saved = ByName(await database.ReadServiceAsync(Connection, repository, cancellationToken).ConfigureAwait(false));
        await database.SaveServiceAsync(
            Connection, repository, styleKey, [.. input.Select(line => Store(line, saved)).Where(setting => setting.Value is not null)], login, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Decrypts a saved secret.</summary>
    /// <param name="setting">The setting.</param>
    /// <returns>Its value, or null when it has none.</returns>
    /// <exception cref="SettingsException">It was encrypted with keys the portal no longer has.</exception>
    public string? Reveal(StoredSetting setting)
    {
        try
        {
            return setting is { IsSecret: true, Value: { } value } ? protector.Unprotect(value) : setting.Value;
        }
        catch (CryptographicException)
        {
            throw new SettingsException($"{setting.Name} was encrypted with keys this portal no longer has. Enter it again.");
        }
    }

    private static Dictionary<string, StoredSetting> ByName(IReadOnlyList<StoredSetting> settings) =>
        settings.ToDictionary(setting => setting.Name, StringComparer.OrdinalIgnoreCase);

    private static SettingLine Line(StoredSetting stored, bool required, bool known) =>
        new(stored.Name, stored.IsSecret ? null : stored.Value, stored.IsSecret, stored.Value is not null, required, known);

    private static void Validate(IReadOnlyList<SettingInput> input)
    {
        if (input.FirstOrDefault(line => !AppSettings.IsValidName(line.Name)) is { } wrong)
        {
            // The value is not repeated: it can be a secret.
            throw new SettingsException(wrong.Name.Length == 0
                ? "A setting has a value but no name."
                : $"'{wrong.Name}' cannot be the name of a setting. Use letters, digits, dots, hyphens and underscores, with : between sections, such as Messaging:Provider.");
        }

        if (input.GroupBy(line => line.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new SettingsException($"{twice.Key} is there twice. Remove one of them.");
        }
    }

    private StoredSetting Store(SettingInput line, Dictionary<string, StoredSetting> saved)
    {
        // The form never holds a saved secret, so an empty field means "as it was", whatever the secret box says.
        if (line.Value.Length == 0 && !line.Clear && saved.GetValueOrDefault(line.Name) is { IsSecret: true, Value: not null } kept)
        {
            return kept;
        }

        string? value = line.Value.Length == 0 || line.Clear ? null : line.IsSecret ? protector.Protect(line.Value) : line.Value;
        return new StoredSetting(line.Name, value, line.IsSecret, IsRequired: false);
    }
}
