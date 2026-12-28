using System.Net;
using System.Text;
using Factory.Core;
using Factory.Core.Registration;
using Factory.Portal.Creation;
using Factory.Portal.GitHub;
using Factory.Portal.Scorecards;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Registration;

/// <summary>What the "Register a template" form posts.</summary>
/// <param name="Name">The style's display name.</param>
/// <param name="Description">What the style produces.</param>
/// <param name="PackageAddress">The package's page on nuget.org.</param>
/// <param name="Key">The style key, or empty to choose it.</param>
public sealed record TemplateRequest(string Name, string Description, string PackageAddress, string Key);

/// <summary>A form that was checked, and its report.</summary>
/// <param name="Request">The form.</param>
/// <param name="Login">Who posted it, or null without sign-in.</param>
/// <param name="Inspection">What was read from the package, with every finding.</param>
/// <param name="Style">The catalog entry, or null when the template cannot be registered.</param>
/// <param name="Replaces">The registered style it updates, or null for a new one.</param>
public sealed record TemplateRegistration(TemplateRequest Request, string? Login, TemplateInspection Inspection, Style? Style, Style? Replaces)
{
    /// <summary>Gets whether it can be proposed.</summary>
    public bool CanRegister => Style is not null && Inspection.Usable;

    /// <summary>Gets whether it would change the catalog.</summary>
    public bool Changes => Style is not null && (Replaces is null || StyleCatalog.StyleJson(Style) != StyleCatalog.StyleJson(Replaces));
}

/// <summary>Checks a template package from nuget.org, and proposes it for the catalog in a pull request.</summary>
/// <param name="gallery">nuget.org.</param>
/// <param name="generator">Creates a service from the template, to see that it can.</param>
/// <param name="github">The GitHub API, called as the signed-in user.</param>
/// <param name="styles">The factory's style catalog.</param>
/// <param name="options">The portal settings.</param>
/// <param name="time">The clock.</param>
public sealed class TemplateRegistrar(
    NuGetGallery gallery,
    ServiceGenerator generator,
    GitHubClient github,
    StyleCatalog styles,
    IOptions<PortalOptions> options,
    TimeProvider time)
{
    private string Repository => options.Value.FactoryRepository;

    /// <summary>Downloads and checks the package.</summary>
    /// <param name="request">The form.</param>
    /// <param name="login">The signed-in user, or null. Only for a signed-in user is a service created from the package.</param>
    /// <param name="cancellationToken">A token that stops the work.</param>
    /// <returns>The report.</returns>
    /// <exception cref="RegistrationException">The address does not lead to a package.</exception>
    public async Task<TemplateRegistration> InspectAsync(TemplateRequest request, string? login, CancellationToken cancellationToken)
    {
        NuGetPackageReference reference = NuGetPackageReference.Parse(request.PackageAddress)
            ?? throw new RegistrationException("Enter the address of a package on nuget.org, such as https://www.nuget.org/packages/Vercuski.OnionArch.Templates/.");
        DownloadedPackage package;
        try
        {
            package = await gallery.DownloadAsync(reference, cancellationToken).ConfigureAwait(false);
        }
        catch (PackageUnavailableException exception)
        {
            throw new RegistrationException(exception.Message);
        }

        TemplateInspection inspection = new TemplateInspector(Repository).Inspect(package.Id, package.Version, package.Content);
        List<TemplateFinding> findings = [.. inspection.Findings];
        Style? style = null;
        if (inspection.ShortName is not null)
        {
            try
            {
                style = StyleRegistration.Create(inspection, request.Name, request.Description, request.Key, styles);
            }
            catch (RegistrationException exception)
            {
                findings.Add(new TemplateFinding(FindingLevel.Required, "Catalog entry", exception.Message, "Change the form and check the package again."));
            }
        }

        if (style is not null)
        {
            await CheckAgainstRepositoryAsync(style.Key, inspection.WorkflowReferences, findings, cancellationToken).ConfigureAwait(false);
            findings.Add(await CreateServiceAsync(style, inspection, login, cancellationToken).ConfigureAwait(false));
            findings.Add(new TemplateFinding(FindingLevel.NotChecked, "Build and tests", "The pull request's CI builds a service with each factory option the template has, and runs its tests."));
        }

        return new TemplateRegistration(request, login, inspection with { Findings = findings }, style, style is null ? null : styles.Find(style.Key));
    }

    /// <summary>Opens a pull request that puts the template in the factory's <c>templates.json</c>.</summary>
    /// <param name="registration">A checked form.</param>
    /// <param name="cancellationToken">A token that stops the work.</param>
    /// <returns>The pull request; an open one for the same version is returned as it is.</returns>
    /// <exception cref="RegistrationException">It cannot be registered, changes nothing, or GitHub refused a step.</exception>
    public async Task<GitHubPullRequest> ProposeAsync(TemplateRegistration registration, CancellationToken cancellationToken)
    {
        if (!registration.CanRegister)
        {
            throw new RegistrationException("The report has required changes, so this template cannot be registered yet.");
        }

        try
        {
            GitHubRepository repository = await github.GetRepositoryBySlugAsync(Repository, cancellationToken).ConfigureAwait(false);
            string head = await github.GetBranchHeadAsync(Repository, repository.DefaultBranch, cancellationToken).ConfigureAwait(false);
            GitHubFile file = await github.GetFileAtAsync(Repository, LiveStyleCatalog.RepositoryPath, head, cancellationToken).ConfigureAwait(false);

            // Against the file as it is now: it may have changed since the package was checked.
            StyleCatalog current = StyleCatalog.Parse(file.Text);
            TemplateRequest request = registration.Request;
            Style style = StyleRegistration.Create(registration.Inspection, request.Name, request.Description, registration.Style!.Key, current);
            Style? before = current.Find(style.Key);
            if (before is not null && StyleCatalog.StyleJson(before) == StyleCatalog.StyleJson(style))
            {
                throw new RegistrationException($"{style.PackageId} {style.Version} is already registered as '{style.Key}' with these details, so there is nothing to change.");
            }

            string json = current.With(style).ToJson();
            if (file.Text.Contains("\r\n", StringComparison.Ordinal))
            {
                json = json.Replace("\n", "\r\n", StringComparison.Ordinal);
            }

            string branch = $"templates/{style.Key}-{style.Version}";
            try
            {
                await github.CreateBranchAsync(Repository, branch, head, cancellationToken).ConfigureAwait(false);
            }
            catch (GitHubApiException exception) when (exception.StatusCode == HttpStatusCode.UnprocessableEntity)
            {
                if (await github.FindPullRequestAsync(Repository, branch, cancellationToken).ConfigureAwait(false) is { } open)
                {
                    return open;
                }

                // Left over from a merged or closed pull request, or from a step below that failed.
                branch = $"{branch}-{time.GetUtcNow():yyyyMMddHHmmss}";
                await github.CreateBranchAsync(Repository, branch, head, cancellationToken).ConfigureAwait(false);
            }

            string title = before is null ? $"Register the {style.Key} template {style.Version}" : $"Update the {style.Key} template to {style.Version}";
            await github.ReplaceFileAsync(Repository, branch, LiveStyleCatalog.RepositoryPath, json, file.Sha, title, cancellationToken).ConfigureAwait(false);
            return await github.CreatePullRequestAsync(Repository, branch, repository.DefaultBranch, title, Description(style, before, registration.Inspection.Findings), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (GitHubApiException exception)
        {
            throw new RegistrationException($"The pull request could not be opened in {Repository}: {exception.Message}");
        }
        catch (FormatException exception)
        {
            throw new RegistrationException($"{Repository}: {exception.Message}");
        }
    }

    /// <summary>Writes the pull request's description.</summary>
    /// <param name="style">The new entry.</param>
    /// <param name="before">The entry it replaces, or null.</param>
    /// <param name="findings">The report.</param>
    /// <returns>The description, in Markdown.</returns>
    internal static string Description(Style style, Style? before, IReadOnlyList<TemplateFinding> findings)
    {
        StringBuilder text = new();
        string package = $"[{style.PackageId} {style.Version}](https://www.nuget.org/packages/{style.PackageId}/{style.Version})";
        text.Append(before is null
            ? $"Adds the `{style.Key}` style from {package}.\n"
            : $"Updates the `{style.Key}` style from {before.Version} to {package}.\n");
        text.Append("\nThe portal and new runs of the `factory` command and the MCP server use it once this is merged.\n");
        Section("Recommended changes to the template", FindingLevel.Recommended);
        Section("Checked", FindingLevel.Pass);
        Section("Not checked by the portal", FindingLevel.NotChecked);
        return text.Append("\nOpened from the portal's **Register a template** page.\n").ToString();

        void Section(string title, FindingLevel level)
        {
            TemplateFinding[] lines = [.. findings.Where(finding => finding.Level == level)];
            if (lines.Length > 0)
            {
                text.Append("\n### ").Append(title).Append("\n\n");
                foreach (TemplateFinding finding in lines)
                {
                    text.Append("- **").Append(finding.Check).Append("**: ").Append(finding.Detail.ReplaceLineEndings(" "));
                    text.Append(finding.Fix is null ? "\n" : $" {finding.Fix.ReplaceLineEndings(" ")}\n");
                }
            }
        }
    }

    private async Task CheckAgainstRepositoryAsync(string key, IReadOnlyList<string> references, List<TemplateFinding> findings, CancellationToken cancellationToken)
    {
        const string workflows = "Factory workflows";
        const string preset = "Spec Kit preset";
        try
        {
            if (references.Count > 0)
            {
                string? newest = Scorecard.NewestReleaseTag((await github.ListTagsAsync(Repository, cancellationToken).ConfigureAwait(false)).Select(tag => tag.Name));
                string called = string.Join(", ", references.Select(reference => $"`{reference}`"));
                findings.Add(references.Count == 1 && (newest is null || references[0] == newest)
                    ? new TemplateFinding(FindingLevel.Pass, workflows, $"The pipeline calls the factory's workflows at {called}.")
                    : new TemplateFinding(
                        FindingLevel.Recommended,
                        workflows,
                        $"The pipeline calls the factory's workflows at {called}{(newest is null ? string.Empty : $"; the newest release is `{newest}`")}.",
                        $"Call one release{(newest is null ? string.Empty : $", {newest}")}, in the template's next version."));
            }

            string path = $"spec-kit/factory-{key}/preset.yml";
            findings.Add(await github.GetFileAsync(Repository, path, cancellationToken).ConfigureAwait(false) is not null
                ? new TemplateFinding(FindingLevel.Pass, preset, $"The factory has `{path}`.")
                : new TemplateFinding(FindingLevel.Recommended, preset, "The factory has no Spec Kit preset for this style.", $"Add spec-kit/factory-{key} to the factory's repository to use Spec Kit with it."));
        }
        catch (GitHubApiException exception)
        {
            findings.Add(new TemplateFinding(FindingLevel.NotChecked, "Factory release", $"GitHub could not be read: {exception.Message}"));
        }
    }

    private async Task<TemplateFinding> CreateServiceAsync(Style style, TemplateInspection inspection, string? login, CancellationToken cancellationToken)
    {
        const string check = "Create a service";
        if (!inspection.Usable)
        {
            return new TemplateFinding(FindingLevel.NotChecked, check, "Not tried, because of the required changes.");
        }

        if (!inspection.GeneratesWithoutActions)
        {
            return new TemplateFinding(FindingLevel.NotChecked, check, "Not tried here, because the template's post-actions would run in the portal. The pull request's CI does it.");
        }

        if (login is null)
        {
            return new TemplateFinding(FindingLevel.NotChecked, check, "Not tried, because nobody is signed in. The pull request's CI does it.");
        }

        return await generator.ProbeAsync(style, cancellationToken).ConfigureAwait(false) is { } problem
            ? new TemplateFinding(FindingLevel.Required, check, problem, "Fix the template, publish it, and check it again.")
            : new TemplateFinding(FindingLevel.Pass, check, "`dotnet new` creates a service that accepts every option.");
    }
}
