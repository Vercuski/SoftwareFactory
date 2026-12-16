# AGENTS.md: <Service> (onion architecture)

This service was created from the Software Factory's **onion** template. These are the rules for anyone, person
or coding agent, who changes it. `<Service>` below stands for the service's name, for example `Shop.Billing`.

## Build, test, run

```
dotnet build              # 0 warnings: warnings are errors
dotnet test               # application, persistence, presentation and architecture tests
dotnet run --project <Service>.Presentation.API
```

The tests use SQLite, so they need no database server. Run `dotnet build --no-incremental` to see every analyzer
finding again.

## Layout and layers

| Project | Holds | May use |
| --- | --- | --- |
| `<Service>.Domain` | Entities (`Entities/`) | nothing else in the solution |
| `<Service>.Infrastructure` | Cross-cutting concerns: correlation, exception handling, health checks, versioning | nothing else in the solution |
| `<Service>.Application` | Use cases (`Actions/`), ports (`Abstractions/`), DTOs (`Contracts/Dtos`), pipeline behaviors (`Behaviors/`), `DependencyInjection` | Domain, Infrastructure; no EF Core or Dapper |
| `<Service>.Persistence` | DbContexts (`Contexts/`), Dapper repositories (`Repositories/`), connection factories, bulk operations, the database health check, `DependencyInjection` | Domain, Infrastructure, Application |
| `<Service>.Persistence.<Provider>` | The database provider (SQL Server, PostgreSQL or MySQL) | Persistence |
| `<Service>.Presentation.API` | Controllers (`Controllers/`), `Extensions/ResultExtensions`, `Program.cs` | everything above; controllers never use Dapper or Persistence types |
| `<Service>.Tests` | `ApplicationTests/`, `ArchitectureTests/`, `InfrastructureTests/`, `PersistenceTests/`, `PresentationTests/`, `TestSupport/` | everything |

Dependencies point inwards only: **Domain | Infrastructure > Application > Persistence > Presentation**. The
architecture tests and, when the service was created with `--source-generators true`, the VBB analyzers enforce
this at build time.

## Where a change goes

- **A new use case** is one file, `<Service>.Application/Actions/<Entity>/Commands/<Verb><Entity>.cs` (or
  `Queries/`), holding:
  - `public sealed record <Verb><Entity>Request(...) : ICommandRequest<Result<T>>` (or `IQueryRequest<Result<T>>`).
  - `internal sealed class <Verb><Entity>Handler(<port>) : ICommandHandler<<Verb><Entity>Request, Result<T>>` (or
    `IQueryHandler<...>`). A command handler takes a command port (`ICommandDbContext`, `IBulkCommandDbContext` or
    an `I...CommandRepository`); a query handler takes a query port (`IQueryDbContext` or an
    `I...QueryRepository`). It returns `Result<T>.Success(...)` or a failure, never throws for expected outcomes.

  `AddApplicationRegistration` registers every handler in the assembly: nothing to register by hand.
- **A new Dapper query or command** is a method on a repository port in `Application/Abstractions/Repositories`,
  implemented in `<Service>.Persistence/Repositories` and registered in Persistence's `DependencyInjection`.
- **A new entity** goes in `<Service>.Domain/Entities` as a `sealed` class with a `[Key]`; Persistence's DbContexts
  apply every `IEntityTypeConfiguration<T>` in the Persistence assembly, so any fluent mapping goes there.
- **Request and response bodies** are DTO records in `Application/Contracts/Dtos`; a request DTO implements
  `IDomainMapper<TEntity>` with `MapToDomain()`.
- **A new endpoint** is an action on a controller in `Controllers/`: `[Route("api/[controller]")]`,
  `[ApiController]`, a primary constructor taking `ISender`, and `result.ToActionResult(this, ...)` to turn a
  `Result<T>` into the HTTP response.
- **A schema change** needs a migration (see the `add-ef-migration` skill when present).

## Naming

- Requests end in `Request`, handlers in `Handler`, DTOs in `Dto` or `RequestDto`, controllers in `Controller`.
- Use cases are `<Verb><Entity>` (`CreateInvoice`, `GetSingleInvoice`, `GetMultipleInvoice`).
- Namespaces follow folders: `<Service>.Application.Actions.<Entity>.Commands`.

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
| VBB1002 | A layer uses a forbidden namespace, such as Dapper or EF Core in Application (`vbb_forbidden_namespaces`) |
| VBB1003 | A slice uses another slice's types (`vbb_slices_namespace`); this style has no slices, so it rarely applies |
| VBB1004 | A handler, entity or options class is not sealed (`vbb_sealed_types`) |
| VBB1005 | An endpoint or slice handler is outside `Features` (`vbb_required_namespaces`); vertical-slice types only |
| VBB1006 | A handler or validator lacks its suffix (`vbb_required_suffixes`) |
| VBB1007 | A command or query handler does not take its port (`vbb_handler_ports`) |

The generator rules (VBB0001 to VBB0103) only fire when the generators are used.

## Testing expectations

- Every new use case gets a handler test in `ApplicationTests/` (success and each failure); a new repository
  method gets a test in `PersistenceTests/`; a new controller action gets a test in `PresentationTests/`.
- Keep the architecture tests passing; do not weaken, skip or delete a test to make a change pass.
- Name tests `<Unit>_Should_<Outcome>[_When<Condition>]`.

## Definition of done

1. `dotnet build` succeeds with 0 warnings and no VBB findings.
2. `dotnet test` passes, including the new tests.
3. The change follows the layout above: use cases in `Actions/`, ports in constructors, sealed types.
4. Public types and members have XML documentation comments, like the code around them.
5. A schema change has a migration.

If the `factory` MCP server is configured, `verify_service` does steps 1 and 2 and returns the findings in
structured form.
