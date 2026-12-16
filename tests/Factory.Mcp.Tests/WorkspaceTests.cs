using Factory.Mcp;
using ModelContextProtocol;

namespace Factory.Mcp.Tests;

[TestFixture]
internal sealed class WorkspaceTests
{
    private string _root = null!;
    private Workspace _workspace = null!;

    [SetUp]
    public void CreateWorkspace()
    {
        _root = Path.Combine(Path.GetTempPath(), "factory-mcp-ws-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "inside"));
        _workspace = new Workspace(_root);
    }

    [TearDown]
    public void DeleteWorkspace()
    {
        Directory.Delete(_root, recursive: true);
        if (Directory.Exists(_root + "-evil"))
        {
            Directory.Delete(_root + "-evil", recursive: true);
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(".")]
    [TestCase("./")]
    public void An_empty_or_dot_path_is_the_workspace(string? path) =>
        Assert.That(_workspace.Resolve(path), Is.EqualTo(_workspace.Root));

    [TestCase("inside")]
    [TestCase("inside/new/deeper")]
    [TestCase("inside/../inside/x")]
    [TestCase("not-there-yet")]
    public void Relative_paths_inside_are_resolved(string path) =>
        Assert.That(_workspace.Resolve(path), Is.EqualTo(Path.GetFullPath(Path.Combine(_workspace.Root, path)).TrimEnd(Path.DirectorySeparatorChar)));

    [Test]
    public void An_absolute_path_inside_is_allowed() =>
        Assert.That(_workspace.Resolve(Path.Combine(_root, "inside")), Is.EqualTo(Path.Combine(_workspace.Root, "inside")));

    [TestCase("..")]
    [TestCase("../elsewhere")]
    [TestCase("inside/../../elsewhere")]
    [TestCase("inside/../..")]
    public void Relative_paths_that_climb_out_are_refused(string path) =>
        Assert.That(() => _workspace.Resolve(path), Throws.TypeOf<McpException>().With.Message.Contains("outside the workspace"));

    [Test]
    public void An_absolute_path_outside_is_refused() =>
        Assert.That(() => _workspace.Resolve(Path.GetTempPath()), Throws.TypeOf<McpException>());

    [Test]
    public void A_sibling_whose_name_starts_with_the_root_is_refused()
    {
        // "C:\ws-evil" starts with "C:\ws" as a string, but is not inside it.
        Directory.CreateDirectory(_root + "-evil");
        Assert.That(() => _workspace.Resolve(_root + "-evil"), Throws.TypeOf<McpException>());
    }

    [Test]
    public void A_path_with_a_nul_character_is_refused() =>
        Assert.That(() => _workspace.Resolve("inside\0x"), Throws.TypeOf<McpException>());

    [Test]
    public void A_link_inside_that_points_outside_is_refused()
    {
        string outside = Path.Combine(Path.GetTempPath(), "factory-mcp-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        try
        {
            string link = Path.Combine(_root, "escape");
            if (!TryCreateDirectoryLink(link, outside))
            {
                Assert.Ignore("This machine cannot create directory links (on Windows, Developer Mode or admin rights are needed).");
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(() => _workspace.Resolve("escape"), Throws.TypeOf<McpException>());
                Assert.That(() => _workspace.Resolve("escape/new-service"), Throws.TypeOf<McpException>());
            }
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Test]
    public void A_missing_workspace_folder_is_refused() =>
        Assert.That(() => new Workspace(Path.Combine(_root, "missing")), Throws.TypeOf<DirectoryNotFoundException>());

    [Test]
    public void Relative_returns_forward_slashes() =>
        Assert.That(_workspace.Relative(Path.Combine(_workspace.Root, "a", "b")), Is.EqualTo("a/b"));

    private static bool TryCreateDirectoryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            // Windows without Developer Mode cannot create symbolic links, but anyone can create a junction.
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            using System.Diagnostics.Process? mklink = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { UseShellExecute = false, RedirectStandardOutput = true });
            mklink?.WaitForExit();
            return Directory.Exists(link);
        }
    }
}
