using System.Net;
using System.Text;

namespace Factory.Portal.Tests;

/// <summary>Answers GitHub API requests from a table, and records what was asked.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> routes = new(StringComparer.Ordinal);

    public List<string> Requests { get; } = [];

    /// <summary>Answers requests for <paramref name="pathAndQuery"/> with <paramref name="body"/>.</summary>
    public FakeGitHub Json(string pathAndQuery, string body, string? link = null) =>
        Route(pathAndQuery, () =>
        {
            HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (link is not null)
            {
                response.Headers.Add("Link", link);
            }

            return response;
        });

    /// <summary>Answers a contents request for a file with its raw text.</summary>
    public FakeGitHub File(string repository, string path, string text) =>
        Route($"/repos/{repository}/contents/{path}", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });

    public FakeGitHub Route(string pathAndQuery, Func<HttpResponseMessage> respond)
    {
        routes[pathAndQuery] = respond;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string key = request.RequestUri!.PathAndQuery;
        lock (Requests)
        {
            Requests.Add(key);
        }

        HttpResponseMessage response = routes.TryGetValue(key, out Func<HttpResponseMessage>? respond)
            ? respond()
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message":"Not Found"}""") };
        response.RequestMessage = request;
        return Task.FromResult(response);
    }

    public static string Repository(string name, string owner = "acme", bool archived = false) =>
        System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["name"] = name,
            ["full_name"] = $"{owner}/{name}",
            ["description"] = $"The {name} repository",
            ["html_url"] = $"https://github.com/{owner}/{name}",
            ["default_branch"] = "main",
            ["archived"] = archived,
            ["fork"] = false,
            ["private"] = false,
            ["owner"] = new Dictionary<string, string> { ["login"] = owner },
        });
}
