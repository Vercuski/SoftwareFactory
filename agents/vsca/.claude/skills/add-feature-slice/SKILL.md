---
name: add-feature-slice
description: Add a vertical slice (a new endpoint with its command or query, validator, handler and tests) to this vsca service. Use when asked to add a feature, use case, operation or API endpoint.
---

# Add a feature slice

A slice is one file under `<Service>.Presentation.API/Features/<Feature>/` that owns one operation end to end.
Read AGENTS.md first; `Features/Sample/GetSample.cs` and `PostSample.cs` are the reference slices.

1. **Name it** `<Verb><Thing>` (`GetOrder`, `PostOrder`, `CancelOrder`) and pick the feature folder (`Orders`).
   Namespace: `<Service>.Presentation.API.Features.<Feature>`.
2. **Write the file** as one `public static class <Verb><Thing>` with nested types:
   - `public sealed record Command(...)` for a write, or `Query(...)` for a read: only what the client chooses.
   - `public sealed record Response(...)`.
   - `public sealed class Validator : AbstractValidator<Command>`: reuse the entity's `const` max lengths.
   - `public sealed class Handler(<ports>) : ISliceHandler` with
     `public async Task<Results<...>> Handle(Command command, CancellationToken cancellationToken)`.
     Read through `IQueryDbContext`, write through `ICommandDbContext` (or the read and write connection
     factories in a Dapper service). Return `TypedResults.Ok/Created/NoContent` or `Problems.NotFound/Conflict`.
   - `public sealed class Endpoint : IEndpoint` whose `MapEndpoint` calls `app.MapGet/MapPost/MapPut/MapDelete`
     with a lambda that takes the request, the `Handler` and a `CancellationToken`, then
     `.WithName(nameof(<Verb><Thing>))`, `.WithTags("<Feature>")` and `.WithValidation<Command>()` when there is a
     validator.
3. **Do not register anything**: `AddSlices` and `MapSlices` find the handler and endpoint.
4. **Do not reference another slice.** Shared code goes to `Common`, the Domain or Infrastructure.
5. **New data?** Add or change the entity in `<Service>.Domain/Entities` and its configuration in
   `<Service>.Infrastructure/Persistence/Configurations`, then follow `add-ef-migration`.
6. **Test it**: a handler test in `<Service>.Tests/UnitTests` (copy `SampleSliceHandlerTests`) and an API test in
   `<Service>.Tests/IntegrationTests` through `ApiFactory`, covering success, a validation failure (400) and each
   problem result.
7. **Verify**: `dotnet build` (0 warnings, no VBB findings) and `dotnet test`, or the `factory` MCP server's
   `verify_service`. Fix findings with `fix-analyzer-findings`.
