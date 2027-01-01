using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Factory.Portal.Database;

/// <summary>A checked SQL Server connection string. Its text form leaves out the password.</summary>
public sealed class DatabaseConnection
{
    private static readonly string[] SystemDatabases = ["master", "model", "msdb", "tempdb"];

    private readonly SqlConnectionStringBuilder builder;

    private DatabaseConnection(string connectionString, SqlConnectionStringBuilder builder)
    {
        ConnectionString = connectionString;
        this.builder = builder;
    }

    /// <summary>Gets the connection string as it was entered, which can hold a password.</summary>
    public string ConnectionString { get; }

    /// <summary>Gets the server.</summary>
    public string Server => builder.DataSource;

    /// <summary>Gets the database's name.</summary>
    public string Database => builder.InitialCatalog;

    /// <summary>Gets the SQL Server login, or null when it signs in another way.</summary>
    public string? Login =>
        builder.IntegratedSecurity || string.IsNullOrWhiteSpace(builder.UserID) || builder.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword)
            ? null
            : builder.UserID;

    /// <summary>Reads a connection string.</summary>
    /// <param name="text">What was entered.</param>
    /// <param name="connection">The connection, when it can be used.</param>
    /// <param name="problem">What is wrong with it, without repeating any of it, or null.</param>
    /// <returns>True when it can be used.</returns>
    public static bool TryParse(string? text, out DatabaseConnection? connection, out string? problem)
    {
        connection = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            problem = "Enter a connection string.";
            return false;
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(text.Trim());
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or InvalidOperationException or OverflowException or DbException)
        {
            // The exception can quote a part of the password, so its message is not shown.
            problem = "That is not a SQL Server connection string. Put a password that contains ; or = in quotes, and check the keywords.";
            return false;
        }

        string database = builder.InitialCatalog;
        problem = string.IsNullOrWhiteSpace(builder.DataSource) ? "The connection string names no server. Add Server=..."
            : string.IsNullOrWhiteSpace(database) ? "The connection string names no database. Add Database=..., the name the new database should get."
            : SystemDatabases.Contains(database, StringComparer.OrdinalIgnoreCase) ? $"{database} is one of SQL Server's own databases. Name a database for the factory."
            : database.Length > 123 || database.Any(char.IsControl) ? "The database's name is too long, or has characters SQL Server does not allow."
            : null;
        if (problem is not null)
        {
            return false;
        }

        connection = new DatabaseConnection(text.Trim(), builder);
        return true;
    }

    /// <summary>Lists what will probably not work from where the portal runs.</summary>
    /// <param name="inContainer">Whether the portal runs in a container.</param>
    /// <returns>The warnings.</returns>
    public IReadOnlyList<string> Warnings(bool inContainer)
    {
        List<string> warnings = [];
        string host = Server.Split(',', '\\')[0].Trim();
        host = host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
        if (inContainer && host.ToUpperInvariant() is "LOCALHOST" or "(LOCAL)" or "." or "127.0.0.1" or "(LOCALDB)")
        {
            warnings.Add("The portal runs in a container, where that server name means the container itself. For SQL Server on the Docker host, use Server=host.docker.internal,1433.");
        }

        if (builder.IntegratedSecurity && !OperatingSystem.IsWindows())
        {
            warnings.Add("Windows sign-in does not work from a Linux container without Kerberos. Use a SQL Server login: User ID=...;Password=...");
        }

        return warnings;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Database} on {Server}";
}
