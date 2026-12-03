## Dynamo MCP 1.1.0

Download `DynamoMCP-1.1.0-Setup.exe` from the release assets. Close Revit and Dynamo before running setup.

- Choose Claude Code or Codex CLI inside **Dynamo MCP → Open chat…**. The Codex menu offers numbered GPT models and a Default option. Chat history preserves the provider and Codex model.
- Check Codex sign-in in Setup. Install Codex CLI and run `codex login` before using it in Dynamo.
- Optionally install the TYRO skill for pyRevit tools and Dynamo Python nodes. Setup preserves an existing TYRO skill. Use `$tyro` in Codex to start.
- The chat supplies the local MCP access token. Tools marked ask-first open an Allow / Deny dialog in Dynamo.
- The chat receives Dynamo's default Python engine when generating Python nodes.

This release covers Dynamo 2.x and 3.x.
