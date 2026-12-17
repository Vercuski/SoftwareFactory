
- Paths follow "Layout and layers" in `AGENTS.md`: `[Service].Domain/`, `[Service].Application/Actions/[Entity]/`,
  `[Service].Persistence/`, the hosts (`[Service].Presentation.API/` and the others the service has) and
  `[Service].Tests/`.
- **One task per unit of work, named after the service's skill for it** (in `.claude/skills/`, or follow
  `AGENTS.md` when the agent has no skills):
  - `add-use-case`: a new command or query with its handler and tests.
  - `add-endpoint`: a controller action that sends a request to a use case (services with the API).
  - `add-ef-migration`: after an entity or its mapping changes (services with EF Core).
  - `fix-analyzer-findings`: when the build reports VBB findings or warnings (services with the analyzers).
- Each user story ends with `dotnet build` (0 warnings) and `dotnet test` passing.

