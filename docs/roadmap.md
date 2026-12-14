# Roadmap

| Phase | Goal | Status |
| --- | --- | --- |
| 0. Foundations | This repository: shared SDK, CLI, template verification, CI | Done |
| 1. Harden both templates | Close the gaps below in the two template repositories | Next |
| 2. Generators and analyzers | Source generators for boilerplate, Roslyn analyzers for the architecture rules | |
| 3. Delivery pipeline | Reusable build, scan, package and deploy workflows for every generated service | |
| 4. Agent layer | AI agents that add features inside the factory's guardrails | |
| 5. Portal (optional) | Self-service catalog for creating and finding services | |

## Phase 1: known template gaps

- [x] The Onion pack shipped a stray `.sonarqube` folder into generated solutions. Version 3.0.1 has it
  (153 files); 3.0.2, the version pinned here, does not. An explicit exclude in `template.json` would
  stop it coming back.
- [ ] Both package and template descriptions say .NET 10, but the projects target `net11.0`.
- [ ] `NetArchTest.Rules` 1.3.2 is unmaintained. Move to `NetArchTest.eNhancedEdition` or ArchUnitNET.
- [ ] No Central Package Management.
- [ ] No Aspire AppHost, ServiceDefaults or OpenTelemetry.
- [ ] Duplicated infrastructure code in both templates: correlation IDs, versioning, health checks,
  connection factories, database providers and the `Entity` base class. Move it to shared packages.
- [ ] Neither template uses `Factory.Sdk` yet. Adopting it replaces most of each `Directory.Build.props`.
  `Factory.Sdk` must be published to a feed that generated services can reach first.
