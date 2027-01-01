using System.Globalization;
using System.Text;
using Factory.Core;

namespace Factory.Portal.Database;

/// <summary>
/// Writes the SQL that creates the configuration database. The portal shows these scripts for its user to run; it
/// never runs them itself, so its login needs no right to create anything. Each can be run again without harm.
/// </summary>
public static class DatabaseScripts
{
    /// <summary>The schema version this portal needs. Raise it with every change to the tables.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Writes the script that creates the empty database.</summary>
    /// <param name="connection">The connection, which names the database.</param>
    /// <returns>The script, for SSMS or sqlcmd.</returns>
    public static string CreateDatabase(DatabaseConnection connection) => $"""
        -- Software Factory: creates the configuration database on {Comment(connection.Server)}.
        -- Run it as a login that may create databases.
        USE [master];
        GO

        IF DB_ID({Text(connection.Database)}) IS NULL
            CREATE DATABASE {Name(connection.Database)};
        GO

        """.ReplaceLineEndings("\n");

    /// <summary>Writes the script that creates the tables (DDL) and fills in their first rows (DML).</summary>
    /// <param name="connection">The connection, which names the database and the portal's login.</param>
    /// <param name="styles">The templates registered now, which become the first rows.</param>
    /// <returns>The script, for SSMS or sqlcmd.</returns>
    public static string CreateSchema(DatabaseConnection connection, StyleCatalog styles)
    {
        StringBuilder script = new($"""
            -- Software Factory: creates the tables of the configuration database, then its first rows.
            -- Run it after the script that creates the database, as an owner of that database.
            USE {Name(connection.Database)};
            GO

            SET XACT_ABORT ON;
            SET NOCOUNT ON;
            GO

            -------------------------------------------------------------------------------
            -- DDL: schema and tables
            -------------------------------------------------------------------------------
            IF SCHEMA_ID(N'factory') IS NULL
                EXEC (N'CREATE SCHEMA [factory] AUTHORIZATION [dbo];');
            GO

            -- The versions of this schema that were applied. The portal checks the highest one.
            IF OBJECT_ID(N'factory.SchemaVersion', N'U') IS NULL
                CREATE TABLE factory.SchemaVersion
                (
                    Version     int            NOT NULL CONSTRAINT PK_SchemaVersion PRIMARY KEY,
                    Description nvarchar(200)  NOT NULL,
                    AppliedAt   datetimeoffset NOT NULL CONSTRAINT DF_SchemaVersion_AppliedAt DEFAULT SYSDATETIMEOFFSET()
                );
            GO

            -- The templates that services are created from. StyleKey is the key in templates.json.
            IF OBJECT_ID(N'factory.Template', N'U') IS NULL
                CREATE TABLE factory.Template
                (
                    TemplateId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Template PRIMARY KEY,
                    StyleKey   nvarchar(40)  COLLATE Latin1_General_100_CI_AS NOT NULL CONSTRAINT UQ_Template_StyleKey UNIQUE,
                    Name       nvarchar(100) NOT NULL,
                    PackageId  nvarchar(100) NOT NULL,
                    Version    nvarchar(64)  NOT NULL,
                    UpdatedAt  datetimeoffset NOT NULL CONSTRAINT DF_Template_UpdatedAt DEFAULT SYSDATETIMEOFFSET(),
                    UpdatedBy  nvarchar(100) NULL
                );
            GO

            -- The configuration values that a template's services share. Name is a .NET configuration key, such as
            -- ConnectionStrings:Database. The value of a secret is encrypted by the portal; NULL means that each
            -- service sets its own.
            IF OBJECT_ID(N'factory.TemplateSetting', N'U') IS NULL
                CREATE TABLE factory.TemplateSetting
                (
                    TemplateSettingId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TemplateSetting PRIMARY KEY,
                    TemplateId        int NOT NULL
                        CONSTRAINT FK_TemplateSetting_Template REFERENCES factory.Template (TemplateId) ON DELETE CASCADE,
                    Name              nvarchar(200) COLLATE Latin1_General_100_CI_AS NOT NULL,
                    Value             nvarchar(max) NULL,
                    IsSecret          bit NOT NULL CONSTRAINT DF_TemplateSetting_IsSecret DEFAULT 0,
                    IsRequired        bit NOT NULL CONSTRAINT DF_TemplateSetting_IsRequired DEFAULT 0,
                    CONSTRAINT UQ_TemplateSetting_Name UNIQUE (TemplateId, Name)
                );
            GO

            -- The services that have values of their own. Repository is the GitHub repository, as owner/name.
            IF OBJECT_ID(N'factory.Service', N'U') IS NULL
                CREATE TABLE factory.Service
                (
                    ServiceId  int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Service PRIMARY KEY,
                    Repository nvarchar(200) COLLATE Latin1_General_100_CI_AS NOT NULL CONSTRAINT UQ_Service_Repository UNIQUE,
                    TemplateId int NULL
                        CONSTRAINT FK_Service_Template REFERENCES factory.Template (TemplateId) ON DELETE SET NULL,
                    UpdatedAt  datetimeoffset NOT NULL CONSTRAINT DF_Service_UpdatedAt DEFAULT SYSDATETIMEOFFSET(),
                    UpdatedBy  nvarchar(100) NULL,
                    INDEX IX_Service_TemplateId (TemplateId)
                );
            GO

            -- A service's own values. Each takes the place of the template's value with the same name.
            IF OBJECT_ID(N'factory.ServiceSetting', N'U') IS NULL
                CREATE TABLE factory.ServiceSetting
                (
                    ServiceSettingId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_ServiceSetting PRIMARY KEY,
                    ServiceId        int NOT NULL
                        CONSTRAINT FK_ServiceSetting_Service REFERENCES factory.Service (ServiceId) ON DELETE CASCADE,
                    Name             nvarchar(200) COLLATE Latin1_General_100_CI_AS NOT NULL,
                    Value            nvarchar(max) NOT NULL,
                    IsSecret         bit NOT NULL CONSTRAINT DF_ServiceSetting_IsSecret DEFAULT 0,
                    CONSTRAINT UQ_ServiceSetting_Name UNIQUE (ServiceId, Name)
                );
            GO


            """);
        if (connection.Login is { } login)
        {
            script.Append(CultureInfo.InvariantCulture, $"""
                -- Lets the portal's login read and write these tables, unless it owns the database or is an administrator.
                IF SUSER_ID({Text(login)}) IS NULL
                    PRINT {Text($"The login {login} does not exist on this server. Create it, then run this script again.")};
                ELSE IF ISNULL(IS_SRVROLEMEMBER(N'sysadmin', {Text(login)}), 0) = 0
                    AND NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE sid = SUSER_SID({Text(login)}) AND name = N'dbo')
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE sid = SUSER_SID({Text(login)}))
                        CREATE USER {Name(login)} FOR LOGIN {Name(login)};

                    DECLARE @user sysname = (SELECT name FROM sys.database_principals WHERE sid = SUSER_SID({Text(login)}));
                    DECLARE @grant nvarchar(max) = N'GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::factory TO ' + QUOTENAME(@user) + N';';
                    EXEC (@grant);
                END;
                GO


                """);
        }

        script.Append("""
            -------------------------------------------------------------------------------
            -- DML: first rows
            -------------------------------------------------------------------------------

            """);
        if (styles.Styles.Count == 0)
        {
            script.Append("-- No template is registered yet. The portal adds each one when you register it.\n");
        }
        else
        {
            script.Append("""
                -- The templates registered when this script was written. Enter their values on "Register a template".
                INSERT INTO factory.Template (StyleKey, Name, PackageId, Version)
                SELECT new.StyleKey, new.Name, new.PackageId, new.Version
                FROM (VALUES

                """);
            script.AppendJoin(",\n", styles.Styles.Select(style =>
                $"    ({Text(style.Key)}, {Text(style.Name)}, {Text(style.PackageId)}, {Text(style.Version)})"));
            script.Append("""

                ) AS new (StyleKey, Name, PackageId, Version)
                WHERE NOT EXISTS (SELECT 1 FROM factory.Template AS existing WHERE existing.StyleKey = new.StyleKey COLLATE Latin1_General_100_CI_AS);
                GO

                """);
        }

        script.Append(CultureInfo.InvariantCulture, $"""

            -- Last, so that the portal only accepts a database where everything above succeeded.
            IF OBJECT_ID(N'factory.TemplateSetting', N'U') IS NOT NULL AND OBJECT_ID(N'factory.ServiceSetting', N'U') IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM factory.SchemaVersion WHERE Version = {SchemaVersion})
                INSERT INTO factory.SchemaVersion (Version, Description) VALUES ({SchemaVersion}, N'Templates, services and their settings');
            GO

            """);
        return script.ToString().ReplaceLineEndings("\n");
    }

    private static string Name(string value) => $"[{value.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static string Text(string value) => $"N'{value.Replace("'", "''", StringComparison.Ordinal)}'";

    private static string Comment(string value) => string.Concat(value.Select(c => char.IsControl(c) ? ' ' : c));
}
