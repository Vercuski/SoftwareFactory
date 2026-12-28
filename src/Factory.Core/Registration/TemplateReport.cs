namespace Factory.Core.Registration;

/// <summary>What a finding means for registering the template.</summary>
public enum FindingLevel
{
    /// <summary>The template has what the factory needs.</summary>
    Pass,

    /// <summary>It was not checked here; the detail says where it is.</summary>
    NotChecked,

    /// <summary>The factory works without it, but a feature is missing for services of this style.</summary>
    Recommended,

    /// <summary>The factory cannot use the template until this changes.</summary>
    Required,
}

/// <summary>One line of the report.</summary>
/// <param name="Level">What it means for the registration.</param>
/// <param name="Check">What was checked.</param>
/// <param name="Detail">What was found.</param>
/// <param name="Fix">What to change in the template, or null when nothing needs to change.</param>
public sealed record TemplateFinding(FindingLevel Level, string Check, string Detail, string? Fix = null);

/// <summary>What the factory reads from a template package.</summary>
/// <param name="PackageId">The package ID, as the package spells it.</param>
/// <param name="Version">The package version.</param>
/// <param name="ShortName">The template's short name, or null when the package has no usable template.</param>
/// <param name="Options">The options the create form can offer, in the template's order.</param>
/// <param name="WorkflowReferences">The refs of the factory workflows that the template's pipeline calls.</param>
/// <param name="GeneratesWithoutActions">
/// Whether `dotnet new` only writes files: the template has no post-action that would run something on this machine.
/// </param>
/// <param name="Findings">The findings.</param>
public sealed record TemplateInspection(
    string PackageId,
    string Version,
    string? ShortName,
    IReadOnlyList<StyleOption> Options,
    IReadOnlyList<string> WorkflowReferences,
    bool GeneratesWithoutActions,
    IReadOnlyList<TemplateFinding> Findings)
{
    /// <summary>Gets whether nothing blocks the registration.</summary>
    public bool Usable => ShortName is not null && Findings.All(finding => finding.Level != FindingLevel.Required);
}
