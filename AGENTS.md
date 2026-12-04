# WpfApp4 — Project Guidelines

## Primary Workflow: In-App MCP Runtime Control & Diagnostics (Nadrzędne)
- **Always prefer the embedded in-app MCP server** (`wpfapp4-runtime`, configured in `.mcp.json` and `App:McpServer` in `src/WpfApp4/appsettings.json`, default `http://127.0.0.1:51923/mcp`) as the **primary** interface for runtime verification, UI testing, window/keyboard automation, and log analysis whenever `WpfApp4` is running.
- **Available MCP tools** (JSON-RPC 2.0 Streamable HTTP at `POST /mcp`, health check at `GET /health`):
  - `app_get_state`: inspect version, culture, theme, loaded modules, active ViewModel, and commands.
  - `windows_list` / `window_control`: list, activate, minimize, maximize, restore, move/resize, close, or screenshot (`RenderTargetBitmap` PNG) any open window.
  - `ui_inspect_tree` / `ui_interact`: inspect every element in the WPF visual tree (`elementPath`, type, name, `AutomationId`, text, bounds, `DataContext`) and click, set text, select ComboBox/ListBox items, toggle, focus, or read element/ViewModel properties.
  - `keyboard_send` / `commands_execute`: send key chords (`Ctrl+4`, `Ctrl+K`, `Enter`, `Escape`, etc.) and text input, or execute registered commands directly. App shortcuts win by default; with `toElement: true` the chord goes to the focused element and is held for `holdMs` (default 100) (focus the emulator screen with `ui_interact` first), so `Ctrl+1` etc. reach the emulated machine. On the C64 focus `EmulatorScreenBorder` (the screen image is not focusable); this is also the way to press F1-F8 (`send_text` does not parse `{F7}` there), RUN/STOP (`Escape`) and RESTORE (`PageUp`). The reply names the element that got the key (`to Border; handled=True`).
  - `emulator_control`: power, run, reset, profile, `set_speed`, `set_display` (scanlines, frame blending, phosphor), `set_joystick` (state is held until `buttons: []`), `set_expansion` (removable devices listed in `expansions`, e.g. ZX `kempston` and `melodik`; resets the machine), save states, PNG/WAV, `send_text`, and the debugger (`debug_*`, including `debug_read_memory`). The response reports `display`, `speed`, `joystickPorts` and `cartridgeInserted`.
  - Machines live on the start page: the user adds them with the `HomeTile_add` tile (`AddMachine_<moduleId>` in the dialog), and the same machine can be added many times. `app_get_state` lists them in `machines`. `machineId` takes an instance id (`vic20`, `vic20-2`; the C64 is `c64`); an action on a type that is not on the page adds it, a read-only one is refused. Machine modules register their session and view model as **scoped**: resolve them only through `MachineInstances`.
  - ZX Net: attach `interface1` and then `zxnet` (`set_expansion`) in two or more ZX Spectrum copies; they form one network while they run. In BASIC: `FORMAT "n";1`, `LOAD *"n";1`, `SAVE *"n";2`. See `docs/emulation/zx-net.md`.
  - On the C64, save states (save, load, quicksave, quickload) are refused while a SwiftLink or Turbo232 is installed, and while a game cartridge is inserted.
  - Serial port (c64, kaypro, vic20, plus4, SuperPET profiles): `emulator_control` `serial_attach` (`peripheralId`: `terminal`, `loopback`, `bbs` (a built-in text board, see `docs/emulation/serial-bbs.md`), `modem`, `modem-tcp`; only the last one opens TCP connections, and it refuses this computer and link-local addresses unless `SerialDevices:AllowLocalTargets` is `true`, e.g. env `SerialDevices__AllowLocalTargets=true`), `serial_send`, `serial_read`, `serial_clear`, `serial_configure` (`baud`, `format` such as `7E1`, `flow`: `none` or `rtscts`; the response `serial` object carries `settings`, `lines`, `errors` and `lineSettingsApply`, which is true only once a line-aware port has served the cable, so it stays false before the first frame; the panel's "bytes only" note shows only after a byte-only port has served it); `serial_configure` accepts only the panel's values (baud 50-230400 from the list in `SerialLineOptions`, formats 8N1, 8N2, 8E1, 8O1, 7E1, 7O1, 7N2); devices come from `ISerialPeripheralFactory` registrations (`WpfApp4.Modules.SerialDevices`); `serial_interface` (`interfaceId`: `none`, `userport` (default), `up9600`, `swiftlink-de`, `swiftlink-df`, `turbo232-de`, `turbo232-df`; C64 only, a clean error elsewhere; the response carries `serial.interfaces` and `serial.interface`; choosing one rebuilds the machine and a SwiftLink or Turbo232 takes the expansion port). Network consent: `modem-tcp` dials only after the user ticks "Allow network connections" (`SerialNetworkConsentCheckBox`) in the serial panel; it starts off per plug, no MCP action sets it, and the `serial` object reports it read-only as `networkConsent`.
  - Typing: `send_text` is paced for the original ROMs. On the ZX 128 editor, after a report such as `0 OK` send the first character alone and wait about 2 s: the ROM redraws the screen then and drops keys that arrive meanwhile.
  - `machines_control`: `list`, `add`, `open` and `remove` start page machines (`force: true` to remove a running or paused one).
  - `file_dialog`: native file and folder dialogs cannot be clicked. `answer` (`filePath`, `overwrite`), then click the button; the answer is used once and expires after 60 s. Show every new file dialog through `FileDialogs.Show`, never `ShowDialog` (a test enforces it).
  - A medium that some drive may write (disk, tape, Microdrive cartridge, CP/M folder) is in that drive only, across all machines; read-only ones can be in several. A refused insert returns `success: false` (Microdrive: an error with the reason). For one `.d64` in several C64s, make the file read-only. Every drive with a host file, read-only ones too, must implement `IMediaHolder` and insert under `MediaLocks.Sync` after `MediaLocks.Claim`; its session must be `IDisposable` and unregister. Files are matched by Windows file id (links count as one file), and a writing CP/M folder covers the files in it and in its `USERnn` folders.
  - A drive that writes back must never overwrite a file changed outside: take a `MediaFileVersion` on insert, write to `PathToWrite`, call `Wrote`, and keep using the returned path. The user gets a notification naming the `.conflict-*` file.
  - `emulator_media`: disk, tape, cartridge (`cartridge_insert` / `cartridge_eject`), the Generic PC 386 ATAPI CD-ROM (`cdrom_insert` with an `.iso` or raw `.bin`, read only so one file may be in several machines; `cdrom_eject`; needs a `cdrom-image` on `cd0`, see `docs/emulation/atapi-cdrom.md`) and ZX Microdrive (`microdrive_insert`, `microdrive_eject`, `microdrive_new`, `microdrive_save`, `microdrive_protect`) operations. Emulator writes stay in memory (`unsavedChanges`) until saved or ejected.
- `machine_configure`: machines built from a board, cards, jumpers and devices (PC family; 8-bit machines use `set_expansion`). `get` (cards with slot, jumpers, resources as hex ranges, connectors, `freeSlots`, `issues` with code and text in the UI language, `resetPending`, `includeCatalog`), `set` (whole configuration JSON, stored even with errors), `place` / `remove` / `jumper` / `attach` / `detach` (one change), `apply` (the only reset; refused with the reason when the configuration has errors or the machine cannot build it), `revert`, `load` (`presetId`, or an absolute `.json` `filePath` checked by `ConfigurationFile`: size, ids, no absolute or `..` paths), `save` (profile library only, the `configurations` folder of WpfApp4 under LocalAppData), `list`, `delete`. A machine on the start page is addressed as for `emulator_control`; `get`, `save`, `list`, `delete` never add one. The PC expansions `hdc`, `adlib`, `sb`, `parallel-covox`, `game-joystick`, `com1`, `serial-mouse`, `lpt1-printer`, `cassette` are views of the configuration: `set_expansion` edits it (and resets), and what the configuration holds is what is fitted. Serial-host and network devices in a configuration are stored only; the connection needs the user's consent in the panel, never from MCP. Contract: `IEmulatorConfigurationController`.
  - `emulator_control` replies carry `network` (read only): the NE2000 of the Generic PC 386 with `backend` (what is connected: `net-none`, frames are dropped), `requestedBackend` (what the configuration stores: `net-hub`, `net-slirp`, not connected), `connected`, port, IRQ, MAC and frame counters; no MCP action connects the card to the host (that needs the user's consent in the panel, T16 stage 5). See `docs/emulation/ne2000.md`. Contract: `IEmulatorNetworkStatus`.
  - `hdd-folder` (a host folder as a hard disk, PC: AT drive D: or XT-IDE C:): the folder is relative to the image directory, shown to the guest only after the user ticks the consent box in the PC panel (`PcHostFolderConsentCheckBox`); what the guest writes is copied back to the folder every ~2 s (a changed host file gets a `.conflict-*` copy, deleted files go to `.deleted`, nothing leaves the folder); the emulator state reports `hostFolder` (`status`, `consent`, `folders`, `lastError`, `conflicts`) read-only and no MCP action sets consent. It is a writable medium for `MediaLocks` (slot `folder:hdN`; nested folders conflict). Contract: `IEmulatorHostFolderStatus`.
  - A new user-facing emulator feature must also be reachable and observable through these tools, backed by a contract in `EmulatorExtensionContracts.cs`.
  - `screen_screenshot` / `renderer_capture`: capture PNG screenshots of any app window, the desktop screen, or the live `IRasterDisplaySurface` framebuffer (raw or PAR-corrected) with geometry & telemetry.
  - `raster_display`: the Raster Display page (`status`, `start`, `stop`, `set` with pattern, refreshMode, fpsLimit, delayFrames, filter, crtStrength); allowed values are returned in `options`. `renderer_capture` also reports a `runtime` block.
  - `logs_read`: read application logs filtered by `minLevel` / `exactLevel`, ISO-8601 time range (`fromTimestamp` / `toTimestamp`), `category`, `search`, `offset`, `limit`, and `order`.
  - `terminal_control`: the VT100 page. `status` lists the allowed values in `options`; `connect` opens the loopback only; `disconnect`, `send_text`, `send_key`, `screen_text`, `set_mode` (80 / 132). MCP never opens TCP, a shell, WSL or a serial port: the user starts those on the page (consent box and button). Contract: `ITerminalController` in `WpfApp4.Abstractions/Services/TerminalContracts.cs`.
  - `chip_demos`: the Chip demos page (`IChipDemosController` in `WpfApp4.Abstractions/Services/ChipDemoContracts.cs`; module `Modules.ChipDemos`, engine `Emu.ChipDemos`). `list`; `run` (`demo`, optional `scenario`, `mode`: `interactive` keeps it running, `auto` checks once) returns at once, so poll `status` or `result`; `stop`, `status`, `result`, `set_param` (`demo`, `key`, `value`). Demo ids, scenarios and keys are generated from the catalog in the tool schema.
- Fall back to direct file/shell inspection only when the desktop app is not running.

## Stack & Architecture
- **WPF `.NET 10`** (`net10.0-windows`), C# 14 (`Nullable`, `ImplicitUsings`, `AnalysisLevel=latest-recommended`).
- **Fluent Theme**: `ThemeMode="System"` in `App.xaml`, runtime switching via `IThemeService` (`System`, `Light`, `Dark`).
- **Hosting & DI**: `Microsoft.Extensions.Hosting` in `src/WpfApp4/App.xaml.cs`, options in `AppOptions` (`appsettings.json`), persisted settings via `IUserSettingsService`.
- **MVVM & Localization**: `CommunityToolkit.Mvvm`, ViewModel-first navigation (`INavigationService` + per-module `*Templates.xaml`), runtime i18n via `ILocalizationService` (`pl-PL` default, `en-US`) backed by `Resources/Strings*.resx`.
- **Modular Architecture**: Shared contracts in `WpfApp4.Abstractions`; per-page modules in `src/Modules/WpfApp4.Modules.*` dynamically loaded via `App:Modules` in `appsettings.json`.
- **Versioning & Tests**: Global MSBuild version overrides (`-p:AppVersion=X.Y.Z`) in `Directory.Build.props` (`IAppVersionProvider`); `xUnit` test assemblies aligned 1:1 in `tests/` (`WpfApp4.Tests`, `WpfApp4.Abstractions.Tests`) and `tests/Modules/` (`WpfApp4.Modules.*.Tests`).

## Architecture Map & Working Mode
- Map of layers, projects and where to look: `docs/architecture.md` (read first on any non-trivial task; update it when a layer or mechanism changes). Dependencies go only downward: app → modules → `WpfApp4.Abstractions` → `src/Emulation` (no WPF there).
- Do not invent per-machine plumbing. Removable devices go through `ExpansionDefinition`/`ExpansionSet` (`docs/emulation/declarative-extensions-design.md`); PC cards, slots and resources through the card layer (`docs/emulation/card-resource-layer-design.md`). New MCP-visible behaviour is derived from these catalogs, not hand-written per machine.
- x86 import is tracked by the `wpfapp4-import` MCP server (`import_next`, `import_task`, `import_check`, `import_verify`); never overwrite files that `import_drift` shows as different.
- Roles: the user sets concept and direction and decides; the assistant plans, delegates and verifies. Delegate implementation to a cheaper model (Haiku), then build, run tests and check in the running app via MCP before reporting. Report plainly, without jargon, and say what was verified and what was not. Do not commit or push unless asked.
- Persona/jargon (Mechanicus tone) only in chat when the user wants it, never in code, commits or docs.

## Emulation Performance
- Hot loops (CPU step, bus read/write, device tick, frame render) allocate nothing per cycle: no LINQ, no closures, no boxing, no `string`/`List` creation, no events or logging per cycle (`docs/emulation/machines-roadmap.md` core checklist). Prefer lookup tables/jump tables, `struct`s, `Span<T>`, fixed arrays, `AggressiveInlining` for tiny flag/bus helpers, and batched device ticks.
- A change in a hot path needs a measurement **before and after with the same method** (Release, best of several runs), and the numbers go in the commit message. Reference results: 6502 inlining + C64 bus fast path, Z80/CPC/AY (`perf:` commits); benchmarks: `Cpu6502PerformanceTests`, `C64PerformanceBenchmarkTests`, `CpcPerformanceBenchmarkTests`. A new CPU or machine core (e.g. x86) gets its own benchmark test of the same kind.
- A feature that is off by default (an expansion card, a printer, a debugger hook) must cost nothing measurable while it is off; show it with the same before/after measurement (see `docs/emulation/spectranet.md`).
- Always check whether the code you write or touch in a hot path can be optimised; do it in the same change, not "later".
- Mark the result with a comment so the next review does not redo it: `// perf-reviewed YYYY-MM-DD: <what was done or why it is already optimal; measured X -> Y>`. Put it on the method or class. Skip code carrying a fresh marker unless the code changed after the date or a new measurement contradicts it. A shortcut with a known ceiling uses `// perf-todo: <ceiling and upgrade path>`.
- Correctness first: an optimisation must not change test results or timing-accuracy tests. Optimise only what a measurement shows to be hot.

## Engineering Rules
- **Central Package Management**: Versions only in `Directory.Packages.props`; never in `.csproj`.
- **Zero Code-Behind Logic**: Keep `.xaml.cs` to `InitializeComponent()` (and `DataContext` in `MainWindow`).
- **Modern MVVM**: Use C# `partial` properties with `[ObservableProperty]` and `[RelayCommand]` (no `MVVMTK0045`).
- **Logging**: Use `[LoggerMessage]` source-generated partial methods (no `CA1848`).
- **Fluent Theme**: Always use `{DynamicResource ...}` for theme brushes/styles.
- **Localization**: Put all user-facing UI strings in `Resources/Strings.resx` (`en-US`) and `Resources/Strings.pl.resx` (`pl-PL`); never hardcode UI text in XAML/ViewModels.
- **Testability & Build**: Keep services behind interfaces, add xUnit tests for new ViewModels/services, require `0` warnings and `0` errors.

## Emulation Docs Sync
When a change touches an emulated machine (`src/Emulation/WpfApp4.Emu.Machines.*` or an emulator module), do this in the same change:
1. Update `docs/emulation/machine-capabilities-checklist.json` and the tables in `docs/emulation/machines-roadmap.md` for anything that changed: machines, profile IDs, media formats, capabilities.
2. Verify each claim against the code (profiles: `AvailableProfileIds`; media: file dialog filters and load methods). Never mark a capability `implemented` without finding it. Otherwise use `partial`, `missing` or `n/a` (see `statusValues`) and describe gaps in `platformSpecificTodo`.
3. `EmulationChecklistTests` (`tests/WpfApp4.Tests`) checks machine IDs, profile IDs, joystick status and cartridge formats against the MCP contracts, and runs the script's `validate`. All other fields need the manual check above. If it fails, fix the checklist or the module; do not weaken the test.

**Use the script instead of hand-editing statuses** (`pwsh -File scripts/emulation-checklist.ps1 <action>`):
- Start design work with `report [-Machine <id>]`: it lists every gap and `platformSpecificTodo`.
- Change a status with `set -Machine <id> -Key <capability> -Status <implemented|partial|missing|n/a> [-Todo "..."] [-ClearTodo]`.
- New machine: `new -Machine <id> -Name <name> -Module <assembly> -Models a,b -Formats .x,.y` creates it with everything `missing`; add the roadmap row, then turn statuses to `implemented` as you build.
- Finish with `validate`. Verify behaviour in the running app through MCP.

## Emulated Hardware Fidelity
- Joysticks and other peripherals behave like the original hardware (decoding, bit layout, active level, wiring quirks), not like a convenient host abstraction. Cite the source in the change when it is not already in the code, and cover the quirk with a test.

## Token & Model Optimization
- **Always pick the cheapest sensible model tier** when invoking subagents (`invoke_subagent`):
  - `flash_lite`: mechanical edits, renames, `.resx` translations, formatting, boilerplate, simple lookups.
  - `flash`: standard features, ViewModels/XAML, unit tests, well-scoped bug fixes, implementing an approved plan.
  - `pro` / `inherit`: only for complex architecture, ambiguous multi-module debugging, or high-risk reviews.
- **Plan → Delegate**: On a stronger main model, write a concise file-level plan and delegate implementation/test loops to `coder` on `flash` (or `flash_lite`) so edit iterations run in a clean, cheaper context.
- **Minimize token waste**:
  - Batch independent reads, searches, and edits in parallel; never re-read unchanged files.
  - Read only needed line ranges on large files; keep rules/skills concise (progressive disclosure).
  - Run one chained verification command after all edits using terse output (`--nologo -v minimal`).
  - Suggest `/compact` when main conversation history grows long.

## Verification
```powershell
dotnet build WpfApp4.slnx --nologo -v minimal
dotnet test WpfApp4.slnx --no-build --nologo -v minimal
```
