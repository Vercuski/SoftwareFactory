using System.IO.Compression;
using System.Text;

namespace Factory.Cli.Tests;

/// <summary>Builds template packages in memory. The default one has everything the factory asks for.</summary>
internal static class TemplatePackage
{
    public const string FactorySymbols = """
        "Database": { "type": "parameter", "datatype": "choice", "defaultValue": "SqlServer", "choices": [ { "choice": "SqlServer" }, { "choice": "PostgreSql" } ] },
        "IncludeAspire": { "type": "parameter", "datatype": "bool", "defaultValue": "false" },
        "SharedPackages": { "type": "parameter", "datatype": "bool", "defaultValue": "false" },
        "SourceGenerators": { "type": "parameter", "datatype": "bool", "defaultValue": "false" },
        "ci": { "type": "parameter", "datatype": "choice", "defaultValue": "none", "choices": [ { "choice": "none" }, { "choice": "github" } ] },
        "codeql": { "type": "parameter", "datatype": "bool", "defaultValue": "true" },
        "agents": { "type": "parameter", "datatype": "choice", "defaultValue": "none", "choices": [ { "choice": "none" }, { "choice": "generic" }, { "choice": "claude" } ] },
        "HasSqlServer": { "type": "computed", "value": "(Database == \"SqlServer\")" }
        """;

    private const string Host = """
        { "symbolInfo": {
          "Database": { "longName": "database", "shortName": "db" }, "IncludeAspire": { "longName": "aspire" },
          "SharedPackages": { "longName": "shared-packages" }, "SourceGenerators": { "longName": "source-generators" } } }
        """;

    private const string Nuspec = """
        <package xmlns="http://schemas.microsoft.com/packaging/2012/06/nuspec.xsd"><metadata><id>Acme.Hexagonal</id>
        <packageTypes><packageType name="Template" /></packageTypes></metadata></package>
        """;

    public static string TemplateJson(string symbols = FactorySymbols, string extra = "", string shortName = "\"hexagonal\"", string sourceName = "\"Hexagonal\"") => $$"""
        {
          // Comments are allowed here.
          "name": "Hexagonal Solution", "identity": "Acme.Hexagonal", "shortName": {{shortName}}, "sourceName": {{sourceName}},
          "tags": { "language": "C#", "type": "solution" }, {{extra}}
          "symbols": { {{symbols}} },
        }
        """;

    /// <summary>Packs the default files, with <paramref name="changes"/> replacing, adding or (when null) removing some.</summary>
    public static byte[] Pack(params (string Path, string? Text)[] changes)
    {
        Dictionary<string, string?> files = new(StringComparer.Ordinal)
        {
            ["Acme.Hexagonal.nuspec"] = Nuspec,
            ["content/.template.config/template.json"] = TemplateJson(),
            ["content/.template.config/dotnetcli.host.json"] = Host,
            ["content/Hexagonal.slnx"] = "<Solution />",
            ["content/Hexagonal.Api/Hexagonal.Api.csproj"] = "<Project><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>",
            ["content/Hexagonal.Tests/Hexagonal.Tests.csproj"] = "<Project><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>",
            ["content/.github/workflows/pipeline.yml"] = "jobs:\n  ci:\n    uses: Vercuski/SoftwareFactory/.github/workflows/dotnet-ci.yml@v1.3.1\n",
        };
        foreach ((string path, string? text) in changes)
        {
            files[path] = text;
        }

        using MemoryStream stream = new();
        using (ZipArchive zip = new(stream, ZipArchiveMode.Create))
        {
            foreach ((string path, string? text) in files.Where(file => file.Value is not null))
            {
                using StreamWriter writer = new(zip.CreateEntry(path).Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }
}
