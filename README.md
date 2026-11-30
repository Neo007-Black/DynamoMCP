# Dynamo MCP for Dynamo 2.x – 3.x (Revit 2019 – 2026)

**Created By TayZar**

Let AI read, build and edit the Dynamo graph that's open on your screen: chat with Claude right inside Dynamo,
or connect Claude Desktop. Revit 2027.3 and later include Autodesk's own Dynamo MCP; this brings the same kind of
tools to older versions.

## Install (step by step)

1. **Download** `DynamoMCP-<version>-Setup.exe` from the
   [latest release](https://github.com/Neo007-Black/DynamoMCP/releases/latest).
2. **Close Revit and Dynamo.**
3. **Double-click the Setup.exe.** If Windows shows "Windows protected your PC", click **More info** → **Run anyway**
   (the file isn't code-signed). After a moment the installer window opens.
4. **Choose your options** in the window:
   - **Install into these Dynamo versions**: every supported Dynamo on your PC is listed and ticked.
   - **Connect an AI app**: tick to connect Claude Desktop (it must be closed; needs Node.js).
   - **Script library**: leave the included guidance library ticked; optionally add a folder of your own `.dyn` scripts.
   - **Claude chat inside Dynamo**: shows whether Claude Code and Git for Windows are found; **Test sign-in** checks your Claude login.
5. Click **Install** and wait for "Dynamo MCP is installed."
6. **Open Revit and start Dynamo.** You'll find the **Dynamo MCP** menu under *Extensions*
   (in Dynamo 2.x it's under *View*).

To change options or uninstall later, run the Setup.exe again and click **Uninstall**.

## Chat with Claude inside Dynamo

1. One time only: install Claude Code and sign in with your own Claude account (paid plan: Pro, Max, Team or
   Enterprise). Open PowerShell and run `irm https://claude.ai/install.ps1 | iex`, then run `claude` and choose
   **Claude account with subscription**. Git for Windows is needed too. Details: `Claude-Code-Login-Guide.md`.
2. In Dynamo: **Dynamo MCP → Open Claude chat...**
3. Ask, for example: *"Make a 5 × 5 grid of points 1000 mm apart and put a circle of radius 200 at each."*

In the chat you can pick the model, choose **Build with** (Auto, Nodes only or Python node), attach your selected
nodes, copy messages and code, undo a reply's changes, and reopen earlier chats from History.
Dynamo MCP never sees or stores your Claude login.

## Using Claude Desktop instead

If you ticked **Connect Claude Desktop** in the installer, open Dynamo first, then Claude Desktop, and ask:
*"Use the dynamo tools: call get_status."*

## Supported versions

| Revit | Dynamo | Supported |
|---|---|---|
| 2019 | 2.0 | Yes (Dynamo 1.3 is not supported) |
| 2020 – 2024 | 2.1 – 2.19 | Yes |
| 2025 – 2026 | 3.0 – 3.6 | Yes |
| 2027 and later | 4.x | Not needed: Autodesk includes its own Dynamo MCP |

Dynamo must have been opened at least once before you run the installer, so it can find that version.

## Your rules

**Dynamo MCP → Edit rules…** opens `%APPDATA%\DynamoMCP\rules.json`. It sets how the AI builds (built-in nodes first,
then a package, then Python), which actions need your OK first (running the graph, deleting nodes, installing
packages, opening and saving), read-only mode, and the "watch it build" animation. Changes apply to the next request.

## Updates

Dynamo MCP checks this repository once a day and tells you in the Dynamo MCP menu and the chat panel when a newer
version is out. Download the new Setup.exe and run it with Revit closed. Turn the reminder off with
**Notify me about updates**.

## Need help?

See `guide.html` (attached to every release) for the full guide and troubleshooting, or open an issue on this repository.

## License

MIT. Independent project, not made or endorsed by Autodesk or Anthropic.
