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
| `list_styles` | read-only | The styles in `templates.json` and the template version each is pinned to |
| `describe_style` | read-only | A style's options, allowed values and defaults |
| `new_service` | not read-only, open world | `dotnet new` from the pinned template, in an empty or new folder in the workspace |
| `verify_service` | idempotent, open world | `dotnet build --no-incremental`, then `dotnet test --no-build`; parsed into structured results |
| `explain_rule` | read-only | A VBB rule's title, description, severity, help link and code fix, from the analyzer and generator assemblies, plus how to fix it and its `.editorconfig` key |

Every tool returns structured content with an output schema, and errors the agent can act on (an unknown style,
an option value that is not allowed, a path outside the workspace, a folder that is not empty) come back as tool
errors with the allowed values in the message.

### How it reuses the CLI

The catalog (`templates.json`), the template hive and `dotnet new` invocation moved from `Factory.Cli` into a
library, `src/Factory.Core`, that both the CLI and the server reference. The server does not shell out to the
`factory` command. `verify_service` runs the .NET CLI, as a person would.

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

`dotnet new vsca` and `dotnet new onionarch` take `--agents`:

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

| Skill | vsca | onion |
| --- | --- | --- |
| `add-feature-slice` / `add-use-case` | always | always |
| `add-endpoint` | always | with the API host |
| `add-ef-migration` | with EF Core | with EF Core |
| `fix-analyzer-findings` | with `--source-generators` | with `--source-generators` |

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

**Deferred:** Phase 4 shipped without it; the plan below is kept for later.

[GitHub Spec Kit](https://github.com/github/spec-kit) runs spec-driven development (constitution, specify, plan,
tasks, implement) as agent commands. It is language-neutral: nothing in it is specific to .NET, and nothing stops
it working with a .NET service.

What it needs and does (from its README and docs, December 2026):

- The `specify` CLI, a Python 3.11+ tool installed with `uv tool install specify-cli` (or pipx).
- `specify init --here --integration claude` (or `copilot`, `codex`, `cursor-agent`, `none` and many more) adds
  `.specify/` (templates, scripts, and `memory/constitution.md`) and the agent's `/speckit-*` commands or skills.
  `--script ps` uses PowerShell 7 scripts, the default on Windows; `--script sh` and `py` exist too.
- **Presets** change its templates, commands and scripts in layers (`specify preset add --dev ./preset` or
  `--from <archive-url>`), and **extensions** add commands. An organization can host its own catalog.

### Integration plan (not built)

1. **A factory preset** (`spec-kit/factory-<style>/`), not a fork: a constitution template built from the same
   facts as `AGENTS.md` (layers, VBB rules, definition of done), and a plan template whose "technical context" is
   filled in for .NET 11, the style's projects and `dotnet build`/`dotnet test`. The preset's tasks template
   names the skills (`add-feature-slice`, `add-use-case`) as the unit of work.
2. **Point the constitution at `AGENTS.md`** rather than copying it, so there is one source of truth. The
   agent file checks grow to cover the preset's constitution.
3. **`--agents speckit`** (later): the templates run nothing at generation time; the README explains
   `specify init --here --integration <agent>` and `specify preset add --from <factory release asset>`.
4. **Verification**: a CI job that runs `specify init --integration none` and the preset on a generated service
   and checks the files, without calling an agent.

Open questions for that work: Spec Kit's release cadence (the docs did not show the latest version), whether its
Claude Code integration writes to `CLAUDE.md` (its pages did not say), and whether a Python prerequisite is
acceptable for .NET teams.
