---
name: wpfapp4-runtime-mcp
description: Run and control the WpfApp4 desktop application's embedded MCP server for runtime inspection and emulator verification.
---

# WpfApp4 runtime MCP

Use the project's embedded MCP server at `http://127.0.0.1:51923/mcp` for all WpfApp4 UI and emulator control. The health endpoint is `http://127.0.0.1:51923/health`.

The app's `HttpListener` may fail to start inside the restricted shell. When that happens, start the already-built app outside the sandbox and verify MCP in the same live process session. Do not use UI automation or a different emulator MCP server as a substitute.

Verify the connection with `GET /health`, then JSON-RPC `initialize`, `tools/list`, and `tools/call` with `app_get_state`. A successful health response alone does not verify tool calls. Keep the app process alive while issuing MCP requests. If process lifetime is tied to the launching command, run startup and the MCP calls in one elevated command/session.

For runtime checks, use a temporary machine instance through `machines_control`, verify behavior with `emulator_control` or `emulator_media`, then remove the temporary instance. Check logs through `logs_read` if startup or a tool call fails.
