---
applyTo: "src/Emulation/WpfApp4.Emu.Cpu.Lr35902/**/*.cs,src/Emulation/WpfApp4.Emu.Devices.GameBoy/**/*.cs,src/Emulation/WpfApp4.Emu.Machines.GameBoy/**/*.cs,src/Modules/WpfApp4.Modules.GameBoy/**/*,tests/Emulation/WpfApp4.Emu.Cpu.Lr35902.Tests/**/*,tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests/**/*,tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests/**/*,tests/Modules/WpfApp4.Modules.GameBoy.Tests/**/*,docs/emulation/game-boy.md,docs/emulation/plans/game-boy/**/*.md,docs/emulation/plans/2026-12-11-game-boy-plan.md"
---

# Game Boy emulator

- Read `docs/emulation/game-boy.md` and the relevant plan under `docs/emulation/plans/game-boy/` before changing behavior. Keep the existing dependency direction: CPU/devices/machine stay WPF-free; UI and host input belong in `WpfApp4.Modules.GameBoy`.
- Check the implemented profile and cartridge support before describing or coding capabilities. Do not infer CGB support from `.gbc` files or test-ROM names.
- Preserve DMG `P1/JOYP` behavior in `GameBoyJoypad`: active-low bits, separate direction/button selection, combined selection, interrupt on the correct falling edge, and STOP wake-up. Keep input as machine state; never poll host input inside CPU/device stepping.
- Keep keyboard, physical gamepad, and MCP input paths distinct. The MCP `IEmulatorJoystickController` remains port 1 directions plus `fire` (A); physical input is sampled by the session from `IGamepadInputService` and maps all eight buttons through the Settings `nes` target profile.
- Preserve per-frame gamepad polling and independent keyboard, physical-pad, and remote button states when changing the module. Keep the CPU and joypad device independent of XInput, WPF, and settings.
- Add focused tests at the layer that owns the behavior: LR35902 CPU, Game Boy device, machine, or module. For pad changes cover all eight mappings, saved remaps, selected slot/deadzone, disconnected state, and independent source release; for joypad changes cover selection/readback, active-low behavior, interrupt edges, and STOP wake-up as applicable.
- For ROM verification use the embedded runtime MCP described in `AGENTS.md`; treat each ROM's own documented model requirements and pass signal as authoritative. Local ROMs under `roms/` are ignored data, not test fixtures to commit.
- Preserve hot-path performance rules in `AGENTS.md`. Any CPU, bus, timer, PPU, or APU hot-path change needs the required before/after measurement and marker. Sync emulation capability documentation when supported hardware or exposed behavior changes.
