using ModelContextProtocol;

namespace Factory.Mcp;

/// <summary>
/// The folder the server may work in. Every path a tool takes is resolved against it and must stay inside it,
/// also after following symbolic links and junctions, so an agent cannot read, build or write elsewhere.
/// </summary>
public sealed class Workspace
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Creates the workspace.</summary>
    /// <param name="root">The workspace folder. It must exist.</param>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    public Workspace(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(full))
        {
            throw new DirectoryNotFoundException($"The workspace folder '{full}' does not exist.");
        }

        // Compare against the real folder, so a workspace that is itself a link still contains its own files.
        Root = Path.TrimEndingDirectorySeparator(RealPath(full));
    }

    /// <summary>Gets the workspace folder's full path.</summary>
    public string Root { get; }

    /// <summary>
    /// Resolves <paramref name="path"/>, relative to the workspace or absolute, and checks that it is inside the
    /// workspace. The path does not have to exist.
    /// </summary>
    /// <param name="path">The path; null or empty means the workspace itself.</param>
    /// <returns>The full path.</returns>
    /// <exception cref="McpException">The path is outside the workspace, or is not a valid path.</exception>
    public string Resolve(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Root;
        }

        if (path.Contains('\0', StringComparison.Ordinal))
        {
            throw new McpException("The path contains a NUL character.");
        }

        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, Root));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new McpException($"'{path}' is not a valid path.", exception);
        }

        if (!Contains(full) || !Contains(RealPath(full)))
        {
            throw new McpException($"'{path}' is outside the workspace ({Root}). Use a path inside it.");
        }

        return full;
    }

    /// <summary>Returns <paramref name="fullPath"/> relative to the workspace, with forward slashes.</summary>
    /// <param name="fullPath">A full path inside the workspace.</param>
    /// <returns>The relative path, or "." for the workspace itself.</returns>
    public string Relative(string fullPath)
    {
        string relative = Path.GetRelativePath(Root, fullPath);
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    private bool Contains(string fullPath) =>
        string.Equals(fullPath, Root, PathComparison)
        || fullPath.StartsWith(Root + Path.DirectorySeparatorChar, PathComparison);

    /// <summary>
    /// Follows every link in the existing part of <paramref name="fullPath"/>, from the top down, and returns the
    /// path it really names. The part that does not exist yet is appended unchanged.
    /// </summary>
    private static string RealPath(string fullPath)
    {
        string? existing = fullPath;
        Stack<string> missing = new();
        while (existing is not null && !Path.Exists(existing))
        {
            missing.Push(Path.GetFileName(existing));
            existing = Path.GetDirectoryName(existing);
        }

        if (existing is null)
        {
            return fullPath;
        }

        string real = Path.GetPathRoot(existing)!;
        foreach (string segment in existing[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, segment);
            FileSystemInfo info = Directory.Exists(real) ? new DirectoryInfo(real) : new FileInfo(real);
            if (info.LinkTarget is not null)
            {
                FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    real = Path.TrimEndingDirectorySeparator(target.FullName);
                }
            }
        }

        while (missing.Count > 0)
        {
            real = Path.Combine(real, missing.Pop());
        }

        return real;
    }
}
