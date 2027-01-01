# Vercuski.Factory.Mcp

An [MCP](https://modelcontextprotocol.io) server for the Vercuski Software Factory. It lets any MCP-capable coding
agent create .NET services from the factory's architecture templates and check them against the factory's
architecture rules.

## Tools

| Tool | What it does |
| --- | --- |
| `list_styles` | The architecture styles (such as vsca, onion and eda) and the template version each is pinned to |
| `describe_style` | A style's options, allowed values and defaults |
| `new_service` | Creates a service from a style's pinned template, inside the workspace |
| `verify_service` | Rebuilds and tests a service; returns the VBB findings, other diagnostics and failed tests as structured data |
| `explain_rule` | What a VBB rule checks, why, how to fix it, and its `.editorconfig` key |

Every path is relative to the **workspace** folder and must stay inside it; links that lead out are refused.

## Use

The server speaks MCP over standard input and output. Run it without installing it:

```
dotnet tool exec Vercuski.Factory.Mcp -- --workspace <folder>
```

or install it once with `dotnet tool install --global Vercuski.Factory.Mcp` and run `factory-mcp --workspace
<folder>`. The workspace defaults to the `FACTORY_WORKSPACE` environment variable, then the current folder.

For Claude Code, VS Code, Cursor and other clients, an `.mcp.json` such as:

```json
{
  "mcpServers": {
    "factory": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["tool", "exec", "Vercuski.Factory.Mcp", "--", "--workspace", "."]
    }
  }
}
```

The styles are the templates registered in the factory's portal. The server reads them once, when it starts, from
`http://localhost:5000/templates/catalog.json`. Set `FACTORY_CATALOG` to another portal's https address with that path,
or to a file with the same JSON. When it cannot read them, `list_styles` says why; the other tools still work.

`new_service` downloads the pinned template pack from nuget.org on first use, into `~/.factory/templates` (or
`FACTORY_HOME`). It needs the .NET 11 SDK. Like `factory new`, it also writes the service's `catalog-info.yaml` for the
[portal](../../docs/portal.md).
