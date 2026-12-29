using System.ComponentModel;
using Factory.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Factory.Mcp;

/// <summary>A style in list_styles.</summary>
/// <param name="Key">The key to pass to describe_style and new_service.</param>
/// <param name="Name">The display name.</param>
/// <param name="Description">What the style produces.</param>
/// <param name="Template">The pinned template pack, as id@version.</param>
public sealed record StyleSummary(string Key, string Name, string Description, string Template);

/// <summary>The result of list_styles.</summary>
/// <param name="Styles">The styles.</param>
/// <param name="Note">What to do when there are no styles, or null.</param>
public sealed record StyleList(IReadOnlyList<StyleSummary> Styles, string? Note = null);

/// <summary>An option in describe_style.</summary>
/// <param name="Name">The option, as new_service takes it.</param>
/// <param name="Values">The allowed values.</param>
/// <param name="Default">The value used when the option is not given.</param>
public sealed record OptionInfo(string Name, IReadOnlyList<string> Values, string Default);

/// <summary>The result of describe_style.</summary>
/// <param name="Key">The style key.</param>
/// <param name="Name">The display name.</param>
/// <param name="Description">What the style produces.</param>
/// <param name="PackageId">The template pack's NuGet ID.</param>
/// <param name="Version">The pinned version.</param>
/// <param name="ShortName">The `dotnet new` short name.</param>
/// <param name="Options">The options new_service accepts for this style.</param>
public sealed record StyleDetails(
    string Key, string Name, string Description, string PackageId, string Version, string ShortName, IReadOnlyList<OptionInfo> Options);

/// <summary>The result of new_service.</summary>
/// <param name="Path">The new service's folder, relative to the workspace.</param>
/// <param name="Style">The style used.</param>
/// <param name="Template">The template pack used, as id@version.</param>
/// <param name="Options">The options passed to the template, as given after validation.</param>
/// <param name="Solution">The solution file, relative to the service folder, if there is one.</param>
/// <param name="Projects">The projects created, relative to the service folder.</param>
/// <param name="NextStep">What to do next.</param>
public sealed record NewServiceResult(
    string Path, string Style, string Template, IReadOnlyDictionary<string, string> Options, string? Solution, IReadOnlyList<string> Projects, string NextStep);

/// <summary>The result of explain_rule.</summary>
/// <param name="Rule">The rule as the analyzer or generator describes it.</param>
/// <param name="HowToFix">What to change in the code.</param>
/// <param name="ConfigurationKey">The .editorconfig key that configures it, or null.</param>
public sealed record RuleExplanation(RuleDescriptor Rule, string HowToFix, string? ConfigurationKey);

/// <summary>The factory's MCP tools.</summary>
/// <param name="workspace">The folder the tools may work in.</param>
/// <param name="catalog">The styles and pinned template versions.</param>
/// <param name="rules">The VBB rules.</param>
[McpServerToolType]
public sealed class FactoryTools(Workspace workspace, StyleCatalog catalog, RuleCatalog rules)
{
    /// <summary>list_styles.</summary>
    /// <returns>The styles.</returns>
    [McpServerTool(Name = "list_styles", Title = "List architecture styles", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the architecture styles the Software Factory can create services in, with the template pack and version each is pinned to. Call this first when asked to create a new .NET service, then describe_style for the options of the style you pick.")]
    public StyleList ListStyles() =>
        new([.. catalog.Styles.Select(style => new StyleSummary(style.Key, style.Name, style.Description, $"{style.PackageId}@{style.Version}"))], catalog.Styles.Count == 0 ? StyleCatalog.NothingRegistered : null);

    /// <summary>describe_style.</summary>
    /// <param name="style">The style key.</param>
    /// <returns>The style's details.</returns>
    [McpServerTool(Name = "describe_style", Title = "Describe an architecture style", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Describes one architecture style: its pinned template, and every option new_service accepts for it with the allowed values and the default. Use it to turn a request such as 'an orders API on PostgreSQL with Dapper' into new_service options.")]
    public StyleDetails DescribeStyle(
        [Description("The style key from list_styles, for example 'vsca', 'onion' or 'eda'.")] string style)
    {
        Style found = FindStyle(style);
        return new StyleDetails(
            found.Key, found.Name, found.Description, found.PackageId, found.Version, found.ShortName,
            [.. found.Options.Select(option => new OptionInfo(option.Name, option.AllowedValues, option.Default))]);
    }

    /// <summary>new_service.</summary>
    /// <param name="style">The style key.</param>
    /// <param name="name">The service name.</param>
    /// <param name="output">The folder, relative to the workspace.</param>
    /// <param name="options">The template options.</param>
    /// <param name="cancellationToken">Stops `dotnet new`.</param>
    /// <returns>What was created.</returns>
    [McpServerTool(Name = "new_service", Title = "Create a service", Destructive = false, Idempotent = false, OpenWorld = true, UseStructuredContent = true)]
    [Description("Creates a new .NET service (a complete solution with tests) from a style's pinned template, inside the workspace. The first use of a style downloads its template pack from nuget.org. It refuses a folder that already has files in it. Afterwards, run verify_service on the returned path to build and test it.")]
    public async Task<NewServiceResult> NewService(
        [Description("The style key from list_styles, for example 'vsca', 'onion' or 'eda'.")] string style,
        [Description("The service name. It becomes the solution, project and namespace prefix, so use dot-separated PascalCase parts, for example 'Shop.Orders'.")] string name,
        [Description("The folder to create, relative to the workspace. Default: the service name.")] string? output = null,
        [Description("Template options from describe_style, as option name to value, for example {\"--database\": \"PostgreSql\", \"--data-access\": \"Dapper\"}. Omitted options keep their defaults.")] Dictionary<string, string>? options = null,
        CancellationToken cancellationToken = default)
    {
        Style found = FindStyle(style);
        if (!StyleCatalog.IsValidServiceName(name))
        {
            throw new McpException(
                $"'{name}' is not a valid service name. Use dot-separated parts that start with a letter or underscore, followed by letters, digits, underscores or hyphens, for example 'Shop.Orders'.");
        }

        Dictionary<string, string> validated = ValidateOptions(found, options);
        string folder = workspace.Resolve(string.IsNullOrWhiteSpace(output) ? name : output);
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            throw new McpException($"'{workspace.Relative(folder)}' already has files in it. Choose an empty or new folder.");
        }

        List<string> arguments = [.. validated.SelectMany(option => new[] { option.Key, option.Value })];
        ProcessResult result = await TemplateRunner.CreateAsync(found, name, folder, arguments, capture: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new McpException($"dotnet new failed with exit code {result.ExitCode}:\n{LastLines(result.Output, 20)}");
        }

        string? solution = Directory.EnumerateFiles(folder, "*.sln*", SearchOption.TopDirectoryOnly)
            .Where(file => file.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .FirstOrDefault();
        List<string> projects = [.. Directory.EnumerateFiles(folder, "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(folder, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
        string relative = workspace.Relative(folder);
        return new NewServiceResult(
            relative, found.Key, $"{found.PackageId}@{found.Version}", validated, solution, projects,
            $"Call verify_service with path '{relative}' to build it and run its tests.");
    }

    /// <summary>verify_service.</summary>
    /// <param name="path">The service to verify.</param>
    /// <param name="runTests">Whether to run the tests.</param>
    /// <param name="progress">Progress notifications for the client.</param>
    /// <param name="cancellationToken">Stops the build or tests.</param>
    /// <returns>The results.</returns>
    [McpServerTool(Name = "verify_service", Title = "Build and test a service", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = true, UseStructuredContent = true)]
    [Description("Builds a service (a full rebuild, so every analyzer runs) and runs its tests, then returns a summary, the architecture findings (VBB rules) in structured form with file and line, other compiler errors and warnings, and the failed tests with their messages. Use it after every change and before saying the work is done; call explain_rule for any VBB finding. It can take a few minutes. Restoring may download packages from nuget.org.")]
    public async Task<VerifyResult> VerifyService(
        [Description("The service folder, solution or project, relative to the workspace. Default: the workspace itself.")] string? path = null,
        [Description("Run the tests after a successful build. Default: true.")] bool runTests = true,
        IProgress<ProgressNotificationValue>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string target = workspace.Resolve(path);
        if (!Directory.Exists(target) && !File.Exists(target))
        {
            throw new McpException($"'{workspace.Relative(target)}' does not exist.");
        }

        if (Directory.Exists(target) && !Directory.EnumerateFiles(target, "*.sln*").Any() && !Directory.EnumerateFiles(target, "*.csproj").Any())
        {
            throw new McpException($"'{workspace.Relative(target)}' has no solution or project file in it. Pass the service's folder, solution or project.");
        }

        int step = 0;
        return await ServiceVerifier.VerifyAsync(
            target,
            workspace.Relative(target),
            runTests,
            message => progress?.Report(new ProgressNotificationValue { Progress = ++step, Total = runTests ? 2 : 1, Message = message }),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>explain_rule.</summary>
    /// <param name="id">The rule ID.</param>
    /// <returns>The explanation.</returns>
    [McpServerTool(Name = "explain_rule", Title = "Explain a VBB rule", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Explains a Software Factory diagnostic (VBB0001 to VBB1007): what it checks, why, how to fix the code, and the .editorconfig key that configures it. The text comes from the analyzers and generators themselves. Fix the code as described; do not suppress the rule.")]
    public RuleExplanation ExplainRule(
        [Description("The diagnostic ID, for example 'VBB1004'.")] string id)
    {
        RuleDescriptor rule = rules.Find(id)
            ?? throw new McpException($"Unknown rule '{id}'. Known rules: {string.Join(", ", rules.All.Select(r => r.Id))}.");
        RuleFix fix = RuleGuidance.Fixes.TryGetValue(rule.Id, out RuleFix? found)
            ? found
            : new RuleFix(rule.Description, null);
        return new RuleExplanation(rule, fix.Fix, fix.ConfigurationKey);
    }

    private Style FindStyle(string key) =>
        catalog.Find(key)
        ?? throw new McpException($"Unknown style '{key}'. {catalog.Choices}");

    private static Dictionary<string, string> ValidateOptions(Style style, Dictionary<string, string>? options)
    {
        Dictionary<string, string> validated = new(StringComparer.Ordinal);
        foreach ((string key, string value) in options ?? [])
        {
            StyleOption option = style.FindOption(key)
                ?? throw new McpException(
                    $"'{key}' is not an option of the '{style.Key}' style. Its options are: {string.Join(", ", style.Options.Select(o => o.Name))}.");
            string allowed = option.Match(value)
                ?? throw new McpException($"'{value}' is not a value of {option.Name}. Use one of: {string.Join(", ", option.AllowedValues)}.");
            validated[option.Name] = allowed;
        }

        return validated;
    }

    private static string LastLines(string output, int count) =>
        string.Join("\n", output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).TakeLast(count));
}
