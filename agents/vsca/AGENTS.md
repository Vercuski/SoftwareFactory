# AGENTS.md: <Service> (vertical slice + clean architecture)

This service was created from the Software Factory's **vsca** template (vertical slice architecture over a clean
architecture core). These are the rules for anyone, person or coding agent, who changes it. `<Service>` below stands
for the service's name, for example `Shop.Orders`.

## Build, test, run

```
dotnet build              # 0 warnings: warnings are errors
dotnet test               # unit, integration and architecture tests
dotnet run --project <Service>.Presentation.API
```

Most tests use SQLite. The database integration tests start the real database in a container with Testcontainers;
without Docker they are skipped (ignored) unless the `TEST_DATABASE_CONNECTION` environment variable
points them at a test database. Run `dotnet build --no-incremental` to see every analyzer finding again.

## Layout and layers

| Project | Holds | May use |
| --- | --- | --- |
| `<Service>.Domain` | Entities (`Entities/`), base types (`Abstractions/`) | nothing else in the solution; no EF Core, Dapper or ASP.NET Core |
| `<Service>.Infrastructure` | Persistence (`Persistence/Contexts`, `Persistence/Configurations`), health checks, versioning, correlation, `DependencyInjection` | Domain |
| `<Service>.Presentation.API` | `Program.cs`, `Common/SliceInfrastructure.cs`, and every feature under `Features/<Feature>/` | Domain, Infrastructure |
| `<Service>.Tests` | `ArchitectureTests/`, `IntegrationTests/`, `UnitTests/`, `Support/` | everything |

Dependencies point inwards only: **Domain > Infrastructure > Presentation**. The architecture tests and, when the
service was created with `--source-generators true`, the VBB analyzers enforce this at build time.

## Where a change goes

- **A new endpoint or use case** is a new slice: one file, `Features/<Feature>/<Verb><Thing>.cs`, holding one
  `public static class <Verb><Thing>` with these nested types:
  - `Command` or `Query`: a `sealed record` with only what the client may choose.
  - `Response`: a `sealed record`.
  - `Validator`: a `sealed class Validator : AbstractValidator<Command>` (FluentValidation).
  - `Handler`: a `sealed class Handler(...) : ISliceHandler` that takes its ports in the constructor:
    `IQueryDbContext` to read and `ICommandDbContext` to write (or the Dapper connection factories in a Dapper
    service). It returns typed results (`TypedResults.Ok`, `Created`, `Problems.NotFound`, `Problems.Conflict`).
  - `Endpoint`: a `sealed class Endpoint : IEndpoint` whose `MapEndpoint` maps the route with
    `.WithName(nameof(<Verb><Thing>))`, `.WithTags("<Feature>")` and `.WithValidation<Command>()`.

  `AddSlices` and `MapSlices` find handlers and endpoints by reflection: nothing to register by hand.
- **A slice never uses another slice's types.** Copy the small piece it needs, or move genuinely shared code to
  `Common`, the Domain or Infrastructure.
- **A new entity** goes in `<Service>.Domain/Entities`: `sealed`, derived from `Entity`, a private constructor, a
  static `Create` factory that sets the `Guid.CreateVersion7()` id, and `const` maximum lengths that the
  configuration and validators reuse. Its EF Core mapping is an `internal sealed class <Entity>Configuration :
  IEntityTypeConfiguration<Entity>` in `<Service>.Infrastructure/Persistence/Configurations`.
- **A schema change** needs a migration (see the `add-ef-migration` skill when present).
- **Options classes** implement `IBaseOptionsConfig` and are `sealed`.

## Naming

- Endpoint classes end in `Endpoint`, slice handlers in `Handler`, validators in `Validator`.
- Slice files and classes are `<Verb><Thing>` (`GetOrder`, `PostOrder`, `CancelOrder`); feature folders are plural
  or domain nouns (`Orders`, `Sample`).
- Namespaces follow folders: `<Service>.Presentation.API.Features.<Feature>`.

## Architecture rules (VBB)

The analyzers report these as build errors when the service has `--source-generators true`; otherwise the
architecture tests check the same things. **Fix the code, never suppress a rule.** The `factory` MCP server's
`explain_rule` tool explains any of them.

| Rule | What it checks |
| --- | --- |
| VBB0001 | A `[RegisterImplementations]` method has the wrong shape |
| VBB0101 | A `[GenerateDispatch]` method has the wrong shape |
| VBB0102 | A request has no handler |
| VBB0103 | A request has more than one handler |
| VBB1001 | A layer depends on an outer layer (`vbb_layers`) |
| VBB1002 | A layer uses a forbidden namespace, such as EF Core in the Domain (`vbb_forbidden_namespaces`) |
| VBB1003 | A slice uses another slice's types (`vbb_slices_namespace`) |
| VBB1004 | An endpoint, handler, entity or options class is not sealed (`vbb_sealed_types`) |
| VBB1005 | An endpoint or slice handler is outside `Features` (`vbb_required_namespaces`) |
| VBB1006 | An endpoint, handler or validator lacks its suffix (`vbb_required_suffixes`) |
| VBB1007 | A command or query handler does not take its port (`vbb_handler_ports`); applies to `ICommandHandler`/`IQueryHandler` types, which this style does not use by default |

The generator rules (VBB0001 to VBB0103) only fire when the generators are used.

## Testing expectations

- Every new slice gets tests: a unit test of its handler (see `UnitTests/`) and an integration test through
  `ApiFactory` (see `IntegrationTests/`) that covers success, validation failure (400) and each problem result.
- Keep the architecture tests passing; do not weaken, skip or delete a test to make a change pass.
- Name tests `<Unit>_Should_<Outcome>[_When<Condition>]`.

## Definition of done

1. `dotnet build` succeeds with 0 warnings and no VBB findings.
2. `dotnet test` passes, including the new tests.
3. The change follows the layout above: one slice per file, sealed types, ports in constructors.
4. Public types and members have XML documentation comments, like the code around them.
5. A schema change has a migration.

If the `factory` MCP server is configured, `verify_service` does steps 1 and 2 and returns the findings in
structured form.
