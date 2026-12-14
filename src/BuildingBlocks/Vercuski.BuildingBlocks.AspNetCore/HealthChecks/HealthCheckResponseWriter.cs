using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Vercuski.BuildingBlocks.AspNetCore.Versioning;

namespace Vercuski.BuildingBlocks.AspNetCore.HealthChecks;

/// <summary>
/// Writes health reports as JSON: the overall status, the application version, and the status,
/// description and data of each check.
/// </summary>
/// <example>
/// <code>
/// app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthCheckResponseWriter.WriteAsync });
/// </code>
/// </example>
public static class HealthCheckResponseWriter
{
    private static readonly JsonWriterOptions WriterOptions = new() { Indented = true };

    /// <summary>
    /// Writes <paramref name="report"/> to the response. The exception of a failed check is not written.
    /// The version is included when <see cref="ApplicationVersionExtensions.AddApplicationVersion"/> was
    /// called.
    /// </summary>
    /// <param name="context">The health check request.</param>
    /// <param name="report">The results to write.</param>
    /// <returns>A task that completes when the body has been written.</returns>
    public static async Task WriteAsync(HttpContext context, HealthReport report)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(report);

        context.Response.ContentType = "application/json; charset=utf-8";

        await using var writer = new Utf8JsonWriter(context.Response.BodyWriter, WriterOptions);
        writer.WriteStartObject();
        writer.WriteString("status", report.Status.ToString());
        if (context.RequestServices?.GetService<ApplicationVersion>() is { } version)
        {
            writer.WriteString("version", version.SemanticVersion);
            writer.WriteString("informationalVersion", version.InformationalVersion);
        }

        writer.WriteStartObject("results");
        foreach (var (name, entry) in report.Entries)
        {
            writer.WriteStartObject(name);
            writer.WriteString("status", entry.Status.ToString());
            writer.WriteString("description", entry.Description);
            writer.WriteStartObject("data");
            foreach (var (key, value) in entry.Data)
            {
                writer.WritePropertyName(key);
                JsonSerializer.Serialize(writer, value, value?.GetType() ?? typeof(object));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(context.RequestAborted);
    }
}
