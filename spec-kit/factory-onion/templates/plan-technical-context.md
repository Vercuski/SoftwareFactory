
<!--
  Filled in for a service generated from the Software Factory's Onion template. Check each line against
  AGENTS.md and the service's Directory.Packages.props, and change only what this feature changes.
-->

**Language/Version**: C# on .NET 11 (`net11.0`)

**Primary Dependencies**: Onion architecture with CQRS use cases (requests and handlers returning `Result<T>`), the
hosts AGENTS.md lists (ASP.NET Core API controllers, Blazor Server web, console worker), and the data access it
names (EF Core, Dapper or both)

**Storage**: The database AGENTS.md names (SQL Server, PostgreSQL, MySQL, or all three), or N/A

**Testing**: NUnit with FakeItEasy, SQLite, `Microsoft.AspNetCore.Mvc.Testing` and NetArchTest architecture tests;
run with `dotnet test`

**Build**: `dotnet build` with 0 warnings (warnings are errors)

**Source Layout**: The projects in "Layout and layers" of AGENTS.md. Under Project Structure, list the real paths
this feature adds or changes, such as `[Service].Application/Actions/[Entity]/Commands/[Verb][Entity].cs`, DTOs in
`[Service].Application/Contracts/Dtos/`, controllers in `[Service].Presentation.API/Controllers/` and tests in
`[Service].Tests/ApplicationTests/`, instead of the generic `src/` and `tests/` trees.

**Target Platform**: Linux container (ASP.NET Core or generic host)

**Project Type**: web-service

**Performance Goals**: [domain-specific, e.g., 1000 req/s or NEEDS CLARIFICATION]

**Constraints**: [domain-specific, e.g., <200ms p95 or NEEDS CLARIFICATION]

**Scale/Scope**: [domain-specific, e.g., 10k users or NEEDS CLARIFICATION]

