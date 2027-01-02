# [PROJECT_NAME] Constitution

This constitution adopts the service's `AGENTS.md` as its rules. `AGENTS.md` is the single source of truth: it
was generated with the service from the Software Factory's microservice template and is kept up to date with the code.
Do not copy its rules into this file. When the two disagree, `AGENTS.md` wins and this file is amended.

## Core Principles

### I. AGENTS.md governs

Every specification, plan, task list and change follows `AGENTS.md`. Read it before planning. Its sections are
the gates for the plan's Constitution Check: "Layout and layers", "Interfaces and their providers", "Where a
change goes", "Testing expectations" and "Definition of done".

### II. Layers point inwards

The layers and what each project may use are those in "Layout and layers" of `AGENTS.md`. The architecture tests
enforce them; a plan that needs a new project or a new dependency between projects records it under Complexity
Tracking.

### III. Providers stay behind interfaces

Use cases and domain code depend on interfaces, never on a database, broker, cache or client library. What is behind
each one is in "Interfaces and their providers" of `AGENTS.md`. A plan that adds or swaps a provider names the interface
and shows that no use case changes; if one has to, the interface is fixed first.

### IV. Other services are reached through contracts

Other services hear about a change through an integration event and are called through an interface of this service's
own, as "Where a change goes" in `AGENTS.md` describes. A plan names every event, endpoint and call it adds or changes, and how
existing callers and subscribers keep working.

### V. Tests come with the change (NON-NEGOTIABLE)

Every use case and endpoint gets the tests that "Testing expectations" in `AGENTS.md` lists. No test is weakened, skipped or
deleted to make a change pass.

### VI. Done means the build and tests pass

A task is done when it meets "Definition of done" in `AGENTS.md`: `dotnet build` with 0 warnings (warnings are
errors) and `dotnet test` passing.

## Additional Constraints

[SECTION_2_CONTENT]
<!-- Example: constraints this service adds on top of AGENTS.md, such as performance or compliance requirements.
     Write N/A when it adds none. -->

## Governance

`AGENTS.md` is amended first, in the same change as the code it describes; this constitution then follows. A plan
or review that finds a conflict between them fixes `AGENTS.md` or the code, not this file alone.

**Version**: [CONSTITUTION_VERSION] | **Ratified**: [RATIFICATION_DATE] | **Last Amended**: [LAST_AMENDED_DATE]
