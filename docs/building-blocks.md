# Shared packages

`src/BuildingBlocks` holds the infrastructure code that both templates used to carry as copies. The packages
are meant for nuget.org, so a generated solution can use them without access to this repository. What each one
contains and how to use it is in the [package README](../src/BuildingBlocks/README.md).

Nothing is published automatically. CI packs them on every run as the `building-blocks` artifact. They share
this repository's version, which comes from its git tags. Versions below 1.0 may still change the API.

## Differences from the template code

Where the two templates differed, the packages follow these choices:

| Area | Packages | vsca | Onion |
| --- | --- | --- | --- |
| Incoming correlation ID | Validated | Same | Accepts any value |
| Correlation ID on error responses | Always | Same | Not guaranteed |
| `CorrelationIdAccessor.Set` | Instance method | Same | Static method |
| Entity key | `Entity<TId>`, or `Entity` without a key | `Entity` with a `Guid` | `Entity` without a key |
| Application version | The app passes its own assembly | Reads its own assembly | Reads its own assembly |
| Connection type | `DbConnection` | `IDbConnection` from the factories | `IDbConnection` |
| Database engine per side | Can differ | One engine | Can differ |

The packages contain no EF Core code. `ConfigureEfCore` and the bulk operation support stay in the templates,
because they tie the packages to EF Core and provider versions that Dapper-only solutions don't need.

## Moving a template to the packages

Steps 1 to 3 are done: vsca 3.2.0.1 and Onion 3.2.1 use the packages (0.1.0) with `--shared-packages true`.
The factory verifies each template with the option on.

1. Add an opt-in option, for example `--shared-packages`, that is off by default. The default output stays
   the same, and both variants run in the template's CI.
2. With the option on, reference the packages and leave out the copied files and their unit tests.
3. Keep a small EF Core provider interface in the template that extends `IDatabaseProvider` with
   `ConfigureEfCore`.
4. Make it the default in a later major version, then remove the copied code.

**vsca:** `Entity` becomes `Entity<Guid>`, and `IDatabaseProvider.Name` becomes `Platform`. The health
response keeps its format, but the database check reports an engine per side.

**Onion:** callers of the static `CorrelationIdAccessor` inject it instead. Solutions that send unusual
correlation IDs get a new ID. The random `SimpleHealthCheck` sample stays in the template.
