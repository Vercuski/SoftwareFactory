
<!--
  Filled in for a service generated from the Software Factory's vsca template. Check each line against
  AGENTS.md and the service's Directory.Packages.props, and change only what this feature changes.
-->

**Language/Version**: C# on .NET 11 (`net11.0`)

**Primary Dependencies**: ASP.NET Core minimal APIs with vertical slices, FluentValidation, and the data access
AGENTS.md names (EF Core or Dapper)

**Storage**: The database AGENTS.md names (SQL Server, PostgreSQL or MySQL), or N/A

**Testing**: NUnit with `Microsoft.AspNetCore.Mvc.Testing`, SQLite, Testcontainers for the database integration
tests, and NetArchTest architecture tests; run with `dotnet test`

**Build**: `dotnet build` with 0 warnings (warnings are errors)

**Source Layout**: The projects in "Layout and layers" of AGENTS.md. Under Project Structure, list the real paths
this feature adds or changes, such as `[Service].Presentation.API/Features/[Feature]/[Verb][Thing].cs`, its tests in
`[Service].Tests/UnitTests/` and `[Service].Tests/IntegrationTests/`, and entities in `[Service].Domain/Entities/`,
instead of the generic `src/` and `tests/` trees.

**Target Platform**: Linux container (ASP.NET Core)

**Project Type**: web-service

**Performance Goals**: [domain-specific, e.g., 1000 req/s or NEEDS CLARIFICATION]

**Constraints**: [domain-specific, e.g., <200ms p95 or NEEDS CLARIFICATION]

**Scale/Scope**: [domain-specific, e.g., 10k users or NEEDS CLARIFICATION]

