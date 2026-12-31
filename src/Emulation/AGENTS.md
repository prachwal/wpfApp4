# Emulation layer — rules

These instructions apply to everything under `src/Emulation/` (and, via `src/Modules/AGENTS.md`, to the emulator modules). Root `AGENTS.md` holds the project-wide core; this file holds the emulation-specific details. The practical optimization loop is the `emulation-performance` skill.

## Emulation Performance
- Hot loops (CPU step, bus read/write, device tick, frame render) allocate nothing per cycle: no LINQ, no closures, no boxing, no `string`/`List` creation, no events or logging per cycle (`docs/emulation/machines-roadmap.md` core checklist). Prefer lookup tables/jump tables, `struct`s, `Span<T>`, fixed arrays, `AggressiveInlining` for tiny flag/bus helpers, and batched device ticks.
- A change in a hot path needs a measurement **before and after with the same method** (Release, best of several runs), and the numbers go in the commit message. Reference results: 6502 inlining + C64 bus fast path, Z80/CPC/AY (`perf:` commits); benchmarks: `Cpu6502PerformanceTests`, `C64PerformanceBenchmarkTests`, `CpcPerformanceBenchmarkTests`. A new CPU or machine core (e.g. x86) gets its own benchmark test of the same kind.
- A feature that is off by default (an expansion card, a printer, a debugger hook) must cost nothing measurable while it is off; show it with the same before/after measurement (see `docs/emulation/spectranet.md`).
- Always check whether the code you write or touch in a hot path can be optimised; do it in the same change, not "later".
- Mark the result with a comment so the next review does not redo it: `// perf-reviewed YYYY-MM-DD: <what was done or why it is already optimal; measured X -> Y>`. Put it on the method or class. Skip code carrying a fresh marker unless the code changed after the date or a new measurement contradicts it. A shortcut with a known ceiling uses `// perf-todo: <ceiling and upgrade path>`.
- Correctness first: an optimisation must not change test results or timing-accuracy tests. Optimise only what a measurement shows to be hot.
- An allocation test asserts the **best** pass of a repeated measurement, never every pass: with the full suite running machines in parallel, tiered JIT and other threads add bytes to a single pass (`X68000PerformanceTests.TvramRenderBestOfFiveAllocatesZeroBytes` and the Lisa controller test both failed only in the full run and passed alone). Warm up first, then take the minimum over several passes (e.g. `Math.Min` across 3 passes, matching `Cpu80386PerformanceTests` / `Cpu80386ExtendedTests`).
- **High-performance CPU core conventions** (proven on `Cpu80386`: 42.33 → 60.67 FPS):
  - Implement `ICpuBatchRunner.StepBatch` with `[MethodImpl(MethodImplOptions.AggressiveOptimization)]`; hoist IRQ/NMI/halt/trace/shadow guards outside the inner loop, accumulate `cycles` locally, and flush `TotalCycles` on exit.
  - Fold segment-limit + page-boundary + buffer-null checks into a single unsigned comparison (`unchecked(pc - pageStart) > pageSafeLimit`) with a hoisted `ref byte pageDataRef`, invalidated on far CS changes and fallback.
  - Keep the inner `StepBatch` loop lean: move rare/cold handlers into `[MethodImpl(MethodImplOptions.NoInlining)]` helpers so RyuJIT does not spill registers inside the loop (putting 5 rare opcodes into `ExecuteFastCore` regressed 486 live FPS by 3.28 FPS).
  - Dispatch via flat lookup/jump tables (`byte[65536]` for 16-bit opcode ISAs like M68k) or `switch`/pre-decode cache rather than delegate tables (`Action<byte>`) or linear `TryExecute*` chains.
  - On register-array hot paths, prefer `ref var regRef = ref MemoryMarshal.GetArrayDataReference(...)` + `Unsafe.Add(...)` and avoid widening 32-bit bounds checks to `ulong` when `limit >= extra && offset <= limit - extra` suffices.

## Emulated Hardware Fidelity

- When translating a hardware status register from another emulator, verify each input bit independently. In particular, distinguish bitwise OR of extracted bits from packing the original bit positions.
- Diagnostic ROMs for independently clocked devices must handle any NMI asserted during host initialization. Give the ROM a valid interrupt vector and stack before relying on its polling loop.

- For cassette modulation changes, test a generated program through the local monitor ROM when available. Synthetic readers can accept the same timing error as the encoder.

- For disk controllers supporting DMA and programmed I/O, test sector transfers through both paths. FDX register reads were missed by DMA-only tests.

- For incomplete emulator mappings, check the original technical manual's register tables visually when scans are available. The FDX manual places drive selection in port 44h, which the MAME comment does not fully describe.
- Joysticks and other peripherals behave like the original hardware (decoding, bit layout, active level, wiring quirks), not like a convenient host abstraction. Cite the source in the change when it is not already in the code, and cover the quirk with a test.

## Per-machine plumbing
- Do not invent per-machine plumbing. Removable devices go through `ExpansionDefinition`/`ExpansionSet` (`docs/emulation/declarative-extensions-design.md`); PC cards, slots and resources through the card layer (`docs/emulation/card-resource-layer-design.md`). New MCP-visible behaviour is derived from these catalogs, not hand-written per machine.

## Media and drives (implementation)
- For raw floppy images, verify cylinder and head ordering against the format reference. Test distinct data on both heads and on a later cylinder.
- A medium that some drive may write (disk, tape, Microdrive cartridge, CP/M folder) is in that drive only, across all machines; read-only ones can be in several. A refused insert returns `success: false` (Microdrive: an error with the reason). For one `.d64` in several C64s, make the file read-only. Every drive with a host file, read-only ones too, must implement `IMediaHolder` and insert under `MediaLocks.Sync` after `MediaLocks.Claim`; its session must be `IDisposable` and unregister. Files are matched by Windows file id (links count as one file), and a writing CP/M folder covers the files in it and in its `USERnn` folders.
- A drive that writes back must never overwrite a file changed outside: take a `MediaFileVersion` on insert, write to `PathToWrite`, call `Wrote`, and keep using the returned path. The user gets a notification naming the `.conflict-*` file.
- **Unified Media Explorer strategy**: every disk/tape image format exposed in the GUI implements `IMediaFormat` (plus `IMediaPartitionFormat`, `IWritableMediaImage`, `ICreatableMediaFormat`, `ILbaDiskImage` as applicable) inside a `WpfApp4.Emu.Media.*` assembly (`net10.0`, no WPF). `MediaModule` auto-discovers all concrete `IMediaFormat` types from `WpfApp4.Emu.Media.*.dll` and DI, deduplicated by `Id` in `MediaFormatRegistry`. Never add hardcoded format lists or format-specific type checks (e.g. `is HddMediaFormat`) to `MediaModule`/`MediaViewModel`. For formats without a full filesystem parser yet, wrap sector reads in `RawDiskMediaImage` (`WpfApp4.Emu.Abstractions/Media/RawDiskMediaImage.cs`). Every new `IMediaFormat` must be covered by unit tests verifying auto-discovery, `Probe`, `Open`, geometry, and sector reads.

## Local firmware and ROMs
- `python scripts/rom-readiness.py` reports per machine whether the ignored `roms/` tree holds the firmware the session expects (names and sizes mirror the session constants) and who supplies it; run it before a boot attempt. Exit code 1 means a free image is missing or mis-sized. Firmware without a redistribution licence is never downloaded — only free or explicitly licensed images are, plus personal dumps placed by the user (`roms/68000-test-firmware/README.md`).
- When a session loads ROMs from `AppContext.BaseDirectory`, copy matching ignored images from the repository `roms/` tree into the app output on build and publish, so `rom-readiness.py` checks the same images the running app uses.

## Outside-the-app harness
- A machine that halts or renders nothing before the UI can be diagnosed without the app: copy `src/Emulation/<Machine>/bin/Debug/net10.0/*.dll` into a throwaway console project outside the repo, reference the copies, and drive `AppleLisaMachine.Create`-style entry points, `Cpu.Step()`, `Machine.Cpu.ProgramCounter`, `Bus.ConsumeBusError()` and `Disassembler68000.Disassemble` yourself. Referencing copies keeps `dotnet build` of the solution from locking against the running app, and `halted`/`shutdown` plus the last executed PC turn "hangs" into a named fault.
- Before delegating a machine bug, prove the symptom is a defect: a blank or "stuck-looking" frame may be the correct post-boot state (Sinclair QL renders a blue SuperBASIC screen with a cursor). Compare the frame with the reference screenshots under `roms/<machine>/` and check that `ProgramCounter` actually advances before writing a task brief that asserts a fault.
- A 68000 image can be disassembled without the harness, from WSL: `m68k-linux-gnu-objdump -D -b binary -m m68k:68000 --adjust-vma=0xFE0000 roms/applelisa/boot_h.rom` (the Lisa boot ROM lives at `$FE0000`; use `--start-address`/`--stop-address` to pin one routine). A linear sweep desynchronises past data tables, so take the routine's start from the harness PC or an exception vector before quoting its output.

## Emulation Docs Sync
When a change touches an emulated machine (`WpfApp4.Emu.Machines.*` or an emulator module), do this in the same change:
1. Update `docs/emulation/machine-capabilities-checklist.json`, the tables in `docs/emulation/machines-roadmap.md`, and `docs/emulation/machines/<machine-id>.md` for anything that changed: machines, profile IDs, media formats, capabilities.
2. Verify each claim against the code (profiles: `AvailableProfileIds`; media: file dialog filters and load methods). Never mark a capability `implemented` without finding it. Otherwise use `partial`, `missing` or `n/a` (see `statusValues`) and describe gaps in `platformSpecificTodo`.
3. `EmulationChecklistTests` (`tests/WpfApp4.Tests`) checks machine IDs, profile IDs, joystick status and cartridge formats against the MCP contracts, and runs the script's `validate`. All other fields need the manual check above. If it fails, fix the checklist or the module; do not weaken the test.
4. Update the matching feature documentation and `docs/mcp-coverage.md` if its MCP surface changed, following `docs/documentation-standard.md`.

**Use the script instead of hand-editing statuses** (`pwsh -File scripts/emulation-checklist.ps1 <action>`):
- Start design work with `report [-Machine <id>]`: it lists every gap and `platformSpecificTodo`.
- Change a status with `set -Machine <id> -Key <capability> -Status <implemented|partial|missing|n/a> [-Todo "..."] [-ClearTodo]`.
- New machine: `new -Machine <id> -Name <name> -Module <assembly> -Models a,b -Formats .x,.y` creates it with everything `missing`; add the roadmap row, then turn statuses to `implemented` as you build.
- Finish with `validate`. Verify behaviour in the running app through MCP (see the `wpfapp4-runtime-mcp` skill).
