# Factory.Sdk

Shared MSBuild conventions for services created by the software factory. It contains no assemblies.

## Use it

As a project SDK, where every default applies, including `TargetFramework`:

```xml
<Project Sdk="Factory.Sdk/VERSION;Microsoft.NET.Sdk">
</Project>
```

`Factory.Sdk` must come first. The other order fails with error FACTORY001.

Or as a package. NuGet needs the framework before it can restore packages, so declare it yourself:

```xml
<PropertyGroup>
  <TargetFramework>net11.0</TargetFramework>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Factory.Sdk" Version="VERSION" PrivateAssets="all" />
</ItemGroup>
```

Pick one of the two per project. Both bring in MinVer, so remove any `PackageReference` to MinVer.

## Defaults

| Property | Default |
| --- | --- |
| `TargetFramework` | `net11.0` (project SDK only) |
| `Nullable` | `enable` |
| `ImplicitUsings` | `enable` |
| `TreatWarningsAsErrors` | `true` |
| `AnalysisLevel` | `latest-recommended` |
| `DisableTransitiveProjectReferences` | `true` |
| `MinVerTagPrefix` | `v` |
| `ProjectKey` | the project name |
| `CompileTimestampUtc` | the build time |

Each is set only when empty, so your own value wins. `ProjectKey`, `CompileTimestampUtc`,
`Configuration` and `EnvironmentName` (when set) are written to the assembly as
`AssemblyMetadataAttribute` values. Set `MinVerSkip` to `true` to turn off git-based versions.
