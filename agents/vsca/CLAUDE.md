# CLAUDE.md

The rules for this service are in AGENTS.md, shared with every coding agent:

@AGENTS.md

## Claude Code

- Skills in `.claude/skills/` cover the common changes: `add-feature-slice`, `add-endpoint`, `add-ef-migration` and
  `fix-analyzer-findings`.
- When the `factory` MCP server is connected (see `.mcp.json`), run its `verify_service` tool before saying a change
  is done, and use `explain_rule` for any VBB finding.
