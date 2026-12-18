using System.Text;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Portal.Auth;
using Factory.Portal.Catalog;
using Factory.Portal.GitHub;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Creation;

/// <summary>A request to create a service in a new GitHub repository.</summary>
/// <param name="Service">The service.</param>
/// <param name="RepositoryName">The repository name.</param>
/// <param name="Description">The repository description, or null.</param>
/// <param name="Private">Whether the repository is private.</param>
public sealed record RepositoryRequest(ServiceRequest Service, string RepositoryName, string? Description, bool Private);

/// <summary>A repository created for a new service.</summary>
/// <param name="Repository">The repository.</param>
/// <param name="Files">How many files the first commit has.</param>
/// <param name="Commit">The first commit's SHA.</param>
public sealed record PublishedRepository(GitHubRepository Repository, int Files, string Commit);

/// <summary>
/// Creates a service, creates a GitHub repository for it, and pushes the service as the repository's first commit,
/// all through the GitHub API, so no token is written into a git remote.
/// </summary>
/// <param name="generator">Creates the service.</param>
/// <param name="github">The GitHub API, called as the signed-in user.</param>
/// <param name="styles">The factory's style catalog.</param>
/// <param name="options">The portal settings.</param>
public sealed partial class RepositoryPublisher(
    ServiceGenerator generator,
    GitHubClient github,
    StyleCatalog styles,
    IOptions<PortalOptions> options)
{
    private const int ParallelBlobs = 8;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Creates the service and its repository.</summary>
    /// <param name="request">The request.</param>
    /// <param name="login">The signed-in user's GitHub login.</param>
    /// <param name="cancellationToken">A token that stops the work.</param>
    /// <returns>The repository.</returns>
    /// <exception cref="ServiceRequestException">The request is not valid, or GitHub refused a step.</exception>
    public async Task<PublishedRepository> PublishAsync(RepositoryRequest request, string login, CancellationToken cancellationToken)
    {
        if (!IsValidRepositoryName(request.RepositoryName))
        {
            throw new ServiceRequestException(
                $"'{request.RepositoryName}' is not a valid repository name. Use up to 100 letters, digits, hyphens, underscores and dots.");
        }

        string owner = options.Value.GitHub.Owner;
        bool ownerIsUser = string.Equals(owner, login, StringComparison.OrdinalIgnoreCase);
        string slug = $"{owner}/{request.RepositoryName}";
        ServiceRequest service = request.Service with { Owner = $"user:{login}", ProjectSlug = slug };
        Style? style = styles.Find(service.Style);

        // The service is created first, so a failing `dotnet new` leaves no empty repository behind.
        return await generator.GenerateAsync(
            service,
            async (folder, token) =>
            {
                GitHubRepository repository;
                try
                {
                    repository = await github.CreateRepositoryAsync(owner, ownerIsUser, request.RepositoryName, request.Description, request.Private, token)
                        .ConfigureAwait(false);
                }
                catch (GitHubApiException exception)
                {
                    throw new ServiceRequestException(CreateFailed(exception, owner, ownerIsUser, request.RepositoryName));
                }

                try
                {
                    string message = style is null ? $"Create {service.Name}" : $"Create {service.Name} from {style.PackageId} {style.Version}";
                    (int files, string commit) = await PushAsync(repository, folder, message, token).ConfigureAwait(false);
                    return new PublishedRepository(repository, files, commit);
                }
                catch (GitHubApiException exception)
                {
                    throw new ServiceRequestException(
                        $"{repository.FullName} was created, but pushing the service to it failed: {exception.Message} Delete the repository and try again.");
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Whether <paramref name="name"/> can name a GitHub repository.</summary>
    /// <param name="name">The proposed name.</param>
    /// <returns>True when GitHub accepts it unchanged.</returns>
    public static bool IsValidRepositoryName(string name) => RepositoryName().IsMatch(name) && name is not ("." or "..");

    /// <summary>
    /// Pushes every file in <paramref name="folder"/> as the repository's only commit. The Git Data API refuses an
    /// empty repository, so one file is first written with the contents API, which creates the default branch; the
    /// branch is then moved to a commit with no parent that holds every file, which replaces that first commit.
    /// </summary>
    internal async Task<(int Files, string Commit)> PushAsync(GitHubRepository repository, string folder, string message, CancellationToken cancellationToken)
    {
        string full = repository.FullName;
        List<(string Path, byte[] Bytes)> files = [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (Path.GetRelativePath(folder, file).Replace('\\', '/'), File.ReadAllBytes(file)))
            .OrderBy(file => file.Item1, StringComparer.Ordinal)];
        if (files.Count == 0)
        {
            throw new ServiceRequestException("The template created no files.");
        }

        (string firstPath, byte[] firstBytes) = files.FirstOrDefault(file => file.Path == CatalogInfo.FileName) is { Path: not null } catalog ? catalog : files[0];
        await github.PutFileAsync(full, firstPath, firstBytes, message, cancellationToken).ConfigureAwait(false);

        GitTreeEntry[] entries = new GitTreeEntry[files.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, files.Count),
            new ParallelOptions { MaxDegreeOfParallelism = ParallelBlobs, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                (string path, byte[] bytes) = files[index];
                string mode = path.EndsWith(".sh", StringComparison.Ordinal) ? "100755" : "100644";

                // Text goes inline in the tree; anything else (images, fonts) becomes a blob first.
                entries[index] = AsText(bytes) is { } text
                    ? new GitTreeEntry(path, mode, "blob", null, text)
                    : new GitTreeEntry(path, mode, "blob", await github.CreateBlobAsync(full, bytes, token).ConfigureAwait(false), null);
            }).ConfigureAwait(false);

        string tree = await github.CreateTreeAsync(full, entries, cancellationToken).ConfigureAwait(false);
        string commit = await github.CreateCommitAsync(full, message, tree, [], cancellationToken).ConfigureAwait(false);
        await github.UpdateBranchAsync(full, repository.DefaultBranch, commit, force: true, cancellationToken).ConfigureAwait(false);
        return (files.Count, commit);
    }

    private static string? AsText(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return null;
        }

        try
        {
            // GetString keeps a byte order mark as U+FEFF, so it is written back unchanged.
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string CreateFailed(GitHubApiException exception, string owner, bool ownerIsUser, string name) => exception.StatusCode switch
    {
        System.Net.HttpStatusCode.UnprocessableEntity => $"GitHub could not create {owner}/{name}; a repository by that name may already exist. {exception.Message}",
        System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden when !ownerIsUser =>
            $"You cannot create repositories in {owner}. Portal:GitHub:Owner must be your own login or an organization you can create repositories in. {exception.Message}",
        _ => $"GitHub could not create {owner}/{name}: {exception.Message}",
    };

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryName();
}

/// <summary>Maps the endpoint that the create form's "Create repository" button posts to.</summary>
public static class RepositoryEndpoints
{
    /// <summary>The form field with the repository name.</summary>
    public const string RepositoryField = "repository";

    /// <summary>The form field with the repository description.</summary>
    public const string DescriptionField = "description";

    /// <summary>The form field that is <c>true</c> for a private repository.</summary>
    public const string PrivateField = "private";

    /// <summary>
    /// Maps <c>POST /create/repository</c>, which creates the repository and goes to the new service's page, or back
    /// to the form with the reason. It needs a signed-in user, so without sign-in it only explains that.
    /// </summary>
    /// <param name="endpoints">The app.</param>
    /// <param name="options">The portal settings, as configured at startup.</param>
    /// <returns>The endpoint.</returns>
    public static IEndpointConventionBuilder MapRepositoryCreation(this IEndpointRouteBuilder endpoints, PortalOptions options)
    {
        IEndpointConventionBuilder endpoint = endpoints.MapPost("/create/repository", CreateAsync).DisableRequestTimeout();
        return options.SignInConfigured ? endpoint.RequireAuthorization(PortalAuthentication.AllowedLoginPolicy) : endpoint;
    }

    private static async Task<IResult> CreateAsync(
        [FromForm] IFormCollection form,
        RepositoryPublisher publisher,
        GitHubAccess access,
        ServiceCatalog catalog,
        CancellationToken cancellationToken)
    {
        ServiceRequest service = ServiceGenerationEndpoints.ReadRequest(form);
        string repositoryName = form[RepositoryField].ToString().Trim();
        if (repositoryName.Length == 0)
        {
            repositoryName = service.Name;
        }

        if (access.Login is not { } login)
        {
            return ServiceGenerationEndpoints.BackToForm(service, "Creating a repository needs GitHub sign-in, which is not set up. See docs/portal.md.");
        }

        string? description = form[DescriptionField].ToString().Trim() is { Length: > 0 } text ? text : null;
        bool isPrivate = string.Equals(form[PrivateField].ToString(), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            PublishedRepository published = await publisher.PublishAsync(new RepositoryRequest(service, repositoryName, description, isPrivate), login, cancellationToken)
                .ConfigureAwait(false);
            catalog.Refresh();
            return Results.LocalRedirect($"/services/{Uri.EscapeDataString(published.Repository.Name)}?created={published.Files}");
        }
        catch (ServiceRequestException exception)
        {
            return ServiceGenerationEndpoints.BackToForm(service, exception.Message);
        }
    }
}
