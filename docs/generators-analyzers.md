# Generators and analyzers

Two packages move work from run time and test time to compile time:

| Package | What it does |
| --- | --- |
| `Vercuski.BuildingBlocks.Generators` | Writes the service registrations and the request dispatcher that the templates build with reflection at startup |
| `Vercuski.BuildingBlocks.Analyzers` | Reports architecture rule violations as the code is typed, instead of when the architecture tests run |

Both are Roslyn components (`netstandard2.0`, packed under `analyzers/dotnet/cs`), so they add no run-time
dependency. They work with the .NET 9.0.300 SDK and later (Roslyn 4.14). `samples/Factory.Sample` uses both in
one app, with both template shapes and no hand-written wiring. Both templates use them with
`--source-generators true` (see [In the templates](#in-the-templates)).

## What the templates wire by hand or by reflection without the option

| Template | Where | How | Replaced by |
| --- | --- | --- | --- |
| vsca | `SliceInfrastructure.AddSlices` | Scans `assembly.DefinedTypes` at startup for `ISliceHandler` and `IEndpoint`, then FluentValidation's `AddValidatorsFromAssembly` scans again | `[RegisterImplementations]` |
| vsca | `SliceInfrastructure.MapSlices` | Resolves the `IEndpoint` registrations and calls each one | Unchanged: with generated registrations it no longer depends on a scan |
| Onion | `Application/DependencyInjection.AddRequestHandlers` | Scans `GetTypes()` for `IRequestHandler<,>` | `[RegisterImplementations]` |
| Onion | `Sender.Send` | `MakeGenericType`, `GetRequiredService(Type)` and a `dynamic` call to `Handle`, for every request | `[GenerateDispatch]` |
| Onion | `Persistence/DependencyInjection` options | `Activator.CreateInstance` to read each options type's section name | Not yet: a few lines per options type, so little to gain |

The architecture tests in both templates (NetArchTest, plus Onion's custom Mono.Cecil rules) are what the
analyzers mirror.

## Generators

Each generator does nothing until a partial method opts in with its attribute, so adding the package to a
project changes nothing by itself. The attributes are generated into the project as `internal` types, so there
is no attribute assembly to reference.

### Service registration

```csharp
public static partial class SliceInfrastructure
{
    [RegisterImplementations(typeof(ISliceHandler), AsSelf = true)]
    [RegisterImplementations(typeof(IEndpoint), Lifetime = RegistrationLifetime.Singleton)]
    [RegisterImplementations(typeof(IValidator<>))]
    public static partial IServiceCollection AddSlices(this IServiceCollection services);
}
```

The method gets one `TryAdd` (with `AsSelf`) or `TryAddEnumerable` line for every concrete, non-generic class in
the assembly that implements the type, or a closed form of it for an open generic. The default lifetime is
`Scoped`. Calling the method twice adds nothing twice. Open generic classes, such as a pipeline behavior
registered for every request, are still registered by hand, as `services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>))`.

### Request dispatch

```csharp
internal sealed partial class Sender(IServiceProvider services) : ISender
{
    public Task<TResponse> Send<TResponse>(IAppRequest<TResponse> request, CancellationToken cancellationToken = default) =>
        Dispatch(services, request, cancellationToken);

    [GenerateDispatch(typeof(IRequestHandler<,>), BehaviorType = typeof(IPipelineBehavior<,>))]
    private static partial Task<TResponse> Dispatch<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken);
}
```

The generator finds every class that implements the handler interface and writes a type test for each request,
which resolves the closed handler and behaviors and builds the pipeline (the behavior registered first runs
outermost, as in Onion's `Sender`). Nothing is looked up by reflection, so it works with trimming and native AOT,
and the IDE can follow a request to its handler. The interfaces stay the application's own; the generator only
needs their shape:

- the request interface: one type parameter, the response;
- the handler: two type parameters and `Task<TResponse> Handle(TRequest, CancellationToken)`;
- the behavior: two type parameters and `Task<TResponse> Handle(TRequest, Func<Task<TResponse>>, CancellationToken)`.

A request type that no route matches, such as one declared in another assembly, throws
`InvalidOperationException` naming the type.

### Generator diagnostics

<a id="vbb0001"></a>
#### VBB0001: Invalid registration method (error)

The `[RegisterImplementations]` method must be a `static partial` method without a body, in a non-generic
type, that takes one `IServiceCollection` and returns it or `void`.

<a id="vbb0101"></a>
#### VBB0101: Invalid dispatch method (error)

The `[GenerateDispatch]` method must be a partial method without a body with the shape above, and the handler
and behavior types must have the `Handle` methods described.

<a id="vbb0102"></a>
#### VBB0102: Request has no handler (warning)

A concrete request type in the assembly has no handler, so sending it throws at run time.

<a id="vbb0103"></a>
#### VBB0103: Request has more than one handler (error)

Two classes handle the same request and response. Reported on each of them.

## Analyzers

| ID | Title | Default | Code fix |
| --- | --- | --- | --- |
| [VBB1001](#vbb1001) | Layer depends on an outer layer | Off until `vbb_layers` is set | |
| [VBB1002](#vbb1002) | Layer uses a forbidden namespace | Off until `vbb_forbidden_namespaces` is set | |
| [VBB1003](#vbb1003) | Slice references another slice | On, slices under `Features` | |
| [VBB1004](#vbb1004) | Type must be sealed | On | Seal the type |
| [VBB1005](#vbb1005) | Type is outside its required namespace | On | |
| [VBB1006](#vbb1006) | Type name lacks its required suffix | On | Rename the type and its references |
| [VBB1007](#vbb1007) | Handler does not depend on a port | On | |

All are warnings, so a project with `TreatWarningsAsErrors` (as the templates and the factory use) fails the
build on them. Change a severity the usual way, for example `dotnet_diagnostic.VBB1003.severity = none`.

### Configuration

The rules read `.editorconfig` (or a global AnalyzerConfig), so different folders can have different rules.
Types are matched by simple name without generic arity (`IRequestHandler` matches
`IRequestHandler<TRequest, TResponse>`), and layers and namespaces by whole namespace segments (`Domain` matches
`Shop.Domain.Entities` but not `Shop.DomainEvents`). Map entries are separated by `,`, a key from its values by
`:`, and alternatives by `|`; `.editorconfig` treats `;` and `#` as the start of a comment. Set a key to nothing
to switch its rule off.

| Key | Default | Meaning |
| --- | --- | --- |
| `vbb_layers` | (none) | Layers from the inside out, `>` between ranks and `\|` between peers. A layer may use only the ranks before it. |
| `vbb_forbidden_namespaces` | (none) | Namespaces each layer must not use |
| `vbb_slices_namespace` | `Features` | The namespace whose child namespaces are slices |
| `vbb_sealed_types` | `IEndpoint, ISliceHandler, IRequestHandler, Entity, IBaseOptionsConfig` | Types whose concrete implementations must be sealed |
| `vbb_required_namespaces` | `IEndpoint: Features, ISliceHandler: Features` | The namespace each type's implementations must be in |
| `vbb_required_suffixes` | `IEndpoint: Endpoint, ISliceHandler: Handler, IRequestHandler: Handler, AbstractValidator: Validator` | The name suffix of each type's implementations |
| `vbb_handler_ports` | `ICommandHandler: ICommandDbContext \| IBulkCommandDbContext \| *CommandRepository, IQueryHandler: IQueryDbContext \| *QueryRepository` | The ports, with `*` as a wildcard, that a handler must take in a constructor |

The defaults match both templates' shapes. The layers differ between them, so each template sets its own in the
`.editorconfig` it ships with `--source-generators true`:

```ini
# Vertical Slice + Clean Architecture
[*.cs]
vbb_layers = Domain > Infrastructure > Presentation
vbb_forbidden_namespaces = Domain: Microsoft.EntityFrameworkCore | Dapper | Microsoft.AspNetCore

# Onion: Domain and Infrastructure are independent peers at the centre.
[*.cs]
vbb_layers = Domain | Infrastructure > Application > Persistence > Presentation
vbb_forbidden_namespaces = Application: Dapper | Microsoft.EntityFrameworkCore, Presentation.Controllers: Dapper
```

<a id="vbb1001"></a>
### VBB1001: Layer depends on an outer layer

A type uses a type from a layer listed after its own in `vbb_layers`, or from a peer in the same rank. Reported
at each use: a type name, a constructor call, or a member (an extension method reports the class that declares
it). Layers come from namespaces, so this also works across projects. Mirrors the "must not depend on" tests in
both templates.

<a id="vbb1002"></a>
### VBB1002: Layer uses a forbidden namespace

A type in a layer uses a namespace from its `vbb_forbidden_namespaces` list, such as Dapper or EF Core in the
Application layer. Mirrors the tests that keep data access and web types out of inner layers.

<a id="vbb1003"></a>
### VBB1003: Slice references another slice

A type in `<…>.Features.Orders` uses a type in `<…>.Features.Catalog`. Shared code belongs outside `Features`.
Mirrors vsca's feature isolation test.

<a id="vbb1004"></a>
### VBB1004: Type must be sealed

A concrete class that implements one of `vbb_sealed_types` is not sealed. The code fix adds `sealed` in the
usual modifier order. Mirrors the sealed handler, endpoint, entity and options tests.

<a id="vbb1005"></a>
### VBB1005: Type is outside its required namespace

For example an `IEndpoint` outside `Features`. Mirrors vsca's "endpoints reside in Features" test.

<a id="vbb1006"></a>
### VBB1006: Type name lacks its required suffix

For example a handler named `CreateOrder`. The code fix renames the type and every reference to it.

<a id="vbb1007"></a>
### VBB1007: Handler does not depend on a port

A command or query handler takes none of its ports in a constructor, so it must be reaching data some other
way. Mirrors Onion's custom `CommandHandlerMustDependOnCommandPort` and `QueryHandlerMustDependOnQueryPort`
rules. A query handler that takes a command port is reported too, which keeps the CQRS sides apart.

## Checks in this repository

- `tests/Vercuski.BuildingBlocks.Roslyn.Tests`: every rule and code fix with `Microsoft.CodeAnalysis.Testing`;
  generator output against reviewed snapshots in `Snapshots/` (a mismatch writes a `.received.cs` file to review;
  set `VBB_ACCEPT_SNAPSHOTS=1` to accept all); and incrementality: an edit that cannot change the output leaves
  the output step cached, and adding a handler changes it.
- `tests/Factory.Sample.Tests`: runs `samples/Factory.Sample` on a test server and sends requests through the
  generated registrations and dispatcher.
- `eng/verify-analyzers.ps1`: builds `eng/violations`, which breaks every rule on purpose in both shapes, from
  the command line, and checks that each diagnostic appears on the marked line and nowhere else.

## In the templates

Both templates adopt the packages behind an opt-in option, `--source-generators true` (off by default; vsca
3.3.0.2 and Onion 3.3.1), which combines with `--aspire` and `--shared-packages`:

- **vsca:** the API, Domain and Infrastructure reference the analyzers, and the API the generators.
  `SliceRegistration` is `partial`, and `AddSlices()` comes from three `[RegisterImplementations]` attributes, so it
  no longer takes an assembly. `MapSlices` is unchanged.
- **Onion:** every project except the tests references the analyzers, and Application the generators. `Sender`
  is `partial` and dispatches through a `[GenerateDispatch]` method, and `AddRequestHandlers()` is a
  `[RegisterImplementations]` method. The `LoggingBehavior<,>` registration is unchanged. With the option on,
  `Send(null)` throws `ArgumentNullException`.
- Each ships its `.editorconfig` block from above, only with the option on.
- The architecture tests stay in both, Onion's custom Cecil rules included: they also check compiled dependencies
  that the analyzers do not see, such as a project or package reference that no code uses yet.
- With the option off, the generated output is identical to the previous version's. Each template's
  `verify-template.sh` plants one violation of each rule in a generated solution and requires every diagnostic,
  and this repository's `eng/verify-templates.ps1` builds and tests each style with the option on, alone and
  with `--aspire` and `--shared-packages`.
