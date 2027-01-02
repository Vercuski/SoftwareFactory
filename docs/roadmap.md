# Roadmap

| Phase | Goal | Status |
| --- | --- | --- |
| 0. Foundations | This repository: shared SDK, CLI, template verification, CI | Done |
| 1. Harden both templates | Close the gaps below in the two template repositories | Done |
| 2. Generators and analyzers | Source generators for boilerplate, Roslyn analyzers for the architecture rules | Done |
| 3. Delivery pipeline | Reusable build, scan, package and deploy workflows for every generated service | Done |
| 4. Agent layer | AI agents that add features inside the factory's guardrails | Done |
| 5. Portal (optional) | Self-service catalog for creating and finding services | In progress |

## Phase 5: portal

An own portal in this repository rather than Backstage: one .NET app, deployed like a service, with catalog files in
Backstage's format so that moving to Backstage later stays possible ([details](portal.md)).

- [x] `catalog-info.yaml` (Backstage Component) written into every new service by `Factory.Core`, so by
  `factory new` (`--no-catalog` to skip), the MCP server's `new_service` and the portal; the templates are unchanged.
- [x] `src/Factory.Portal`: the services in a GitHub account, read from their `catalog-info.yaml`.
- [x] A scorecard per service: template version against the pin, CI on the default branch, the factory release its
  pipeline calls, `AGENTS.md`, and expired `.trivyignore` exceptions.
- [x] A create form per style, that downloads the new service as a zip.
- [x] Container image (`PublishContainer`) and `deploy/portal/docker-compose.yml`.
- [x] Sign-in with GitHub (OAuth app, allowed logins); GitHub is called as the signed-in user.
- [x] Create the GitHub repository for a new service and push it as one commit, through the GitHub API.
- [x] Scorecards for every service on the services page, when GitHub is called with a token.
- [x] **Register a template**: a package from nuget.org is checked, reported on and saved in the database; the CLI and
  the MCP server read the registered templates from the portal ([details](portal.md#register-a-template)).
- [x] **Configuration database** in SQL Server, set up on the first start: the registered templates, the values a
  template's services share, and each service's own ([details](portal.md#the-configuration-database)).
- [ ] Get those values into the services, when they are created or deployed.
- [ ] Set up a new repository's environments and secrets, so its pipeline can deploy.

## Phase 4: agent layer

- [x] `factory` MCP server (`Vercuski.Factory.Mcp`): `list_styles`, `describe_style`, `new_service`,
  `verify_service`, `explain_rule`, confined to a workspace folder ([details](agent-layer.md)).
- [x] `Factory.Core`: the catalog and template runner, shared by the CLI and the server.
- [x] Agent files: `AGENTS.md`, and for Claude Code `CLAUDE.md`, skills and `.mcp.json`, written for each style.
- [x] End-to-end test over stdio: create a vsca service, build and test it, report a broken rule.
- [x] `Vercuski.Factory.Mcp` is published to nuget.org (1.1.0).
- [x] `--agents none|generic|claude` in both templates, with content that follows the other options; the
  templates are the only source, checked there and by `eng/verify-templates.ps1` ([details](agent-layer.md#agent-files)).
- [x] Both templates are published with `--agents` (vsca 3.5.0.1, Onion 4.1.0) and pinned here; now vsca 3.6.3.1 and Onion 4.2.5 (with `Vercuski.BuildingBlocks.Data` 1.1.1 for `--shared-packages`).

- [x] Spec Kit preset per style (`spec-kit/factory-vsca`, `spec-kit/factory-onion`), checked on generated services
  by `eng/verify-spec-kit.ps1` in CI and attached to each release ([details](agent-layer.md#spec-kit)).
- [x] Generated `AGENTS.md` names the two `specify` commands with the v1.2.0 preset for its style (vsca 3.5.3.1,
  Onion 4.1.5).

## Third style: event-driven architecture

- [x] Template with the same options as vsca except `--data-access`, plus `--queue` (RabbitMQ or Azure Service Bus), pinned here as `eda`.
- [x] Spec Kit preset (`spec-kit/factory-eda`).
- [x] The generated `AGENTS.md` names the preset's `specify` commands (1.0.2, with the preset of factory `v1.3.0`).

## Fourth style: microservice

- [x] Template with a choice of API, data access, database, broker, cache, sign-in, secret store, gateway, service
  discovery, mesh and telemetry backend, each behind an interface
  ([Microservice.Template](https://github.com/Vercuski/Microservice.Template)).
- [x] Spec Kit preset (`spec-kit/factory-microservice`) and the cases in `eng/verify-templates.ps1`.
- [ ] Publish `Vercuski.Microservice.Templates` to nuget.org, pin it in `tests/Shared/sample-styles.json` and register it
  on the portal as `microservice`.
- [ ] The generated `AGENTS.md` names the preset's `specify` commands.

## Phase 3: delivery pipeline

- [x] Reusable workflows: `dotnet-ci.yml` (build, architecture tests, coverage, vulnerability audit, CodeQL),
  `container.yml` (SDK-built image, SBOM, Trivy, GHCR, provenance and SBOM attestations) and `deploy-compose.yml`
  (Docker Compose over SSH, health check, rollback) ([details](delivery-pipeline.md)).
- [x] First deployment target: Docker Compose on a self-hosted Docker host, with staging and production
  environments and required reviewers for production.
- [x] `eng/verify-deploy-compose.sh` tests the deployment and rollback against Docker; the *Pipeline self-test*
  workflow runs it and the other two workflows on `samples/Factory.Sample`.
- [x] `--ci github` in both templates: a caller workflow pinned to a factory release, a compose file with the
  database, and a README for the environments ([details](delivery-pipeline.md#in-the-templates---ci-github)).
- [x] Both templates are published with `--ci github` (vsca 3.4.0.1, Onion 4.0.1) and pinned here.
- [x] Tag the factory release `v1.0.0` that the templates' pipelines pin.

## Phase 2: generators and analyzers

- [x] `Vercuski.BuildingBlocks.Generators`: compile-time service registration and a reflection-free request
  dispatcher, both opt-in per method ([details](generators-analyzers.md)).
- [x] `Vercuski.BuildingBlocks.Analyzers`: VBB1001 to VBB1007, with code fixes for sealing and naming,
  configured in `.editorconfig`.
- [x] `samples/Factory.Sample` uses both template shapes with no hand-written registration or reflection scan.
- [x] Both packages are published (0.2.0), and both templates use them with `--source-generators true`
  (vsca 3.3.0.2 and Onion 3.3.1).

## Phase 1: known template gaps

The items ticked off here shipped in vsca 3.2.0.1 and Onion 3.2.1 or earlier.

- [x] The Onion pack shipped a stray `.sonarqube` folder into generated solutions. Version 3.0.1 has it
  (153 files); 3.0.2 and later do not. An explicit exclude in `template.json` would
  stop it coming back.
- [x] Both package and template descriptions said .NET 10, but the projects target `net11.0`.
- [x] `NetArchTest.Rules` 1.3.2 is unmaintained. Replaced by `NetArchTest.eNhancedEdition`.
- [x] No Central Package Management. Generated solutions now have `Directory.Packages.props`.
- [x] Solutions with only Dapper on SQL Server did not build, because `Microsoft.Data.SqlClient` 8.0.0 brought in a
  vulnerable `Microsoft.Bcl.Cryptography` (GHSA-jhxf-6qff-p2jg). The patched version is now pinned.
- [x] No Aspire AppHost, ServiceDefaults or OpenTelemetry. Both templates now add them with `--aspire true`.
- [x] Duplicated infrastructure code in both templates: correlation IDs, versioning, health checks,
  connection factories, database providers and the `Entity` base class. Both templates now use the
  [shared packages](building-blocks.md) with `--shared-packages true`. Making that the default and removing the
  copies is left for a later major version.

Carried over to a later phase:

- [ ] Neither template uses `Factory.Sdk` yet. Adopting it replaces most of each `Directory.Build.props`.
  `Factory.Sdk` must be published to a feed that generated services can reach first.
