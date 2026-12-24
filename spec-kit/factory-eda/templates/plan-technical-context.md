
<!--
  Filled in for a service generated from the Software Factory's eda template. Check each line against
  AGENTS.md and the service's Directory.Packages.props, and change only what this feature changes.
-->

**Language/Version**: C# on .NET 11 (`net11.0`)

**Primary Dependencies**: ASP.NET Core minimal APIs with vertical slices, FluentValidation, EF Core, and events
through `IEventPublisher` and `IEventHandler<TEvent>` (Wolverine underneath, in Infrastructure only)

**Messaging**: The queue AGENTS.md names (RabbitMQ or Azure Service Bus), with an outbox and inbox. List the events this
feature adds or changes, with their names, publishers and handlers

**Storage**: The database AGENTS.md names (SQL Server, PostgreSQL or MySQL), or N/A

**Testing**: NUnit with `Microsoft.AspNetCore.Mvc.Testing`, SQLite, Testcontainers for the flow tests through a
real database and both queues, and NetArchTest architecture tests; run with `dotnet test`

**Build**: `dotnet build` with 0 warnings (warnings are errors)

**Source Layout**: The projects in "Layout and layers" of AGENTS.md. Under Project Structure, list the real paths
this feature adds or changes, such as `[Service].Api/Features/[Feature]/[Verb][Thing].cs`, events in
`[Service].Contracts/[Feature]/`, tests in `[Service].Tests/UnitTests/` and `[Service].Tests/FlowTests/`, and
entities in `[Service].Domain/Entities/`, instead of the generic `src/` and `tests/` trees.

**Target Platform**: Linux container (ASP.NET Core)

**Project Type**: web-service

**Performance Goals**: [domain-specific, e.g., 1000 req/s or NEEDS CLARIFICATION]

**Constraints**: [domain-specific, e.g., <200ms p95 or NEEDS CLARIFICATION]

**Scale/Scope**: [domain-specific, e.g., 10k users or NEEDS CLARIFICATION]

