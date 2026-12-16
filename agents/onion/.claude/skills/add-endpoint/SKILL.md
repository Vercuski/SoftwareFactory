---
name: add-endpoint
description: Add an HTTP endpoint (a controller action) to this onion service that sends a request to a use case. Use when asked for a new route or API operation.
---

# Add an endpoint

Endpoints are controller actions in `<Service>.Presentation.API/Controllers`. `SampleController` is the reference.

1. **The use case first.** An action only sends a request; the logic lives in a handler (see `add-use-case`).
2. **Controller**: an existing one for the resource, or a new `public class <Resource>Controller(ISender sender) :
   ControllerBase` with `[Route("api/[controller]")]` and `[ApiController]`.
3. **Action**: an `[HttpGet]`, `[HttpPost]`, `[HttpPut]` or `[HttpDelete]` method with a route template and
   constrained parameters, which builds the request (from a DTO's `MapToDomain()` when there is a body), calls
   `await sender.Send(request, cancellationToken)` and returns `result.ToActionResult(this, ...)`.
4. **Keep the controller thin**: no Persistence types, no Dapper, no EF Core, no business rules. The architecture
   tests and VBB1002 reject Dapper in controllers.
5. **Bodies are DTOs** in `<Service>.Application/Contracts/Dtos` (`sealed record ...Dto`), not entities.
6. **Test it** in `<Service>.Tests/PresentationTests`: each status code the action can return.
7. **Verify** with `dotnet build` and `dotnet test`, or `verify_service`.
