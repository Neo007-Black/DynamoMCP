# Dynamo MCP for Dynamo 2.x – 3.x (Revit 2019 – 2026)

**Created By TayZar**

Use Claude Code, Codex CLI, or Antigravity CLI inside Dynamo to read, build, and edit the graph open on your screen.
Revit 2027.3 and later include Autodesk's own Dynamo MCP; this brings the same kind of
tools to older versions.

## Install (step by step)

1. **Download** `DynamoMCP-<version>-Setup.exe` from the
   [latest release](https://github.com/Neo007-Black/DynamoMCP/releases/latest).
2. **Close Revit and Dynamo.**
3. **Double-click the Setup.exe.** If Windows shows "Windows protected your PC", click **More info** → **Run anyway**
   (the file isn't code-signed). After a moment the installer window opens.
4. **Choose your options** in the window:
   - **Install into these Dynamo versions**: every supported Dynamo on your PC is listed and ticked.
   - **Script library**: leave the included guidance library ticked; optionally add a folder of your own `.dyn` scripts.
   - **Chat inside Dynamo**: Setup can install Claude Code and Git for Windows. For Codex, use **Check Codex sign-in** after installing Codex CLI and signing in.
   - **TYRO for Codex**: Optionally install the included skill for building pyRevit tools and Dynamo Python nodes. Setup preserves an existing TYRO skill.
5. Click **Install** and wait for "Dynamo MCP is installed."
6. **Open Revit and start Dynamo.** You'll find the **Dynamo MCP** menu under *Extensions*
   (in Dynamo 2.x it's under *View*).

To change options or uninstall later, run the Setup.exe again and click **Uninstall**.

## Chat inside Dynamo

1. In the installer, leave **Set up Claude chat** ticked. If Git for Windows or Claude Code is missing, the setup
   adds it for you (Git comes inside the Setup.exe; Claude Code is downloaded from claude.ai).
2. When it asks, click **Sign in now** and log in once in the browser with your own paid Claude account
   (choose *Claude account with subscription*, then type `/exit`).
For Codex, [install Codex CLI](https://developers.openai.com/codex/cli), then run `codex login` in a terminal.

For Antigravity, [install Antigravity CLI](https://antigravity.google/docs/cli/) 1.5.26 or later, then run `agy login` in a terminal. Choose **Antigravity CLI** in Dynamo's model picker. Choose Default or an available model. The CLI uses your account and connects to the running Dynamo MCP server for the current chat.

In Dynamo, open **Dynamo MCP → Open chat...** and choose a model. The **Codex CLI** submenu lists numbered GPT versions and **Default**. Model availability depends on your Codex account and CLI version. Chats keep their provider and Codex model selection in **History**.

Choose **Build with** (Auto, Nodes only, or Python node), attach your selected nodes, or undo a reply's changes from the chat. If you installed TYRO, use `$tyro` in Codex to start the workflow.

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

## Security

- Dynamo MCP only listens on your own PC and refuses requests from web pages.
- It needs an **access token**, so other programs on your PC can't use it. The chat panel sends it automatically.
- Actions your rules mark "ask first" (running the graph, deleting nodes, installing packages, opening and saving)
  open an **Allow / Deny** window in Dynamo. The AI can't approve them itself.

## Updates

Dynamo MCP checks this repository once a day and tells you in the Dynamo MCP menu and the chat panel when a newer
version is out. Download the new Setup.exe and run it with Revit closed. Turn the reminder off with
**Notify me about updates**.

## Need help?

See `guide.html` (attached to every release) for the full guide and troubleshooting, or open an issue on this repository.

## License

MIT. Independent project, not made or endorsed by Autodesk or Anthropic.
The Setup.exe also carries portable Git for Windows (GPLv2), unchanged; see `THIRD-PARTY-NOTICES.txt`.
