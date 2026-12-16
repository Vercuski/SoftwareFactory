---
name: add-endpoint
description: Add or change an HTTP route in this vsca service, for example a new verb on an existing resource. Use when asked for a new route, verb or status code; for a whole new operation use add-feature-slice.
---

# Add an endpoint

In this style every route belongs to exactly one slice, so a new endpoint is almost always a new slice: follow
`add-feature-slice`. Use this skill for the routing details.

- Map routes only in a slice's `Endpoint.MapEndpoint`, never in `Program.cs`.
- One route per slice. Two verbs on the same resource are two slices (`GetOrder` and `DeleteOrder`).
- Routes are resource paths (`/Orders/{id:guid}`); put constraints on route parameters.
- Name the route `nameof(<Slice>)` and tag it with the feature, so OpenAPI groups it.
- Add `.WithValidation<Command>()` whenever the slice has a validator.
- Return typed results so OpenAPI knows every status: `Results<Ok<Response>, NotFound<ProblemDetails>>`. Errors
  are problem details from `Problems` (`Common/SliceInfrastructure.cs`); add a helper there for a new status.
- Test the route through `ApiFactory` in `IntegrationTests`, with each status it can return.
- Verify with `dotnet build` and `dotnet test`, or `verify_service`.
