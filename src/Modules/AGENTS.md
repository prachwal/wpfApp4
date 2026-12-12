# Emulator modules — rules

These instructions apply to everything under `src/Modules/`. Root `AGENTS.md` holds the project-wide core.

- Emulator modules (`WpfApp4.Modules.*` that host an emulated machine) follow the emulation rules in `src/Emulation/AGENTS.md`: read it before changing a session, a hot loop, media handling or MCP-visible emulator behaviour.
- Machine modules register their session and view model as **scoped**: resolve them only through `MachineInstances`, never from a singleton or another module's scope.
- UI-only modules follow only the root `AGENTS.md` rules (MVVM, localization, code-behind).
