using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Database;

/// <summary>
/// Which database the portal uses, and whether it is set up. The connection string comes from
/// <see cref="DatabaseOptions.ConnectionString"/>, or else from the setup page, which keeps it encrypted in
/// <see cref="DatabaseOptions.Folder"/>.
/// </summary>
public sealed partial class DatabaseSetup : IDisposable
{
    private const string FileName = "database.json";

    private static readonly TimeSpan CheckAgainAfter = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly IConfigurationDatabase database;
    private readonly IDataProtector protector;
    private readonly TimeProvider time;
    private readonly string file;
    private volatile State state;
    private DateTimeOffset checkAgainAt = DateTimeOffset.MinValue;

    /// <summary>Initializes a new instance of the <see cref="DatabaseSetup"/> class.</summary>
    /// <param name="database">The database.</param>
    /// <param name="protection">Encrypts the connection string.</param>
    /// <param name="options">The portal settings.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The log.</param>
    public DatabaseSetup(IConfigurationDatabase database, IDataProtectionProvider protection, IOptions<PortalOptions> options, TimeProvider time, ILogger<DatabaseSetup> logger)
    {
        this.database = database;
        this.time = time;
        protector = protection.CreateProtector("Factory.Portal.Database.ConnectionString");
        DatabaseOptions settings = options.Value.Database;
        file = Path.Combine(settings.EffectiveFolder, FileName);
        FromSettings = !string.IsNullOrWhiteSpace(settings.ConnectionString);
        state = FromSettings ? Parsed(settings.ConnectionString, 0, "Portal:Database:ConnectionString cannot be used. ") : Load(logger);
    }

    /// <summary>Gets whether the connection string comes from the portal's settings, so the page cannot change it.</summary>
    public bool FromSettings { get; }

    /// <summary>Gets the connection, or null before one is entered.</summary>
    public DatabaseConnection? Connection => state.Connection;

    /// <summary>Gets what keeps the database from being used, or null.</summary>
    public string? Problem => state.Problem;

    /// <summary>Gets whether the database was found with the tables this portal needs.</summary>
    public bool Ready => state.Connection is not null && state.SchemaVersion >= DatabaseScripts.SchemaVersion;

    /// <summary>Keeps a new connection string, and looks whether its database is already set up.</summary>
    /// <param name="text">The connection string.</param>
    /// <param name="cancellationToken">A token that stops the check.</param>
    /// <returns>What is wrong with the connection string, or null when it is kept.</returns>
    public async Task<string?> ConnectAsync(string? text, CancellationToken cancellationToken)
    {
        if (FromSettings)
        {
            return "The connection string is set in the portal's settings. Change Portal:Database:ConnectionString there.";
        }

        if (!DatabaseConnection.TryParse(text, out DatabaseConnection? connection, out string? problem))
        {
            return problem;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DatabaseCheck check = await database.CheckAsync(connection!, cancellationToken).ConfigureAwait(false);
            State next = new(connection, check.Ready ? DatabaseScripts.SchemaVersion : 0, null);
            try
            {
                Save(next);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return $"The connection string could not be kept in {file}: {exception.Message}";
            }

            // A database that is not there yet is what the page expects here, so only the next check reports it.
            state = next;
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Checks the database now.</summary>
    /// <param name="cancellationToken">A token that stops the check.</param>
    /// <returns>Whether it is ready.</returns>
    public async Task<bool> CheckAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CheckNowAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Returns whether the portal can go on. A connection string from the settings is checked on the first request;
    /// one from the setup page was checked when it was entered, so a server that is down later does not stop the portal.
    /// </summary>
    /// <param name="cancellationToken">A token that stops the check.</param>
    /// <returns>Whether the database is set up.</returns>
    public async Task<bool> EnsureAsync(CancellationToken cancellationToken)
    {
        if (Ready || !FromSettings || Connection is null)
        {
            return Ready;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Ready || (time.GetUtcNow() >= checkAgainAt && await CheckNowAsync(cancellationToken).ConfigureAwait(false));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();

    private async Task<bool> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (state.Connection is not { } connection)
        {
            return false;
        }

        DatabaseCheck check = await database.CheckAsync(connection, cancellationToken).ConfigureAwait(false);
        checkAgainAt = time.GetUtcNow() + CheckAgainAfter;
        State next = state with { Problem = check.Problem, SchemaVersion = check.Ready ? DatabaseScripts.SchemaVersion : state.SchemaVersion };
        if (check.Ready && !FromSettings && !Ready)
        {
            try
            {
                Save(next);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                next = next with { Problem = $"This could not be kept in {file}, so the portal will ask again when it restarts: {exception.Message}" };
            }
        }

        state = next;
        return Ready;
    }

    private static State Parsed(string? text, int schemaVersion, string prefix) =>
        DatabaseConnection.TryParse(text, out DatabaseConnection? connection, out string? problem)
            ? new State(connection, schemaVersion, schemaVersion is > 0 and < DatabaseScripts.SchemaVersion
                ? "This version of the portal needs newer tables. Run the second script again; it keeps what is saved." : null)
            : new State(null, 0, prefix + problem);

    private State Load(ILogger logger)
    {
        if (!File.Exists(file))
        {
            return new State(null, 0, null);
        }

        try
        {
            SavedConnection? saved = JsonSerializer.Deserialize<SavedConnection>(File.ReadAllText(file));
            return Parsed(protector.Unprotect(saved?.Protected ?? string.Empty), saved!.SchemaVersion, "The saved connection string cannot be used. ");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or CryptographicException or ArgumentException)
        {
            LogUnreadable(logger, file, exception.Message);
            return new State(null, 0, "The saved connection string cannot be read, probably because the portal's encryption keys are gone. Enter it again.");
        }
    }

    private void Save(State next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = $"{file}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new SavedConnection(protector.Protect(next.Connection!.ConnectionString), next.SchemaVersion)));
        File.Move(temporary, file, overwrite: true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the saved database connection in {File}: {Reason}")]
    private static partial void LogUnreadable(ILogger logger, string file, string reason);

    private sealed record State(DatabaseConnection? Connection, int SchemaVersion, string? Problem);

    private sealed record SavedConnection(string Protected, int SchemaVersion);
}
