# Software Factory

Creates consistent, tested .NET 11 services from architecture templates registered with it, and keeps their shared
build conventions in one place.

## Styles

A style is a template that is registered with the factory, in the portal's database. The list starts empty: add a
template on the portal's [Register a template](docs/portal.md#register-a-template) page. `factory styles` lists what is
registered, so it needs a [running portal](docs/portal.md#run-it-locally). The factory's own templates, and the keys
they are registered under, are:

| Style | Architecture | Choose it when |
| --- | --- | --- |
| `vsca` | Vertical Slice + Clean Architecture | You want a focused API where each feature lives in one file |
| `onion` | Onion Architecture with CQRS | You want strict layers, or API, Blazor and console hosts over one core |
| `eda` | Event-Driven Architecture | Your services should talk through events on RabbitMQ or Azure Service Bus |
| `microservice` | Microservice in layers | You want to choose the API, database, broker and platform, and to swap them later |

The templates are [Vertical Slice + Clean Architecture](https://www.nuget.org/packages/Vercuski.Vertical_Slice-Clean_Architecture.Templates/),
[Onion Architecture](https://www.nuget.org/packages/Vercuski.OnionArch.Templates/),
[Event-Driven Architecture](https://www.nuget.org/packages/Vercuski.EventDriven.Templates/)
and [Microservice](https://www.nuget.org/packages/Vercuski.Microservice.Templates/).
A registered template's version is pinned in the database, and only there. Registering it again moves it to a newer version.

The generated services do not use `Factory.Sdk` yet. That is part of Phase 1 in the [roadmap](docs/roadmap.md).

## Create a service

You need the .NET 11 SDK. Docker is needed only for the database tests. From this folder:

```powershell
dotnet pack Factory.slnx -c Release -o artifacts/packages
dotnet tool install --global Factory.Cli --prerelease
```

Then, from any folder:

```powershell
factory styles
factory new Orders --style vsca
factory new Billing --style onion -o ./services/Billing -- --database PostgreSql --web true
factory new Shipping --style eda -- --queue AzureServiceBus
factory new Orders --style microservice -- --api Grpc --broker Kafka
```

Options after `--` go to `dotnet new`. `factory styles` lists them.

With `--aspire true`, the solution gets a .NET Aspire AppHost, which starts the databases and the app together
with a dashboard (this needs Docker), and OpenTelemetry. It is off by default.

With `--shared-packages true`, the solution takes its correlation IDs, versioning, health check response,
database connections and `Entity` base class from the [Vercuski.BuildingBlocks.*](docs/building-blocks.md)
NuGet packages instead of a copy of that code. It is off by default, and it combines with `--aspire true`.

With `--source-generators true`, the solution registers its slices or handlers (and, in Onion, dispatches its
requests) with code written at compile time by Vercuski.BuildingBlocks.Generators instead of reflection, and
Vercuski.BuildingBlocks.Analyzers reports architecture rule violations as you type
([details](docs/generators-analyzers.md)). It is off by default, and it combines with the other two options.

A generated service's repository can call this repository's reusable workflows for CI, a scanned and attested
container image, and a Docker Compose deployment with rollback; see [Delivery pipeline](docs/delivery-pipeline.md).

Each new service gets a `catalog-info.yaml` (Backstage's format) naming its style and template version
(`--no-catalog` leaves it out). The [developer portal](docs/portal.md) lists the repositories that have one, scores
each against the factory's current pins and workflows, and creates new services from a form, as a zip or, with
GitHub sign-in, as a new repository.

## What is in here

| Path | Contents |
| --- | --- |
| `src/Factory.Sdk` | Shared build conventions as a NuGet package ([how to use it](src/Factory.Sdk/README.md)) |
| `src/Factory.Cli` | The `factory` command |
| `src/Factory.Core` | The style catalog, read from the portal, and template runner, shared by the command and the MCP server |
| `src/Factory.Mcp` | The `factory` MCP server for coding agents ([agent layer](docs/agent-layer.md)) |
| `src/Factory.Portal` | The [developer portal](docs/portal.md): service catalog, scorecards and a create form |
| `src/BuildingBlocks` | Shared `Vercuski.BuildingBlocks.*` packages for services ([why and how](docs/building-blocks.md)), including the [generators and analyzers](docs/generators-analyzers.md) |
| `.github/workflows` | Reusable [delivery workflows](docs/delivery-pipeline.md) for generated services: CI, container image, and Docker Compose deployment |
| `samples/Factory.Sample` | One app with both template shapes, wired by the generators and checked by the analyzers |
| `tests` | Tests for the command's argument parsing and catalog entry, the MCP server, the portal, the shared packages, the generators and analyzers, and the sample |
| `eng/verify-templates.ps1` | Generates, builds and tests services from each of the factory's templates, or of those in a portal's catalog, with and without Aspire and the shared packages |
| `eng/verify-analyzers.ps1` | Builds `eng/violations`, which breaks every analyzer and generator rule on purpose, and checks each one is reported |
| `deploy/portal` | A Docker Compose file for running the portal |
| `eng/verify-deploy-compose.sh` | Runs the Docker Compose deployment, including a rollback, against a local Docker daemon |
| `docs/roadmap.md` | The phases and the known template gaps |

## Work on the factory

```powershell
dotnet build Factory.slnx
dotnet test Factory.slnx
./eng/verify-templates.ps1
./eng/verify-analyzers.ps1
```

Run the verify script after changing a pinned version. It reports `DOCKER` instead of `PASS` when
database tests could not run. Package versions come from git tags such as `v0.1.0`.

## License

[MIT](LICENSE)
