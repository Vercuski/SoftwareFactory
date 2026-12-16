# Agent layer

Phase 4 lets coding agents add features to a generated service without leaving the factory's guardrails. It has
two parts, and neither is tied to one agent:

- **The `factory` MCP server** (`src/Factory.Mcp`, package `Vercuski.Factory.Mcp`): tools any MCP client can call
  to create a service, build and test it, and explain the architecture rules it breaks.
- **Agent files** (`agents/<style>/`): an `AGENTS.md` constitution per style, which most agents read, plus extras
  for Claude Code: a `CLAUDE.md` that imports `AGENTS.md`, skills in `.claude/skills/`, and an `.mcp.json` that
  starts the server.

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

The `.mcp.json` in `agents/<style>/` does this with `--workspace .`, so it works from the service's folder.

## Agent files

| File | For | What it holds |
| --- | --- | --- |
| `AGENTS.md` | any agent (Codex, Copilot, Cursor, Claude Code, ...) | Build and test commands, the projects and their layers, where each kind of change goes, naming, the VBB rules, testing expectations and the definition of done |
| `CLAUDE.md` | Claude Code | Imports `AGENTS.md` (`@AGENTS.md`) and points at the skills and the MCP tools |
| `.claude/skills/*/SKILL.md` | Claude Code | vsca: `add-feature-slice`, `add-endpoint`, `add-ef-migration`, `fix-analyzer-findings`; onion: `add-use-case`, `add-endpoint`, `add-ef-migration`, `fix-analyzer-findings` |
| `.mcp.json` | Claude Code, VS Code, Cursor and other MCP clients | Starts the `factory` server on the service folder |

They are written for a generated service, with `<Service>` for its name, and assume nothing about this
repository, because the next step copies them into the templates behind an `--agents` option.

`AgentFilesTests` keeps them honest: each `AGENTS.md` names exactly the VBB rules the analyzers and generators
report, uses the layer order the template's `.editorconfig` sets, every skill has `name` and `description`
frontmatter matching its folder, `CLAUDE.md` names only skills that exist, and no file refers to this repository.

## Tests

- `tests/Factory.Mcp.Tests`: the workspace guard, option validation, the build and test output parsers, the
  rule catalog, the agent files, and an end-to-end class (`Category=EndToEnd`) that starts the server over stdio
  with the MCP C# client, lists the tools, calls each one, creates a vsca service with the analyzers on, verifies
  it (build and every test), then unseals a handler and checks `verify_service` reports VBB1004 with its file and
  line. The end-to-end class needs nuget.org and takes about 40 seconds once the template pack is cached.

## Spec Kit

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

1. **A factory preset** (`spec-kit/factory-<style>/`), not a fork: a constitution template generated from the same
   facts as `AGENTS.md` (layers, VBB rules, definition of done), and a plan template whose "technical context" is
   filled in for .NET 11, the style's projects and `dotnet build`/`dotnet test`. The preset's tasks template
   names the skills (`add-feature-slice`, `add-use-case`) as the unit of work.
2. **Point the constitution at `AGENTS.md`** rather than copying it, so there is one source of truth. The
   consistency test grows to cover the preset's constitution.
3. **`--agents speckit`** (later): the templates run nothing at generation time; the README explains
   `specify init --here --integration <agent>` and `specify preset add --from <factory release asset>`.
4. **Verification**: a CI job that runs `specify init --integration none` and the preset on a generated service
   and checks the files, without calling an agent.

Open questions for that work: Spec Kit's release cadence (the docs did not show the latest version), whether its
Claude Code integration writes to `CLAUDE.md` (its pages did not say), and whether a Python prerequisite is
acceptable for .NET teams.
