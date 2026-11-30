## Dynamo MCP 1.0.0

First public release. Created By TayZar.

**Download:** `DynamoMCP-1.0.0-Setup.exe` below. Close Revit, run it, and follow the installer window (step by step in the README and `guide.html`).
Windows may show "Windows protected your PC" because the installer isn't code-signed: choose More info > Run anyway.

### What's in it
- MCP server inside Dynamo 2.x and 3.x (Revit 2020–2026, and Revit 2019 with Dynamo 2.0): 39 tools to read, build and edit graphs.
- "Watch it build": nodes slide in and wires draw themselves while the AI builds.
- Claude chat inside Dynamo: dark panel, streaming replies, code boxes with Copy, change summary with Undo,
  history, "use selection", Build with (Auto / Nodes only / Python), model picker. Uses your own Claude Code login.
- Rules you control (`%APPDATA%\DynamoMCP\rules.json`): node order, ask-first tools, read-only mode, guidelines.
- Built-in guidance library for the AI (general approaches for sheets, views, rooms, areas, grids, ramps, topo and more).
- Update notifications: Dynamo MCP tells you when a newer release is on GitHub.
- Security: the MCP server needs an access token (the chat panel sends it automatically),
  and "ask first" actions open an Allow / Deny window in Dynamo that the AI can't click for you.
- All-in-one setup: portable Git for Windows is included; Claude Code is installed from claude.ai if missing.

### Needs
- A paid Claude plan (Pro, Max, Team or Enterprise). The installer adds Git for Windows and Claude Code if they're missing,
  then you sign in once with your own Claude account.
