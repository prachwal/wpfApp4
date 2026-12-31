---
name: wpfapp4-runtime-mcp
description: Run and control the WpfApp4 desktop application's embedded MCP server for runtime inspection and emulator verification.
---

# WpfApp4 runtime MCP

Use the project's embedded MCP server at `http://127.0.0.1:51923/mcp` for all WpfApp4 UI and emulator control. The health endpoint is `http://127.0.0.1:51923/health`.

Do not use the external `mcp__wpfapp_emulator` tool for this project. It controls a separate, older emulator registry and may launch a different WpfApp4 build; its machine list and results do not describe the current workspace. For WpfApp4 checks, connect only to the embedded MCP server of the current workspace build. Before interpreting results, confirm the responding app is the current workspace build and that its `app_get_state` includes the expected modules. If the embedded server is unavailable, report the runtime check as unverified rather than switching to the external emulator MCP.

The app's `HttpListener` may fail to start inside the restricted shell. When that happens, start the already-built app outside the sandbox and verify MCP in the same live process session. Do not use UI automation or a different emulator MCP server as a substitute.

Verify the connection with `GET /health`, then JSON-RPC `initialize`, `tools/list`, and `tools/call` with `app` (`{"action":"state"}`). A successful health response alone does not verify tool calls. Keep the app process alive while issuing MCP requests. If process lifetime is tied to the launching command, run startup and the MCP calls in one elevated command/session.

For runtime checks, use a temporary machine instance through `machines`, verify behavior with `emu`, `emu_debug`, or `emu_media`, then remove the temporary instance. Check logs through `app` (`{"action":"logs"}`) if startup or a tool call fails.

## Tool catalog (9 grouped domain tools)

`tools/list` advertises 9 compact domain tools (detailed per-machine notes live in `MCP-TOOLS.md`, not in the schemas):

- `app`: `state`, `command`, `logs`, `profiler_start`, `profiler_status`
- `ui`: `windows`, `window` (`subAction`), `tree`, `interact` (`subAction`), `keys`, `file_dialog` (`subAction`), `screenshot`, `renderer_capture`
- `machines`: `list`, `add`, `open`, `remove`, `configure` (`subAction`), `firmware` (`subAction`), `verify_profile`
- `emu`: power, execution, reset, input, display, speed, save states, PNG/WAV capture, expansions, serial, printer, PCM diagnostics, profiler start/status
- `emu_debug`: `debug_open`, `debug_close`, `debug_step`, `debug_bp_toggle`, `debug_bp_clear`, `debug_inspect`, `debug_read_memory`, `nes_ppu_*`
- `emu_media`: floppy, hard disk, CD-ROM, tape, cartridge, Microdrive, and raw program slots
- `media`: Media Explorer (`state`, `open`, `create_image`, `partition`, `select`, `read_entry`, `write_file`, `delete_file`, `segment`, `sector`, `extract`, `mount_program`, `run_program`)
- `music`: `target` `"player"` (default) or `"adlib"` + `action`
- `tools`: `target` `"raster"`, `"terminal"`, `"chip_demos"`, or `"cpu_workbench"` + `action`

Legacy flat tool names remain temporarily as unlisted aliases in `tools/call` for older scripts, but new code and prompts must use the 9 grouped tools above.

For response fields, per-machine quirks, serial/network/host-folder consent rules and media rules, read `MCP-TOOLS.md` in this skill's directory (`C:\Users\przem\source\wpfApp4\.agents\skills\wpfapp4-runtime-mcp\MCP-TOOLS.md`).

## Schema & Scripting Tips (avoid retries)
- `app_get_state` / `machines_control`: items use `instanceId` and `moduleId` (not `id`/`type`); `machines_control` `add` takes `type` and returns `instanceId`; `open` and `remove` take `instanceId`.
- On Windows, use `curl.exe` for direct JSON-RPC calls if `Invoke-RestMethod` stalls against the loopback listener. With `EnableSingleInstance=true`, a second `WpfApp4.exe` can forward activation to the existing primary and exit; verify the primary executable path and its `app_get_state` before treating that exit as a runtime failure.
- The generated `emulator_control` wrapper may omit recently added `pcm_diagnostics_*` or `profiler_*` actions from its action enum even though the embedded `emu` tool advertises them; pass the action through `emulator_control`. Profiler start/status are global host actions and do not resolve or modify an emulator. If shell `curl.exe` cannot reach loopback while MCP wrappers work, use the action through `emulator_control` and do not switch to a non-MCP runtime channel.
- `emulator_control` `status`: `screenText` and `isRunning` are nested under `status` (`resp["status"]["screenText"]`).
- `emulator_control` `send_text` types the supplied characters but does not press Enter automatically. To submit DOS commands, send the command once, then send a separate actual CR (`String.fromCharCode(13)` in JavaScript); the literal two-character text `\\r` is not Enter.
- Live raster-machine FPS is in the `TelemetryText` / `PerformanceBadgeText` UI elements; query `ui_inspect_tree` with `maxDepth: 30` because shallower trees omit them. `MachineSpeedToggle` is the selected realtime/unlimited mode, not achieved FPS. `renderer_capture` targets the Raster Display page, not the PC renderer.
- `emulator_media` `harddisk_insert`: uses `writeProtected: true` for read-only (default writable), not `writable`.
- Boot/POST verification: switch to `set_speed` `"unlimited"` while polling `screenText`, then restore `"realtime"`.
- Run verification scripts with `python -u` (unbuffered stdout) and terminate `WpfApp4.exe` in a `finally` block.
