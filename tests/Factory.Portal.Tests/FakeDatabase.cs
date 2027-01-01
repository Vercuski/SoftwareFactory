using Factory.Core;
using Factory.Portal.Database;
using Factory.Tests;

namespace Factory.Portal.Tests;

/// <summary>The configuration database, in memory. It answers later, as a real one does, so that pages render while they wait.</summary>
internal sealed class FakeDatabase : IConfigurationDatabase
{
    public const string ConnectionString = "Server=sql.test;Database=FactoryTests;User ID=portal;Password=p4ss";

    public List<Style> Styles { get; } = [];

    public Dictionary<string, IReadOnlyList<StoredSetting>> Templates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, IReadOnlyList<StoredSetting>> Services { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets why the database cannot be used, or null when it can.</summary>
    public string? Problem { get; set; }

    public int Checks { get; private set; }

    public Task<DatabaseCheck> CheckAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        Checks++;
        return Task.FromResult(new DatabaseCheck(Problem is null, Problem));
    }

    public async Task<IReadOnlyList<Style>> ReadStylesAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return [.. Usable(Styles)];
    }

    public async Task RemoveTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Usable(Styles).RemoveAll(style => style.Key == styleKey);
        Templates.Remove(styleKey);
    }

    public async Task<IReadOnlyList<StoredSetting>> ReadTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return Usable(Templates).GetValueOrDefault(styleKey, []);
    }

    public async Task<IReadOnlyList<StoredSetting>> ReadServiceAsync(DatabaseConnection connection, string repository, CancellationToken cancellationToken)
    {
        await Task.Yield();
        return Usable(Services).GetValueOrDefault(repository, []);
    }

    public async Task SaveTemplateAsync(DatabaseConnection connection, Style style, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Usable(Templates)[style.Key] = settings;
        int index = Styles.FindIndex(registered => registered.Key == style.Key);
        if (index < 0)
        {
            Styles.Add(style);
        }
        else
        {
            Styles[index] = style;
        }
    }

    public async Task SaveServiceAsync(DatabaseConnection connection, string repository, string? styleKey, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken)
    {
        await Task.Yield();
        Usable(Services)[repository] = settings;
    }

    /// <summary>Returns a database where the sample templates are registered.</summary>
    public static FakeDatabase WithSamples()
    {
        FakeDatabase database = new();
        database.Styles.AddRange(SampleStyles.Catalog.Styles);
        return database;
    }

    private T Usable<T>(T value) => Problem is null ? value : throw new DatabaseUnavailableException(Problem);
}
