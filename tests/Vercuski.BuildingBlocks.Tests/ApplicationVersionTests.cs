using System.Reflection;
using System.Reflection.Emit;
using Vercuski.BuildingBlocks.AspNetCore.Versioning;

namespace Vercuski.BuildingBlocks.Tests;

internal sealed class ApplicationVersionTests
{
    [TestCase("1.4.1-alpha.0.3+2057147a69", "1.4.1-alpha.0.3", "2057147a69", true)]
    [TestCase("2.0.0", "2.0.0", null, false)]
    [TestCase("1.0.0+", "1.0.0", "", false)]
    public void Parses_an_informational_version(string input, string semantic, string? metadata, bool isPreRelease)
    {
        var version = ApplicationVersion.FromInformationalVersion(input);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(version.InformationalVersion, Is.EqualTo(input));
            Assert.That(version.SemanticVersion, Is.EqualTo(semantic));
            Assert.That(version.BuildMetadata, Is.EqualTo(metadata));
            Assert.That(version.IsPreRelease, Is.EqualTo(isPreRelease));
            Assert.That(version.ToString(), Is.EqualTo(semantic));
        }
    }

    [Test]
    public void Reads_the_informational_version_of_an_assembly()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Stamped") { Version = new Version(9, 9, 9, 9) },
            AssemblyBuilderAccess.Run,
            [new CustomAttributeBuilder(
                typeof(AssemblyInformationalVersionAttribute).GetConstructor([typeof(string)])!, ["1.2.3-rc.1+abc123"])]);

        Assert.That(ApplicationVersion.FromAssembly(assembly).InformationalVersion, Is.EqualTo("1.2.3-rc.1+abc123"));
    }

    [Test]
    public void Falls_back_to_the_assembly_version()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("Plain") { Version = new Version(3, 1, 4, 1) }, AssemblyBuilderAccess.Run);

        Assert.That(ApplicationVersion.FromAssembly(assembly).SemanticVersion, Is.EqualTo("3.1.4"));
    }

    [TestCase(null)]
    [TestCase("  ")]
    public void Rejects_a_blank_version(string? input) =>
        Assert.That(() => ApplicationVersion.FromInformationalVersion(input!), Throws.InstanceOf<ArgumentException>());
}
