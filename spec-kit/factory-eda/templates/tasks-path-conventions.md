
- Paths follow "Layout and layers" in `AGENTS.md`: `[Service].Contracts/[Feature]/`, `[Service].Domain/`,
  `[Service].Infrastructure/`, `[Service].Api/Features/[Feature]/` and `[Service].Tests/`.
- **One task per unit of work, named after the service's skill for it** (in `.claude/skills/`, or follow
  `AGENTS.md` when the agent has no skills):
  - `add-feature-slice`: a use case started by an HTTP request, with its validator, handler, endpoint and tests.
  - `add-event`: a new or changed event, the slice that publishes it, and the slice that handles it, with their tests.
  - `add-ef-migration`: after an entity or its configuration changes.
  - `fix-analyzer-findings`: when the build reports VBB findings or warnings (services with the analyzers).
- Each user story ends with `dotnet build` (0 warnings) and `dotnet test` passing.

