---
name: wpfapp4-runtime-mcp
description: Run and control the WpfApp4 desktop application's embedded MCP server for runtime inspection and emulator verification.
---

# WpfApp4 runtime MCP

Use the project's embedded MCP server at `http://127.0.0.1:51923/mcp` for all WpfApp4 UI and emulator control. The health endpoint is `http://127.0.0.1:51923/health`.

Do not use the external `mcp__wpfapp_emulator` tool for this project. It controls a separate, older emulator registry and may launch a different WpfApp4 build; its machine list and results do not describe the current workspace. For WpfApp4 checks, connect only to the embedded MCP server of the current workspace build. Before interpreting results, confirm the responding app is the current workspace build and that its `app_get_state` includes the expected modules. If the embedded server is unavailable, report the runtime check as unverified rather than switching to the external emulator MCP.

The app's `HttpListener` may fail to start inside the restricted shell. When that happens, start the already-built app outside the sandbox and verify MCP in the same live process session. Do not use UI automation or a different emulator MCP server as a substitute.

Verify the connection with `GET /health`, then JSON-RPC `initialize`, `tools/list`, and `tools/call` with `app_get_state`. A successful health response alone does not verify tool calls. Keep the app process alive while issuing MCP requests. If process lifetime is tied to the launching command, run startup and the MCP calls in one elevated command/session.

For runtime checks, use a temporary machine instance through `machines_control`, verify behavior with `emulator_control` or `emulator_media`, then remove the temporary instance. Check logs through `logs_read` if startup or a tool call fails.

## Tool catalog

Available tools: `app_get_state`, `windows_list` / `window_control`, `ui_inspect_tree` / `ui_interact`, `keyboard_send` / `commands_execute`, `emulator_control`, `emulator_media`, `machines_control`, `machine_configure`, `screen_screenshot` / `renderer_capture`, `raster_display`, `logs_read`, `file_dialog`, `terminal_control`, `chip_demos`. Their argument shapes are in the MCP tool schemas.

For response fields, per-machine quirks, serial/network/host-folder consent rules and media rules, read `MCP-TOOLS.md` in this skill's directory (`C:\Users\przem\source\wpfApp4\.agents\skills\wpfapp4-runtime-mcp\MCP-TOOLS.md`).

## Schema & Scripting Tips (avoid retries)
- `app_get_state` / `machines_control`: items use `instanceId` and `moduleId` (not `id`/`type`); `machines_control` `add` takes `type` and returns `instanceId`; `open` and `remove` take `instanceId`.
- On Windows, use `curl.exe` for direct JSON-RPC calls if `Invoke-RestMethod` stalls against the loopback listener. With `EnableSingleInstance=true`, a second `WpfApp4.exe` can forward activation to the existing primary and exit; verify the primary executable path and its `app_get_state` before treating that exit as a runtime failure.
- `emulator_control` `status`: `screenText` and `isRunning` are nested under `status` (`resp["status"]["screenText"]`).
- Live raster-machine FPS is in the `TelemetryText` / `PerformanceBadgeText` UI elements; query `ui_inspect_tree` with `maxDepth: 30` because shallower trees omit them. `MachineSpeedToggle` is the selected realtime/unlimited mode, not achieved FPS. `renderer_capture` targets the Raster Display page, not the PC renderer.
- `emulator_media` `harddisk_insert`: uses `writeProtected: true` for read-only (default writable), not `writable`.
- Boot/POST verification: switch to `set_speed` `"unlimited"` while polling `screenText`, then restore `"realtime"`.
- Run verification scripts with `python -u` (unbuffered stdout) and terminate `WpfApp4.exe` in a `finally` block.
