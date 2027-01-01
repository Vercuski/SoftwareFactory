using Factory.Core;
using Factory.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// factory-mcp [--workspace <folder>]: the workspace defaults to FACTORY_WORKSPACE, then the current folder.
string? root = WorkspaceArgument(args) ?? Environment.GetEnvironmentVariable("FACTORY_WORKSPACE");
Workspace workspace;
try
{
    workspace = new Workspace(string.IsNullOrWhiteSpace(root) ? Directory.GetCurrentDirectory() : root);
}
catch (DirectoryNotFoundException exception)
{
    await Console.Error.WriteLineAsync(exception.Message);
    return 2;
}

LoadedCatalog styles = await LiveStyleCatalog.LoadAsync();
if (styles.Problem is not null)
{
    await Console.Error.WriteLineAsync(styles.Problem);
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [] });

// Standard output carries the protocol, so every log line goes to standard error.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services
    .AddSingleton(workspace)
    .AddSingleton(styles.Problem is null ? styles.Catalog : styles.Catalog with { Problem = $"{styles.Problem} Then restart this MCP server." })
    .AddSingleton<RuleCatalog>()
    .AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = "factory", Title = "Software Factory", Version = ServerVersion.Current };
        options.ServerInstructions =
            $"Creates and checks .NET services from the Software Factory's architecture templates. Paths are relative to the workspace ({workspace.Root}) and must stay inside it. "
            + "To create a service: list_styles, describe_style, new_service, then verify_service. After changing a service, run verify_service and fix every VBB finding (explain_rule says how) before calling the work done.";
    })
    .WithStdioServerTransport()
    .WithTools<FactoryTools>();

await builder.Build().RunAsync();
return 0;

static string? WorkspaceArgument(string[] args)
{
    for (int i = 0; i < args.Length; i++)
    {
        if (args[i] == "--workspace" && i + 1 < args.Length)
        {
            return args[i + 1];
        }

        if (args[i].StartsWith("--workspace=", StringComparison.Ordinal))
        {
            return args[i]["--workspace=".Length..];
        }
    }

    return null;
}
