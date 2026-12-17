
- Paths follow "Layout and layers" in `AGENTS.md`: `[Service].Domain/`, `[Service].Infrastructure/`,
  `[Service].Presentation.API/Features/[Feature]/` and `[Service].Tests/`.
- **One task per unit of work, named after the service's skill for it** (in `.claude/skills/`, or follow
  `AGENTS.md` when the agent has no skills):
  - `add-feature-slice`: a new endpoint or use case, with its command or query, validator, handler and tests.
  - `add-endpoint`: a new route, verb or status code on an existing slice.
  - `add-ef-migration`: after an entity or its configuration changes (services with EF Core).
  - `fix-analyzer-findings`: when the build reports VBB findings or warnings (services with the analyzers).
- Each user story ends with `dotnet build` (0 warnings) and `dotnet test` passing.

