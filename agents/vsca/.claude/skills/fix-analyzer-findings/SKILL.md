---
name: fix-analyzer-findings
description: Fix VBB architecture findings and other build errors or warnings in this service. Use when a build or verify_service reports VBB0001 to VBB1007, or any warning (warnings are errors here).
---

# Fix analyzer findings

1. **Get the findings.** Call the `factory` MCP server's `verify_service` (its `architectureFindings` list has the
   rule, file and line), or run `dotnet build --no-incremental` and read the `error VBB....` lines.
2. **Understand each rule.** Call `explain_rule` with its ID, or read the table in AGENTS.md. In short:
   - VBB1001: an inner layer uses an outer one. Move the code inwards or put an interface in the inner layer.
   - VBB1002: a forbidden library (EF Core, Dapper, ASP.NET Core) in a layer. Use a port instead.
   - VBB1003: one slice uses another slice's types. Copy or move the shared piece to `Common`/Domain.
   - VBB1004: add `sealed`.
   - VBB1005: move the endpoint or handler under `Features/<Feature>/`.
   - VBB1006: rename to end in `Endpoint`, `Handler` or `Validator`.
   - VBB1007: give the handler the right port in its constructor (command or query side).
   - VBB0001 to VBB0103: the source generators' attributes or handlers; fix the shape the message names.
3. **Fix the code, not the rule.** Never add `#pragma warning disable`, `[SuppressMessage]`, `NoWarn` or an
   `.editorconfig` severity change for a VBB rule, and never change `vbb_*` settings to make a finding go away.
   If a rule seems wrong for a real design need, stop and ask.
4. **Fix other warnings the same way**: the build treats warnings as errors.
5. **Verify again** until the build is clean and the tests pass.
