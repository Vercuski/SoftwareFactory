using System.Data;
using System.Text.Json;
using Factory.Core;
using Microsoft.Data.SqlClient;

namespace Factory.Portal.Database;

/// <summary>The state of the configuration database.</summary>
/// <param name="Ready">Whether it can be used.</param>
/// <param name="Problem">What to do about it when it cannot.</param>
public sealed record DatabaseCheck(bool Ready, string? Problem = null);

/// <summary>A configuration value as the database holds it.</summary>
/// <param name="Name">The .NET configuration key, such as <c>ConnectionStrings:Database</c>.</param>
/// <param name="Value">The value, encrypted when it is a secret, or null when it is not set.</param>
/// <param name="IsSecret">Whether the value is encrypted and never shown.</param>
/// <param name="IsRequired">Whether the template's services do not work without it.</param>
public sealed record StoredSetting(string Name, string? Value, bool IsSecret, bool IsRequired);

/// <summary>The database could not be used, with the reason to show.</summary>
/// <param name="message">What is wrong.</param>
/// <param name="inner">The cause.</param>
public sealed class DatabaseUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Reads and writes the configuration database.</summary>
public interface IConfigurationDatabase
{
    /// <summary>Checks that the database is there, with the tables this portal needs.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="cancellationToken">A token that stops the check.</param>
    /// <returns>Whether it is, or what to do.</returns>
    Task<DatabaseCheck> CheckAsync(DatabaseConnection connection, CancellationToken cancellationToken);

    /// <summary>Reads the registered templates, in the order they were registered.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="cancellationToken">A token that stops the read.</param>
    /// <returns>The templates.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be read.</exception>
    Task<IReadOnlyList<Style>> ReadStylesAsync(DatabaseConnection connection, CancellationToken cancellationToken);

    /// <summary>Removes a template and its settings. Services created from it keep their own values.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="styleKey">The template's key.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when it is removed.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    Task RemoveTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken);

    /// <summary>Reads the values a template's services share.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="styleKey">The template's key.</param>
    /// <param name="cancellationToken">A token that stops the read.</param>
    /// <returns>The settings, in the order they were saved; none when the template has no row.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be read.</exception>
    Task<IReadOnlyList<StoredSetting>> ReadTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken);

    /// <summary>Reads a service's own values.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="repository">The service's repository, as <c>owner/name</c>.</param>
    /// <param name="cancellationToken">A token that stops the read.</param>
    /// <returns>The settings, in the order they were saved; none when the service has no row.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be read.</exception>
    Task<IReadOnlyList<StoredSetting>> ReadServiceAsync(DatabaseConnection connection, string repository, CancellationToken cancellationToken);

    /// <summary>Registers a template, or changes it, and replaces all of its settings, or changes nothing.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="style">The template.</param>
    /// <param name="settings">Its settings.</param>
    /// <param name="login">Who changes it, or null.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when it is written.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    Task SaveTemplateAsync(DatabaseConnection connection, Style style, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken);

    /// <summary>Writes a service's row and replaces all of its own values, or changes nothing.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="repository">The service's repository, as <c>owner/name</c>.</param>
    /// <param name="styleKey">The key of the template it was created from, or null when that is unknown.</param>
    /// <param name="settings">Its own values; each must have one.</param>
    /// <param name="login">Who changes it, or null.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>A task that completes when it is written.</returns>
    /// <exception cref="DatabaseUnavailableException">The database cannot be written.</exception>
    Task SaveServiceAsync(DatabaseConnection connection, string repository, string? styleKey, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken);
}

/// <summary>The configuration database in SQL Server.</summary>
public sealed class SqlConfigurationDatabase : IConfigurationDatabase
{
    private static readonly JsonSerializerOptions OptionsJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <inheritdoc/>
    public async Task<DatabaseCheck> CheckAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            // Not from the pool: after a failed login it repeats the old error for up to a minute, even once the cause is fixed.
            await using SqlConnection sql = await OpenAsync(new SqlConnectionStringBuilder(connection.ConnectionString) { Pooling = false }.ConnectionString, cancellationToken).ConfigureAwait(false);
            await using SqlCommand exists = new("SELECT OBJECT_ID(N'factory.SchemaVersion', N'U')", sql);
            if (await exists.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not int)
            {
                return new DatabaseCheck(false, $"The database {connection.Database} is there, but its tables are not, or this login may not see them. Run the second script.");
            }

            await using SqlCommand version = new("SELECT ISNULL(MAX(Version), 0) FROM factory.SchemaVersion", sql);
            return await version.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int applied and >= DatabaseScripts.SchemaVersion
                ? new DatabaseCheck(true)
                : new DatabaseCheck(false, "The tables are there, but not complete or from an older portal. Run the second script again.");
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            return new DatabaseCheck(false, Explain(exception, connection));
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Style>> ReadStylesAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using SqlConnection sql = await OpenAsync(connection.ConnectionString, cancellationToken).ConfigureAwait(false);
            await using SqlCommand command = new(
                """
                SELECT StyleKey, Name, ISNULL(Description, N''), PackageId, Version, ShortName, ISNULL(Options, N'[]')
                FROM factory.Template
                WHERE ShortName IS NOT NULL
                ORDER BY TemplateId
                """,
                sql);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            List<Style> styles = [];
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                styles.Add(new Style(
                    reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5),
                    JsonSerializer.Deserialize<List<StyleOption>>(reader.GetString(6), OptionsJson) ?? []));
            }

            return styles;
        }
        catch (JsonException exception)
        {
            throw new DatabaseUnavailableException($"The Options column of factory.Template holds JSON the portal cannot read: {exception.Message}", exception);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new DatabaseUnavailableException(Explain(exception, connection), exception);
        }
    }

    /// <inheritdoc/>
    public async Task RemoveTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken)
    {
        try
        {
            await using SqlConnection sql = await OpenAsync(connection.ConnectionString, cancellationToken).ConfigureAwait(false);
            await using SqlCommand command = new("DELETE FROM factory.Template WHERE StyleKey = @key", sql);
            command.Parameters.Add(Text("@key", 40, styleKey));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new DatabaseUnavailableException(Explain(exception, connection), exception);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<StoredSetting>> ReadTemplateAsync(DatabaseConnection connection, string styleKey, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            """
            SELECT setting.Name, setting.Value, setting.IsSecret, setting.IsRequired
            FROM factory.TemplateSetting AS setting
            JOIN factory.Template AS template ON template.TemplateId = setting.TemplateId
            WHERE template.StyleKey = @key
            ORDER BY setting.TemplateSettingId
            """,
            styleKey,
            cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<StoredSetting>> ReadServiceAsync(DatabaseConnection connection, string repository, CancellationToken cancellationToken) =>
        ReadAsync(
            connection,
            """
            SELECT setting.Name, setting.Value, setting.IsSecret, CAST(0 AS bit)
            FROM factory.ServiceSetting AS setting
            JOIN factory.Service AS service ON service.ServiceId = setting.ServiceId
            WHERE service.Repository = @key
            ORDER BY setting.ServiceSettingId
            """,
            repository,
            cancellationToken);

    /// <inheritdoc/>
    public Task SaveTemplateAsync(DatabaseConnection connection, Style style, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken) =>
        SaveAsync(
            connection,
            """
            UPDATE factory.Template WITH (UPDLOCK, SERIALIZABLE)
            SET Name = @name, PackageId = @package, Version = @version, Description = @description, ShortName = @short, Options = @options, UpdatedAt = SYSDATETIMEOFFSET(), UpdatedBy = @login
            WHERE StyleKey = @key;
            IF @@ROWCOUNT = 0
                INSERT INTO factory.Template (StyleKey, Name, PackageId, Version, Description, ShortName, Options, UpdatedBy)
                VALUES (@key, @name, @package, @version, @description, @short, @options, @login);
            DECLARE @id int = (SELECT TemplateId FROM factory.Template WHERE StyleKey = @key);
            DELETE FROM factory.TemplateSetting WHERE TemplateId = @id;
            SELECT @id;
            """,
            [
                Text("@key", 40, style.Key), Text("@name", 100, style.Name), Text("@package", 100, style.PackageId), Text("@version", 64, style.Version),
                Text("@description", 300, style.Description), Text("@short", 100, style.ShortName),
                new SqlParameter("@options", SqlDbType.NVarChar, -1) { Value = JsonSerializer.Serialize(style.Options.Select(option => new { option.Name, option.Values, option.Default }), OptionsJson) },
                Text("@login", 100, login),
            ],
            "INSERT INTO factory.TemplateSetting (TemplateId, Name, Value, IsSecret, IsRequired) VALUES (@id, @name, @value, @secret, @required)",
            settings,
            cancellationToken);

    /// <inheritdoc/>
    public Task SaveServiceAsync(DatabaseConnection connection, string repository, string? styleKey, IReadOnlyList<StoredSetting> settings, string? login, CancellationToken cancellationToken) =>
        SaveAsync(
            connection,
            """
            DECLARE @template int = (SELECT TemplateId FROM factory.Template WHERE StyleKey = @key);
            UPDATE factory.Service WITH (UPDLOCK, SERIALIZABLE)
            SET Repository = @repository, TemplateId = @template, UpdatedAt = SYSDATETIMEOFFSET(), UpdatedBy = @login
            WHERE Repository = @repository;
            IF @@ROWCOUNT = 0
                INSERT INTO factory.Service (Repository, TemplateId, UpdatedBy) VALUES (@repository, @template, @login);
            DECLARE @id int = (SELECT ServiceId FROM factory.Service WHERE Repository = @repository);
            DELETE FROM factory.ServiceSetting WHERE ServiceId = @id;
            SELECT @id;
            """,
            [Text("@repository", 200, repository), Text("@key", 40, styleKey), Text("@login", 100, login)],
            "INSERT INTO factory.ServiceSetting (ServiceId, Name, Value, IsSecret) VALUES (@id, @name, @value, @secret)",
            settings,
            cancellationToken);

    private static SqlParameter Text(string name, int size, string? value) => new(name, SqlDbType.NVarChar, size) { Value = (object?)value ?? DBNull.Value };

    private static async Task<IReadOnlyList<StoredSetting>> ReadAsync(DatabaseConnection connection, string query, string key, CancellationToken cancellationToken)
    {
        try
        {
            await using SqlConnection sql = await OpenAsync(connection.ConnectionString, cancellationToken).ConfigureAwait(false);
            await using SqlCommand command = new(query, sql);
            command.Parameters.Add(Text("@key", 200, key));
            await using SqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            List<StoredSetting> settings = [];
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                settings.Add(new StoredSetting(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)));
            }

            return settings;
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new DatabaseUnavailableException(Explain(exception, connection), exception);
        }
    }

    // The locks in the owner's update keep two first saves for one owner from both inserting its row.
    private static async Task SaveAsync(
        DatabaseConnection connection, string saveOwner, SqlParameter[] owner, string insertSetting, IReadOnlyList<StoredSetting> settings, CancellationToken cancellationToken)
    {
        try
        {
            await using SqlConnection sql = await OpenAsync(connection.ConnectionString, cancellationToken).ConfigureAwait(false);
            await using SqlTransaction transaction = (SqlTransaction)await sql.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using SqlCommand save = new(saveOwner, sql, transaction);
            save.Parameters.AddRange(owner);
            int id = (int)(await save.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
            foreach (StoredSetting setting in settings)
            {
                await using SqlCommand insert = new(insertSetting, sql, transaction);
                insert.Parameters.Add("@id", SqlDbType.Int).Value = id;
                insert.Parameters.Add(Text("@name", 200, setting.Name));
                insert.Parameters.Add(Text("@value", -1, setting.Value));
                insert.Parameters.Add("@secret", SqlDbType.Bit).Value = setting.IsSecret;
                insert.Parameters.Add("@required", SqlDbType.Bit).Value = setting.IsRequired;
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw new DatabaseUnavailableException(Explain(exception, connection), exception);
        }
    }

    // Besides SqlException, SqlClient reports a bad combination of settings or an unusable sign-in method this way.
    private static bool IsDatabaseFailure(Exception exception) =>
        exception is SqlException or InvalidOperationException or ArgumentException or PlatformNotSupportedException or TimeoutException;

    private static string Explain(Exception exception, DatabaseConnection connection) => exception is not SqlException sql
        ? $"SQL Server could not be used with this connection string: {exception.Message}"
        : sql.Number switch
        {
            4060 => $"The server answers, but the database {connection.Database} is not there, or this login may not open it. Run the first script, then the second.",
            18456 => "The server refused the login. Check the user ID and password, and that the server allows SQL Server logins.",
            208 or 229 => $"The login may not use the tables in {connection.Database}, or they are missing. Run the second script. {sql.Message}",
            _ when sql.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase) =>
                "The server's TLS certificate is not trusted. Install a trusted one or, for a server you know on your own network, add TrustServerCertificate=True.",
            _ => $"SQL Server at {connection.Server} could not be used: {sql.Message}",
        };

    private static async Task<SqlConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        SqlConnection sql = new(connectionString);
        try
        {
            await sql.OpenAsync(cancellationToken).ConfigureAwait(false);
            return sql;
        }
        catch
        {
            await sql.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
