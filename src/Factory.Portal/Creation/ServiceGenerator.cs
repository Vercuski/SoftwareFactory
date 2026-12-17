using System.IO.Compression;
using Factory.Core;
using Factory.Portal.Catalog;
using Microsoft.AspNetCore.Mvc;

namespace Factory.Portal.Creation;

/// <summary>A request to create a service, as the create form posts it.</summary>
/// <param name="Style">The style key.</param>
/// <param name="Name">The service name.</param>
/// <param name="Options">The template options, as option name to value.</param>
public sealed record ServiceRequest(string Style, string Name, IReadOnlyDictionary<string, string> Options);

/// <summary>A request that cannot be carried out, with the reason to show.</summary>
/// <param name="message">What is wrong with the request.</param>
public sealed class ServiceRequestException(string message) : Exception(message);

/// <summary>A created service, zipped.</summary>
/// <param name="FileName">The zip's file name.</param>
/// <param name="Content">The zip.</param>
public sealed record ServiceArchive(string FileName, byte[] Content);

/// <summary>
/// Creates a service from a style's pinned template with <see cref="TemplateRunner"/>, the same code that
/// <c>factory new</c> runs, including its <c>catalog-info.yaml</c>, and returns it as a zip.
/// </summary>
/// <param name="styles">The factory's style catalog.</param>
/// <param name="logger">The logger.</param>
public sealed partial class ServiceGenerator(StyleCatalog styles, ILogger<ServiceGenerator> logger) : IDisposable
{
    // One at a time: the first use of a style installs its template, and dotnet new is quick after that.
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Creates the service and zips it.</summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">A token that stops `dotnet new`.</param>
    /// <returns>The zip.</returns>
    /// <exception cref="ServiceRequestException">The style, name or options are not valid, or `dotnet new` failed.</exception>
    public async Task<ServiceArchive> CreateAsync(ServiceRequest request, CancellationToken cancellationToken)
    {
        Style style = styles.Find(request.Style)
            ?? throw new ServiceRequestException($"Unknown style '{request.Style}'. Choose one of: {string.Join(", ", styles.Styles.Select(s => s.Key))}.");
        if (!StyleCatalog.IsValidServiceName(request.Name))
        {
            throw new ServiceRequestException(
                $"'{request.Name}' is not a valid service name. Use dot-separated parts that start with a letter or underscore, followed by letters, digits, underscores or hyphens, for example Shop.Orders.");
        }

        // Only options that differ from the template's defaults are passed, so the catalog entry records the choices.
        if (!style.TryNormalizeOptions(request.Options, out IReadOnlyList<KeyValuePair<string, string>> options, out string? error))
        {
            throw new ServiceRequestException(error!);
        }

        List<string> arguments = [.. options
            .Where(option => !string.Equals(option.Value, style.FindOption(option.Key)!.Default, StringComparison.Ordinal))
            .SelectMany(option => new[] { option.Key, option.Value })];

        string work = Path.Combine(Path.GetTempPath(), "factory-portal", Guid.NewGuid().ToString("N"));
        string output = Path.Combine(work, request.Name);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string commandLine = string.Join(' ', arguments);
            LogCreating(style.Key, style.Version, request.Name, commandLine);
            ProcessResult result = await TemplateRunner.CreateAsync(style, request.Name, output, arguments, capture: true, catalogInfo: true, cancellationToken)
                .ConfigureAwait(false);
            if (!result.Succeeded)
            {
                LogFailed(result.ExitCode, result.Output);
                string tail = string.Join('\n', result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).TakeLast(8));
                throw new ServiceRequestException($"dotnet new failed with exit code {result.ExitCode}:\n{tail}");
            }

            using MemoryStream zip = new();
            await ZipFile.CreateFromDirectoryAsync(output, zip, CompressionLevel.Optimal, includeBaseDirectory: true, cancellationToken).ConfigureAwait(false);
            return new ServiceArchive($"{request.Name}.zip", zip.ToArray());
        }
        finally
        {
            gate.Release();
            TryDelete(work);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (IOException exception)
        {
            LogCleanupFailed(folder, exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            LogCleanupFailed(folder, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Creating {Name} from {Style} {Version} with '{Arguments}'")]
    private partial void LogCreating(string style, string version, string name, string arguments);

    [LoggerMessage(Level = LogLevel.Warning, Message = "dotnet new exited with {ExitCode}:\n{Output}")]
    private partial void LogFailed(int exitCode, string output);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {Folder}")]
    private partial void LogCleanupFailed(string folder, Exception exception);
}

/// <summary>Maps the endpoint that the create form posts to.</summary>
public static class ServiceGenerationEndpoints
{
    /// <summary>The form field that holds the style.</summary>
    public const string StyleField = "style";

    /// <summary>The form field that holds the service name.</summary>
    public const string NameField = "name";

    /// <summary>The prefix of the form fields that hold template options, followed by the option name without dashes.</summary>
    public const string OptionPrefix = "option:";

    /// <summary>
    /// Maps <c>POST /create</c>, which answers with the zip, or sends the browser back to the form with the reason.
    /// </summary>
    /// <param name="endpoints">The app.</param>
    /// <returns>The endpoint.</returns>
    public static IEndpointConventionBuilder MapServiceGeneration(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/create", CreateAsync).DisableRequestTimeout();

    private static async Task<IResult> CreateAsync([FromForm] IFormCollection form, ServiceGenerator generator, CancellationToken cancellationToken)
    {
        Dictionary<string, string> options = new(StringComparer.Ordinal);
        foreach ((string key, Microsoft.Extensions.Primitives.StringValues value) in form)
        {
            if (key.StartsWith(OptionPrefix, StringComparison.Ordinal) && value.ToString() is { Length: > 0 } text)
            {
                options[key[OptionPrefix.Length..]] = text;
            }
        }

        ServiceRequest request = new(form[StyleField].ToString(), form[NameField].ToString().Trim(), options);
        try
        {
            ServiceArchive archive = await generator.CreateAsync(request, cancellationToken).ConfigureAwait(false);
            return Results.File(archive.Content, "application/zip", archive.FileName);
        }
        catch (ServiceRequestException exception)
        {
            string style = Uri.EscapeDataString(request.Style);
            return Results.Redirect($"/create/{style}?name={Uri.EscapeDataString(request.Name)}&error={Uri.EscapeDataString(exception.Message)}");
        }
    }
}

/// <summary>Maps the endpoint behind the pages' "Read again" links.</summary>
public static class RefreshEndpoints
{
    /// <summary>Maps <c>GET /refresh</c>, which forgets what was read from GitHub and goes back to the page.</summary>
    /// <param name="endpoints">The app.</param>
    /// <returns>The endpoint.</returns>
    public static RouteHandlerBuilder MapRefresh(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/refresh", (string? to, ServiceCatalog catalog) =>
        {
            catalog.Refresh();

            // Only a path in this app, never another site.
            bool local = to is { Length: > 0 } && to[0] == '/' && (to.Length == 1 || (to[1] != '/' && to[1] != '\\'));
            return Results.LocalRedirect(local ? to! : "/");
        });
}
