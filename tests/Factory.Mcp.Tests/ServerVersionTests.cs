using System.Reflection;
using Factory.Mcp;

namespace Factory.Mcp.Tests;

[TestFixture]
internal sealed class ServerVersionTests
{
    [TestCase("1.1.0+3f2a9c1d", "1.1.0")]
    [TestCase("1.1.1-alpha.0.3+3f2a9c1d", "1.1.1-alpha.0.3")]
    [TestCase("1.1.0", "1.1.0")]
    [TestCase("", "0.0.0")]
    [TestCase(null, "0.0.0")]
    [TestCase("+3f2a9c1d", "0.0.0")]
    public void Drops_the_build_metadata(string? informational, string expected) =>
        Assert.That(ServerVersion.FromInformationalVersion(informational), Is.EqualTo(expected));

    [Test]
    public void Current_is_the_package_version_not_the_assembly_version()
    {
        string informational = typeof(ServerVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ServerVersion.Current, Is.EqualTo(informational.Split('+')[0]));
            Assert.That(ServerVersion.Current, Does.Not.Contain('+'));
            Assert.That(ServerVersion.Current, Does.Match(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$"));
        }
    }
}
