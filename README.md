# Dynamo MCP for Dynamo 2.x – 3.x (Revit 2019 – 2026)

**Created By TayZar**

A Dynamo view extension that runs a local [Model Context Protocol](https://modelcontextprotocol.io) server inside Dynamo,
so an AI client (Claude Desktop, Claude Code, Cursor, VS Code…) can read and edit the graph that's open on your screen.

Revit 2027.3 / Dynamo 4.2 ship Autodesk's own Dynamo MCP. This project brings the same kind of tools to older
versions. It is independent original code, built only on Dynamo's public, open-source API.

> **Status: 1.0.0.** Tested live in Revit 2025 (Dynamo 3.3) and Revit 2020 (Dynamo 2.x), including the Claude chat panel.

## Download

Get the latest **`DynamoMCP-<version>-Setup.exe`** from the [Releases page](https://github.com/Neo007-Black/DynamoMCP/releases/latest).
Close Revit, run it, and follow `guide.html` (also attached to each release).

Dynamo MCP checks this page once a day and tells you (in the Dynamo MCP menu and the chat panel) when a newer
version is out. Turn it off with "Notify me about updates", or `"check_updates": false` in `rules.json`.

## Claude chat inside Dynamo

Dynamo MCP → **Open Claude chat...** opens a chat panel that drives the graph through these tools. It starts your
own [Claude Code](https://claude.com/claude-code) in the background, signed in with your own Claude account
(see `Claude-Code-Login-Guide.md`); the panel never sees or stores the login.

## What the AI can do (39 tools)

| Area | Tools |
|---|---|
| Read | `get_status`, `get_graph`, `get_node`, `get_selection`, `get_node_values`, `get_log`, `screenshot` |
| Library | `search_nodes` (includes packages and Revit nodes), `get_node_info`, `search_packages`, `install_package` |
| Rules and your library | `get_rules`, `knowledge_search`, `knowledge_get_script`, `knowledge_node_usage`, `knowledge_summary` |
| Add | `add_node`, `add_code_block`, `add_python_node`, `build_graph` (many nodes + wires in one call), `add_note` |
| Edit | `set_node_value`, `set_code`, `set_input_count`, `set_lacing`, `rename_node`, `move_node`, `connect`, `disconnect`, `delete_nodes`, `create_group`, `select_nodes` |
| Run | `run_graph` (waits, returns errors, warnings and output values), `set_run_mode` |
| File / history | `new_workspace`, `open_workspace`, `save_workspace`, `undo`, `redo` |

Edits go through Dynamo's own commands, so they appear on the undo stack like mouse edits.

## Which build for which Revit

| Revit | Dynamo (typical) | Build |
|---|---|---|
| 2019 | 2.0 (Revit 2019.0 may only have 1.3, which is **not supported**: install Dynamo 2.0 for Revit 2019) | `Dynamo2` (.NET Framework 4.8) |
| 2020 | 2.1 – 2.5 | `Dynamo2` |
| 2021 | 2.6 – 2.10 | `Dynamo2` |
| 2022 | 2.12 – 2.13 | `Dynamo2` |
| 2023 | 2.16 – 2.17 | `Dynamo2` |
| 2024 | 2.18 – 2.19 | `Dynamo2` |
| 2025 | 3.0 – 3.3 | `Dynamo3` (.NET 8) |
| 2026 | 3.4 + | `Dynamo3` |

Your exact version is in Dynamo → Help → About. `install.ps1` picks the right build automatically.

## Share it (no build needed for others)

```powershell
.\make-release.ps1
```

Creates `release\DynamoMCP-<version>-Setup.exe` (one file) and `release\DynamoMCP-<version>-win.zip` (unzip, double-click
`Setup.cmd`). Both install into every Dynamo 2.x/3.x on the user's PC, can connect Claude Desktop, and can set a scripts
folder. Give people `guide.html` (it's also inside both).
Every `.dyn` under `knowledge\` ships as the AI's example library: the setup copies it to
`%LOCALAPPDATA%\DynamoMCP\knowledge` and adds it to `knowledge_folders`. The .exe isn't code-signed, so SmartScreen asks once
("More info" > "Run anyway").

## Build

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download) on Windows (Visual Studio 2022 has it).

```powershell
.\build.ps1
```

This restores Dynamo's reference packages from NuGet, builds both targets and creates `dist\Dynamo2\DynamoMCP` and
`dist\Dynamo3\DynamoMCP`. Pushing the repo to GitHub runs the same build in Actions (`.github/workflows/build.yml`)
and uploads a ready-to-install zip.

## Install

Close Revit, then:

```powershell
.\install.ps1            # all Dynamo 2.x / 3.x versions found for your user
.\install.ps1 -Only 2.19 # just one
.\install.ps1 -Uninstall
```

It copies the package to `%APPDATA%\Dynamo\Dynamo Revit\<version>\packages\DynamoMCP` (and Dynamo Sandbox's
`Dynamo Core` folder). Start Revit, open Dynamo, and a **Dynamo MCP** menu shows the address it is listening on.

Default address: `http://localhost:3963/mcp`. If that port is busy (another Revit version open) it takes 3964, 3965…
Set the `DYNAMO_MCP_PORT` environment variable to pin a port. It listens on localhost only, needs no admin rights,
and refuses requests from web pages on other origins.

## Connect an AI client

Dynamo must be open first.

**Claude Code**
```bash
claude mcp add --transport http dynamo http://localhost:3963/mcp
```

**Claude Desktop**: run `.\connect-claude-desktop.ps1` (keeps your other settings, makes a backup), then restart Claude Desktop. Or edit `%APPDATA%\Claude\claude_desktop_config.json` yourself (needs Node.js for the `mcp-remote` bridge):
```json
{
  "mcpServers": {
    "dynamo": { "command": "npx", "args": ["-y", "mcp-remote", "http://localhost:3963/mcp"] }
  }
}
```

**Cursor** (`.cursor/mcp.json`)
```json
{ "mcpServers": { "dynamo": { "url": "http://localhost:3963/mcp" } } }
```

**VS Code** (`.vscode/mcp.json`)
```json
{ "servers": { "dynamo": { "type": "http", "url": "http://localhost:3963/mcp" } } }
```

Then ask, for example: *"Make a grid of 5×5 points spaced 1000 apart and put a circle of radius 200 at each."*

## Rules

Your rules live in `%APPDATA%\DynamoMCP\rules.json` (created on first run; **Dynamo MCP → Edit rules…** opens it).
Saved changes apply to the next AI request, with no restart.

* `guidelines`: how the AI should build graphs. They are sent to every AI client when it connects, and repeated by
  `get_status` and `get_rules`. The defaults start with the node order:
  1. Dynamo's original (built-in) nodes first (search results list them first and mark each node's source).
  2. If none fits, a suitable package (`search_packages`, `install_package`).
  3. If neither fits, a Python Script node.
* `ask_first_tools`: tools that refuse until the AI has asked you and calls again with `confirm: true`
  (default: `run_graph`, `install_package`, `delete_nodes`, `new_workspace`, `open_workspace`, `save_workspace`).
* `disabled_tools`: tools that are never offered.
* `read_only`: `true` means the AI can look but not change anything.
* `animate` (default `true`) and `animation_speed` (`slow`, `normal`, `fast`): "watch it build" mode. Nodes appear one at
  a time, the canvas glides to each new node, nodes glow while being wired, and the view zooms out to the result at the
  end. Toggle it in Dynamo under **Dynamo MCP → Animate while building**. Turn it off for the fastest builds.

## How it works

```
AI client ──HTTP (JSON-RPC, MCP)──> HttpListener in Dynamo ──Dispatcher──> Dynamo UI thread
                                                                          └─ DynamoModel commands
```

* `Extension.cs` – the view extension; starts and stops the server.
* `McpServer.cs` – MCP over Streamable HTTP (JSON responses), localhost only, one tool call at a time.
* `Dyn.cs` – everything that touches Dynamo. Commands are built by name with late binding, because their
  constructors differ between Dynamo 2.0 and 3.x; version-specific properties are read the same way.
* `Tools.cs` – the tools.
* `Json.cs` – a small JSON reader/writer, so the extension doesn't depend on whichever Newtonsoft version the
  host loaded.

## Testing checklist (first run)

1. Dynamo console shows `Dynamo MCP 1.0.0 is listening on http://localhost:3963/mcp`.
2. Browser: `http://localhost:3963/` answers "Dynamo MCP … is running".
3. `get_status`, `search_nodes "point by coordinates"`.
4. `build_graph` with a Number → Point.ByCoordinates; `run_graph`; `get_node_values`.
5. `add_code_block "a = 1..10;"`, `add_python_node` with `OUT = IN[0]`, `set_lacing`, `create_group`, `undo`.
6. `screenshot`, `save_workspace` to a temp path, `open_workspace` it back.

Repeat 3–5 on the oldest (2019/2020) and newest (2026) Revit you have; those are the likeliest to differ.

## Known limits

* Revit-only selection nodes (Select Model Element…) can be added but the picking itself needs the person.
* Custom node (.dyf) editing: tools act on whichever workspace tab is active.
* Dynamo 2.0's API is the oldest; a few tools (moving nodes, coloured groups, Python engine choice) may report that
  the version doesn't support them.

## License

MIT
