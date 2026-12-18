using System.Net;
using System.Text;

namespace Factory.Portal.Tests;

/// <summary>Answers GitHub API requests from a table, and records what was asked.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> routes = new(StringComparer.Ordinal);

    public List<string> Requests { get; } = [];

    /// <summary>Gets each request as method, path and query, body, and Authorization header.</summary>
    public List<(HttpMethod Method, string Path, string? Body, string? Authorization)> Calls { get; } = [];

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

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string key = request.RequestUri!.PathAndQuery;
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add(key);
            Calls.Add((request.Method, key, body, request.Headers.Authorization?.ToString()));
        }

        string route = request.Method == HttpMethod.Get ? key : $"{request.Method} {key}";
        HttpResponseMessage response = routes.TryGetValue(route, out Func<HttpResponseMessage>? respond)
            ? respond()
            : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message":"Not Found"}""") };
        response.RequestMessage = request;
        return response;
    }

    /// <summary>Answers a request other than GET, such as <c>POST /user/repos</c>, with JSON.</summary>
    public FakeGitHub Answer(HttpMethod method, string pathAndQuery, string body, HttpStatusCode status = HttpStatusCode.Created) =>
        Route($"{method} {pathAndQuery}", () => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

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
