# Agent layer

Phase 4 lets coding agents add features to a generated service without leaving the factory's guardrails. It has
two parts, and neither is tied to one agent:

- **The `factory` MCP server** (`src/Factory.Mcp`, package `Vercuski.Factory.Mcp`): tools any MCP client can call
  to create a service, build and test it, and explain the architecture rules it breaks.
- **Agent files**, generated into a service by the templates' `--agents` option: an `AGENTS.md` constitution,
  which most agents read, and an `.mcp.json` that starts the server; with `--agents claude`, also a `CLAUDE.md` that
  imports `AGENTS.md` and Claude Code skills in `.claude/skills/`.

The guardrails themselves are unchanged: the VBB analyzers and the architecture tests. The agent layer tells the
agent about them up front and gives it the same check a person runs, in a form it can act on.

## The MCP server

| Tool | Annotations | What it does |
| --- | --- | --- |
| `list_styles` | read-only | The templates registered in the portal and the template version each is pinned to |
| `describe_style` | read-only | A style's options, allowed values and defaults |
| `new_service` | not read-only, open world | `dotnet new` from the pinned template, in an empty or new folder in the workspace |
| `verify_service` | idempotent, open world | `dotnet build --no-incremental`, then `dotnet test --no-build`; parsed into structured results |
| `explain_rule` | read-only | A VBB rule's title, description, severity, help link and code fix, from the analyzer and generator assemblies, plus how to fix it and its `.editorconfig` key |

Every tool returns structured content with an output schema, and errors the agent can act on (an unknown style,
an option value that is not allowed, a path outside the workspace, a folder that is not empty) come back as tool
errors with the allowed values in the message.

### How it reuses the CLI

The catalog, the template hive and `dotnet new` invocation moved from `Factory.Cli` into a library, `src/Factory.Core`,
that both the CLI and the server reference. The server does not shell out to the `factory` command. Both read the
registered templates from the portal when they start, so a newly registered template needs no release of either;
`FACTORY_CATALOG` can name another portal's address or a file. `verify_service` runs the .NET CLI, as a person would.

`explain_rule` loads the rule descriptors from the analyzer, code fix and generator assemblies themselves, so a
renamed or added rule shows up without editing the server. The fix advice per rule (`RuleGuidance.cs`) is the one
hand-written part; a test fails if it misses a rule or names one that does not exist.

### The workspace

The server works in one folder, the workspace: `--workspace <folder>`, else `FACTORY_WORKSPACE`, else the
current folder. Every path argument is resolved against it and refused if it leads outside, lexically (`..`,
absolute paths, a sibling folder whose name starts with the workspace's) or through a symbolic link or junction.
The tests cover each case.

### Running it

Standard output carries the protocol, so the server logs to standard error, and every child process it starts
has its output captured. Child builds run without MSBuild node reuse or the compiler server: those outlive the
build and would hold the captured output open.

```
dotnet tool exec Vercuski.Factory.Mcp -- --workspace <folder>
```

The `.mcp.json` that `--agents` generates does this with `--workspace .`, so it works from the service's folder.
The package is on [nuget.org](https://www.nuget.org/packages/Vercuski.Factory.Mcp) (1.1.0 and later).

## Agent files

`dotnet new vsca`, `dotnet new onionarch`, `dotnet new eda` and `dotnet new microservice` take `--agents`:

| Value | Generates |
| --- | --- |
| `none` (default) | Nothing: the output is the same as without the option |
| `generic` | `AGENTS.md` and `.mcp.json` |
| `claude` | The generic files, `CLAUDE.md` (`@AGENTS.md`) and `.claude/skills/` |

`AGENTS.md` holds the build, test and run commands, the projects and their layers, where each kind of change goes,
naming, testing expectations and the definition of done. It is written for the options the service was created
with: the data access and database, the Aspire projects, the shared packages, the VBB rule table only with
`--source-generators`, a deployment section only with `--ci github`, and in onion the hosts, samples and tests that
exist. The skills follow the same options:

| Skill | vsca | onion | eda | microservice |
| --- | --- | --- | --- | --- |
| `add-feature-slice` / `add-use-case` | always | always | always | always |
| `add-endpoint` | always | with the API host | no: `add-feature-slice` covers it | no: `add-use-case` covers it |
| `add-event` | no | no | always | no: see `AGENTS.md` |
| `add-ef-migration` | with EF Core | with EF Core | always | with EF Core, except on MongoDB |
| `fix-analyzer-findings` | with `--source-generators` | with `--source-generators` | with `--source-generators` | with `--source-generators` |

### One source of truth: the templates

The files live in each template's `source/` folder, next to the code they describe, and nowhere else. The factory
had a copy in `agents/`; it was removed, because the content depends on the options and only the template engine
can apply them (`<!--#if (...) -->` blocks and the service name), so a copy here would have to be a second, different
source. The checks run on generated services instead:

- The templates' `verify-template.sh` (check 10) checks every case with `--agents`: every path the files name
  exists in the output, each skill has `name` and `description` frontmatter matching its folder, `CLAUDE.md` names
  exactly the skills that exist and imports `AGENTS.md`, the VBB rules appear exactly when the analyzers are on, and
  no file has a template marker, a placeholder or a path into this repository. Both templates' CI run five
  `--agents` combinations.
- `eng/verify-templates.ps1` here adds `<style>-agents` and `<style>-agents-claude-gen-ci` cases, which also check
  that `AGENTS.md` lists exactly the VBB rules that this repository's analyzers and generators define, so a new
  rule fails here until the templates list it.

## Tests

- `tests/Factory.Mcp.Tests`: the workspace guard, option validation, the build and test output parsers, the
  rule catalog, and an end-to-end class (`Category=EndToEnd`) that starts the server over stdio
  with the MCP C# client, lists the tools, calls each one, creates a vsca service with the analyzers on, verifies
  it (build and every test), then unseals a handler and checks `verify_service` reports VBB1004 with its file and
  line. The end-to-end class needs nuget.org and takes about 40 seconds once the template pack is cached.

## Spec Kit

[GitHub Spec Kit](https://github.com/github/spec-kit) runs spec-driven development (constitution, specify, plan,
tasks, implement) as agent commands. It is language-neutral, so the factory adds a **preset per style** in
[`spec-kit/`](../spec-kit/README.md) rather than a fork: `factory-vsca`, `factory-onion` and `factory-eda`.

What Spec Kit needs and does (checked with specify-cli 1.5.1, December 2026):

- The `specify` CLI, a Python 3.11+ tool: `uv tool install specify-cli` (or pipx). It is released often (1.4.7
  to 1.5.1 in two weeks); CI pins it.
- `specify init --here --integration claude` (or `copilot`, `codex`, `cursor-agent`, `none` and many more) adds
  `.specify/` (templates, scripts, and `memory/constitution.md`) and, for Claude Code, `/speckit-*` skills in
  `.claude/skills/`. It does not touch `AGENTS.md` or `CLAUDE.md`: only its opt-in `agent-context` extension
  writes a marked block into the agent's context file.
- **Presets** change templates, commands and scripts in layers (`specify preset add --dev <folder>` or
  `--from <https url to a zip>`). A template can be replaced whole or one section at a time (`replace-section`,
  Spec Kit 1.4.3 and later), and one preset can contribute only one layer per template.
- Its scripts (bash, PowerShell or Python) compose preset sections at run time with the `python3` on the PATH and
  PyYAML. On Windows `python3` is often the Microsoft Store alias, and the PowerShell scripts then fail.

### The presets

- **Constitution** (replaced): adopts `AGENTS.md` as the service's rules instead of copying them, so `AGENTS.md`
  stays the one source of truth. Its principles name the `AGENTS.md` sections that gate a plan.
- **Plan** (Technical Context section): .NET 11, the style's dependencies and test stack, `dotnet build` with 0
  warnings and `dotnet test`, and where the style's code goes.
- **Tasks** (Path Conventions section): the style's paths, with the service's skills as the unit of work.

The rest of Spec Kit (its commands and other template sections) is untouched, so its releases flow through.

### Verification and releases

`eng/verify-spec-kit.ps1`, run by the CI job `spec-kit`, packages each preset as `factory-<style>.zip`, generates
services from the pinned templates with `--agents claude` (default options, and Dapper with the analyzers), runs
`specify init --here --integration none --script py` and installs the zip with `specify preset add --from`. It
then checks, without calling an agent:

- Spec Kit changed nothing outside `.specify/`.
- The constitution is the preset's, names `AGENTS.md` as the source of truth, names only sections the generated
  `AGENTS.md` has, copies no VBB rule and keeps the placeholders `/speckit-constitution` fills in.
- The plan and tasks templates, composed by Spec Kit's own resolver, keep Spec Kit's sections; the Technical
  Context names .NET 11 and the dotnet commands; the tasks name exactly the skills the style's services can have.

On a release tag, the job `spec-kit-release` attaches the zips, stamped with the tag's version, to the tag's
GitHub release. It only attaches to a release that already exists: if the tag has none, the job skips with a
notice in its summary, and you create the release and re-run the job. The zips then install with
`specify preset add --from https://github.com/Vercuski/SoftwareFactory/releases/download/<tag>/factory-<style>.zip`.

### In the templates

The templates do not run Spec Kit or depend on it. With `--agents claude` or `generic`, the generated `AGENTS.md`
ends with an optional "Spec-driven development" section that names the two commands for its style (vsca 3.5.3.1,
Onion 4.1.5 and eda 1.0.1.1, and later):

```
specify init --here --force --script py --integration claude    # or <agent> for --agents generic
specify preset add --from https://github.com/Vercuski/SoftwareFactory/releases/download/v1.2.0/factory-<style>.zip    # eda: v1.3.0
```

`--force` skips Spec Kit's question about a non-empty folder (it changes no existing file), and `--script py` skips
the sh/PowerShell choice on every OS. The preset URL is pinned to a release, like the pipeline's workflows.
