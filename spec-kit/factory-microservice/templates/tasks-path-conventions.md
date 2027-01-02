
- Paths follow "Layout and layers" in `AGENTS.md`: `[Service].Contracts/[Area]/`, `[Service].Domain/[Area]/`,
  `[Service].Application/[Area]/`, `[Service].Infrastructure/`, `[Service].Api/` (services with an API) and
  `[Service].Tests/`.
- **One task per unit of work, named after the service's skill for it** (in `.claude/skills/`, or follow
  `AGENTS.md` when the agent has no skills):
  - `add-use-case`: a new command or query, with how it is called and its tests.
  - `add-ef-migration`: after an entity or its mapping changes (services with EF Core on a SQL database).
  - `fix-analyzer-findings`: when the build reports VBB findings or warnings (services with the analyzers).
- An integration event, a call to another service or a swapped provider is a task of its own: "Where a change goes" and
  "Interfaces and their providers" in `AGENTS.md` say how.
- Each user story ends with `dotnet build` (0 warnings) and `dotnet test` passing.

