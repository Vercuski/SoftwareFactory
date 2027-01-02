
<!--
  Filled in for a service generated from the Software Factory's microservice template. Check each line against
  AGENTS.md and the service's Directory.Packages.props, and change only what this feature changes.
-->

**Language/Version**: C# on .NET 11 (`net11.0`)

**Primary Dependencies**: ASP.NET Core, and the providers that "Interfaces and their providers" in AGENTS.md names. Their
libraries are used in Infrastructure only. List any provider this feature adds or swaps, with its interface

**API**: What AGENTS.md names (REST, gRPC, GraphQL or none). List the endpoints, calls or fields this feature adds or
changes, and whether callers outside reach them through the gateway

**Messaging**: The broker AGENTS.md names (RabbitMQ, Kafka or Azure Service Bus), or N/A. List the integration events this
feature adds or changes, with their publishers and handlers

**Storage**: The database AGENTS.md names (SQL Server, PostgreSQL, MySQL or MongoDB), or N/A

**Testing**: NUnit with in-memory providers for the use cases, `Microsoft.AspNetCore.Mvc.Testing` and Testcontainers for
the running service, and architecture tests; run with `dotnet test`

**Build**: `dotnet build` with 0 warnings (warnings are errors)

**Source Layout**: The projects in "Layout and layers" of AGENTS.md. Under Project Structure, list the real paths
this feature adds or changes, such as `[Service].Application/[Area]/[Verb][Thing].cs`, aggregates in
`[Service].Domain/[Area]/`, integration events in `[Service].Contracts/[Area]/`, and tests in
`[Service].Tests/UnitTests/` and `[Service].Tests/ServiceTests/`, instead of the generic `src/` and `tests/` trees.

**Target Platform**: Linux container (ASP.NET Core)

**Project Type**: web-service

**Performance Goals**: [domain-specific, e.g., 1000 req/s or NEEDS CLARIFICATION]

**Constraints**: [domain-specific, e.g., <200ms p95 or NEEDS CLARIFICATION]

**Scale/Scope**: [domain-specific, e.g., 10k users or NEEDS CLARIFICATION]

