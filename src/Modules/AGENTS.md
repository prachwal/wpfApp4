# Emulator modules — rules

These instructions apply to everything under `src/Modules/`. Root `AGENTS.md` holds the project-wide core.

- Emulator modules (`WpfApp4.Modules.*` that host an emulated machine) follow the emulation rules in `src/Emulation/AGENTS.md`: read it before changing a session, a hot loop, media handling or MCP-visible emulator behaviour.
- Machine modules register their session and view model as **scoped**: resolve them only through `MachineInstances`, never from a singleton or another module's scope.
- Before adding members to a partial session or view model, search all files of that class for the member name. Duplicate FD-5 properties caused a failed module build.
- When a removable expansion depends on another board, verify the prerequisite against the hardware manual and test disconnect and snapshot restore. MTX FDX requires the communications board.
- MCP tests for machines with multiple profiles must select the intended profile before attaching expansions. The saved CoCo profile can be Dragon 32.
- If a new transitive dependency is copied beside a module but missing from its generated dependency graph, force-restore the affected module project with `dotnet restore <module.csproj> --force`, rebuild, and verify that the module loads in the running app.
- For a media round trip, verify the saved bytes or file hash and clear the screen before checking the reloaded program. A typed command can remain visible while the CPU is stuck.
- Bind disk save buttons to the mounted image's write permission. Runtime screenshots exposed enabled save buttons for empty SVI and MTX drives.
- After restoring media from a snapshot, verify the path returned by the session after saving. Conflict protection may write a new file.
- After a resident program changes the prompt, reset and confirm the expected prompt before sending monitor commands.
- When comparing downloaded ROMs with Git blob IDs, use `git hash-object --no-filters` to avoid line-ending conversion.
- UI-only modules follow only the root `AGENTS.md` rules (MVVM, localization, code-behind).
