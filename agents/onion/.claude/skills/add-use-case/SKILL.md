---
name: add-use-case
description: Add a use case (a command or query with its handler and tests) to this onion service. Use when asked to add a feature, operation or business action.
---

# Add a use case

Read AGENTS.md first. The reference use cases are in
`<Service>.Application/Actions/SampleEntityEFCore/` (EF Core) and `SampleEntityDapper/` (Dapper).

1. **Name it** `<Verb><Entity>` (`CreateInvoice`, `GetSingleInvoice`) and decide: a command changes state, a
   query only reads.
2. **Create** `<Service>.Application/Actions/<Entity>/Commands/<Verb><Entity>.cs` (or `Queries/`), namespace
   `<Service>.Application.Actions.<Entity>.Commands`, with:
   - `public sealed record <Verb><Entity>Request(...) : ICommandRequest<Result<T>>` (query:
     `IQueryRequest<Result<T>>`).
   - `internal sealed class <Verb><Entity>Handler(<port>) : ICommandHandler<<Verb><Entity>Request, Result<T>>`
     (query: `IQueryHandler<...>`) with `public async Task<Result<T>> Handle(<Request> request, CancellationToken
     cancellationToken)`.
3. **Pick the port** for the constructor. Commands: `ICommandDbContext`, `IBulkCommandDbContext` or an
   `I<Entity>DapperCommandRepository`. Queries: `IQueryDbContext` or an `I<Entity>DapperQueryRepository`. Never a
   DbContext class, a connection or Dapper directly: Application must not use EF Core or Dapper.
4. **Return a `Result<T>`**: `Result<T>.Success(value)` or a failure for expected outcomes such as "not found";
   exceptions are for bugs.
5. **Do not register the handler**: Application's `DependencyInjection` scans the assembly.
6. **New Dapper SQL?** Add the method to the repository interface in `Application/Abstractions/Repositories`,
   implement it in `<Service>.Persistence/Repositories`, and register a new repository in Persistence's
   `DependencyInjection`.
7. **Expose it** with a controller action (see `add-endpoint`) and a DTO in `Application/Contracts/Dtos` that
   implements `IDomainMapper<TEntity>` when the request carries an entity.
8. **Test it** in `<Service>.Tests/ApplicationTests` (copy `SampleEntityEFCoreHandlerTests`): success and each
   failure.
9. **Verify**: `dotnet build` (0 warnings, no VBB findings) and `dotnet test`, or the `factory` MCP server's
   `verify_service`. Fix findings with `fix-analyzer-findings`.
