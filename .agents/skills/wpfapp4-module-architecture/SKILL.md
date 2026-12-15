---
name: wpfapp4-module-architecture
description: Reference for WpfApp4 module structure and frontend architecture. LOAD when adding or changing a machine module, a ViewModel, navigation, DI registration, module loading, the command palette, or when you need to know how a module (e.g. GameBoy) is built without scanning the repository.
---

# WpfApp4 module architecture

Project-scope reference so tasks need no repository scan. Full worked example of one module (GameBoy): read `module-anatomy.md` next to this file when touching a module for the first time in a session.

## Layers and dependency direction

```
src/WpfApp4                 shell: App.xaml.cs (composition root), MainWindow, NavigationService,
                            MCP server (hosted service), ServiceCollectionExtensions, appsettings.json
src/Modules/*               one project per machine or function: IAppModule + VM + session + XAML
src/WpfApp4.Abstractions    contracts (~90 files) + shared UI toolkit (RasterMachineView, controls,
                            themes, shaders). Despite the name it contains real WPF - keep new
                            shared UI here, keep pure contracts separate by namespace/folder.
src/Emulation/*             CPU cores, machines, devices - NO WPF. Referenced by Abstractions.
```

Dependencies go only downward: app -> modules -> Abstractions -> Emulation.

## Startup and module loading (do not re-derive, it works like this)

1. `App.OnStartup` builds the host: options from `App:Modules` in `src/WpfApp4/appsettings.json` (every module is listed there with its assembly path - a new module MUST be added to that list or it will not load).
2. `ModuleCatalog` loads each assembly, finds `IAppModule` implementations, `AddModules` calls `RegisterServices` on each.
3. Each module's `GetResourceDictionaryUris()` dictionaries are merged flat into `App.Resources` at startup; VM -> View mapping is implicit `DataTemplate` inside those `*Templates.xaml` files.
4. `MainWindowViewModel` builds navigation items from `IModuleCatalog.GetNavigationItems()` and navigates to the first one.

## DI lifetimes (rules, not conventions)

- Shell/UI services: singleton (`AddCoreServices`, `AddDesktopServices` in `src/WpfApp4/DependencyInjection/ServiceCollectionExtensions.cs`).
- Machine modules: session + view model **scoped**; resolve only through `MachineInstances` (singleton), which creates a scope per machine copy (`gameboy`, `gameboy-2`...). Never resolve a machine VM from the root provider.
- A machine VM implements `IEmulatorRuntimeController` (registered scoped in the module) so the start page, MCP `machines_control` and `emulator_control` can drive it without separate code paths.
- Navigation resolves machine targets through `MachineViewModelResolver` (implements `IViewModelResolver`); `NavigationService` itself knows nothing about machines.

## Navigation (async-only since the frontend debt fix)

- `INavigationService` has only `NavigateToAsync(Type, object?)`, `NavigateToAsync<T>(object?)`, `GoBackAsync()`. There is NO sync `NavigateTo` - do not reintroduce it.
- `CommandPaletteItem.Execute` is `Func<Task>`; palette lambdas are `async () => await navigation.NavigateToAsync<X>()`.
- Executors that await commands: `MainWindowViewModel.ExecuteCommandPaletteItemAsync`, `McpServerHostedService.HandleCommandsExecute` (via `RunOnUiAsync(Func<Task<object>>)`), `WpfUiAutomationBridge.SendKeyboardAsync`.
- No static service hooks: `WindowFullscreenService.Current` and `PrintoutPreviewViewModel.FullScreenOpener` were removed. Services reach VMs by constructor injection; optional parameters with DI injectable singletons (`IWindowFullscreenService? fullscreenService = null`) are the established pattern for the machine VM hierarchy, whose fallback (plain `new`) is for unit tests only.

## Shared machine view model hierarchy (Abstractions/ViewModels)

- `RasterMachineViewModel` (base for every raster machine): frame buffer, display options, debugger panel, fullscreen (`IWindowFullscreenService`), gamepad, printout (`PrintoutPreviewViewModel`). Its optional ctor params are threaded by every derived VM.
- `CbmViewModel` (Emulation/Cbm.Hosting, no WPF) -> `CbmHomeViewModel` -> Vic20, Pet, Plus4... : CBM-specific printout/serial plumbing.
- Non-CBM machines derive straight from `RasterMachineViewModel`.

## Where to look (fast index)

| Task | File |
|---|---|
| Add a machine | `docs/emulation/machines-roadmap.md`, `scripts/emulation-checklist.ps1 new`; module skeleton below |
| Register a new module | `src/WpfApp4/appsettings.json` (`App:Modules`) + `IAppModule` implementation |
| Machine badge (Home "Add machine", Home tiles, nav pane) | module `Resources/{Name}Badge.xaml` via `BadgeOverride`, or `Accents` spec; collected by `IMachineCatalog` |
| VM -> View mapping | module `Resources/*Templates.xaml` (merged into App.Resources) |
| Navigation / back stack | `src/WpfApp4/Services/NavigationService.cs`, tests in `tests/WpfApp4.Tests/NavigationServiceTests.cs` |
| Machine copies, settings per copy | `src/WpfApp4.Abstractions/Services/MachineInstances.cs` |
| MCP-visible emulator behaviour | contracts in `src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs` |
| Shared controls/views | `src/WpfApp4.Abstractions/Controls`, `/Views`, `Themes` |
| Runtime verification | skill `wpfapp4-runtime-mcp` |
| Add a page/view (UI-only) | skill `add-wpf-view` |

## Module skeleton (every machine module)

Machine modules derive `MachineModuleBase` (`src/WpfApp4.Abstractions/Modules/MachineModuleBase.cs`), which owns the standard `IAppModule` implementation. All presentation data (id, navigation label key, order, glyph, Home badge) lives in one `MachinePresentation` object passed to the constructor - nothing about the machine is registered anywhere else:

```csharp
public sealed class GameBoyModule : MachineModuleBase
{
    public const string ModuleId = "gameboy";

    public GameBoyModule()
        : base(new MachinePresentation(
                ModuleId,
                "Nav_GameBoy",
                Order: 69,
                Glyph: "\uE7F7", // DeviceLaptopPic (Segoe Fluent Icons)
                BadgeCaption: "GB",
                BadgeBackground: "#C7C2BA",
                BadgeForeground: "#2B2B2B",
                BadgeOverride: new Uri("pack://application:,,,/WpfApp4.Modules.GameBoy;component/Resources/GameBoyBadge.xaml", UriKind.Absolute)),
            typeof(GameBoyEmulatorSession), typeof(GameBoyViewModel),
            typeof(IEmulatorRuntimeController), typeof(IEmulatorCartridgeController), typeof(IEmulatorJoystickController))
    {
    }

    public override string Name => "Nintendo Game Boy";
}
```

Badge: simple marks (caption + accent bars/blocks) are described by `BadgeCaption`/`BadgeBackground`/`BadgeForeground`/`BadgeCaptionSize` plus `Accents` (`BadgeAccent(Color, X, Width, Top, Height, Radius)`) and rendered by `MachineBadgeView` (Abstractions). Hand-drawn marks ship as a module `Resources/{Name}Badge.xaml` Viewbox and are referenced with `BadgeOverride`; copy an existing badge as the pattern. Glyphs come from Segoe Fluent Icons / Segoe MDL2 Assets and should match the machine class (consoles = Game `\uE7FC`, handhelds = DeviceLaptopPic `\uE7F7`, TV computers = TVMonitor `\uE7F4`, desktop machines = DeviceMonitorNoPic `\uE7FB`, keyboard home computers = KeyboardClassic `\uE765`, luggables = DeviceLaptopNoPic `\uE7F8`, bare boards/chip consoles = CPU `\uEEA1`). `ModuleLoaderTests.ExpectedModules` must list the same glyph per machine module.

At module load the host collects every module's `Presentation` into the `IMachineCatalog` singleton (registration in `AddModules`); the Home page and the navigation pane resolve badges from it. `Order`/`Glyph` are no longer overridable - they come from the presentation.

Base-provided members (override only on deviation):

- `RegisterServices`: scoped session + VM + one scoped registration per controller interface (validated in the ctor: the VM must implement each).
- `GetNavigationItems`: descriptor from moduleId, label key, `Glyph`, VM type, `Order`.
- `GetResourceDictionaryUris`: derives `pack://.../{Assembly};component/{TemplateFolder}/{VmNameMinusViewModel}Templates.xaml`; `TemplateFolder` defaults to `"Resources"` (Amstrad/Emulator/Msx override to `"Views"`).
- `RegisterCommands`: palette item `nav.{moduleId}` -> `NavigateToAsync(viewModelType)`.

Known deviations kept as overrides: Cpm (custom session factory - full `RegisterServices` without base), Emulator/Cpm (`TryAddScoped<MachineCopy>`), Pc/Msx/Emulator (extra expansion catalog registrations), SinclairQl/X68000 (a controller implemented by the session, not the VM - registered in `RegisterServices`), Atari800/AtariSt/ZxSpectrum/Amstrad (custom palette titles/shortcuts - full `RegisterCommands`).

```
src/Modules/WpfApp4.Modules.<Name>/
  <Name>Module.cs                  MachineModuleBase: ctor params + Name/Order (+ overrides only on deviation)
  Services/<Name>EmulatorSession.cs  thread-safe machine wrapper: IRasterMachineSession (+ IMediaHolder, IWavRecordingSession)
  ViewModels/<Name>ViewModel.cs    derives RasterMachineViewModel (or CBM chain); implements the IEmulator*Controller interfaces
  Resources/<Name>Templates.xaml   DataTemplate DataType=<VM> -> shared RasterMachineView + side panel (Tag)
  Views/<Name>View.xaml(.cs)       code-behind = InitializeComponent() only
  <Name>Module.csproj              no package versions (Directory.Packages.props); Private=false on Abstractions ref
tests/Modules/WpfApp4.Modules.<Name>.Tests/   xUnit; VM tests construct VMs manually, optional services stay null
```

Localization: every user-facing string is a key in `src/WpfApp4/Resources/Strings.resx` (en-US) and `Strings.pl.resx` (pl-PL); XAML binds via `{Binding Loc[Key]}` or `{x:Static}`. Never hardcode UI text (physical button glyphs are the exception).

## New machine module - registration checklist

Every item below is a real failure caught while adding `console1802` (2026-12-15); a `dotnet build` alone passes with all of them missing. Follow in order:

1. **Projects + slnx**: copy the csproj pair from the closest sibling machine; add all four `<Project>` entries to `WpfApp4.slnx` (machine, module, and both test projects).
2. **`src/WpfApp4/appsettings.json`** -> `App:Modules`: without the entry the module does not load (startup rule 1).
3. **`src/WpfApp4/WpfApp4.csproj`** -> `CopyModuleOutputs`: add a `_XxxDeps` item (`..\Modules\WpfApp4.Modules.<Name>\bin\$(Configuration)\$(TargetFramework)\WpfApp4.Emu.*.dll`) AND BOTH `Copy` tasks (`$(OutDir)Modules\...` and `$(PublishDir)Modules\...`). Missing this fails `EmulationChecklistTests`/`ModuleLoaderTests` with `FileNotFoundException` from the session constructor even though the build is green.
4. **App-level tests with hard-coded machine facts** (all in `tests/WpfApp4.Tests/`; a new machine breaks each one): `ModuleLoaderTests` (the `ExpectedModules` tuple AND the loaded-ids assert list; list order is module DISCOVERY order (assembly-file order, e.g. `console1802` sorts before `console6502`), not the `appsettings.json` order), `DependencyInjectionTests` (`LoadedModules.Count`), `ViewModelsTests` (the navigation-labels list in the language-switch test), `MachineInstancesTests` (`machines.Available.Count`). Run them and align the numbers/lists.
5. **Checklist**: `pwsh -File scripts/emulation-checklist.ps1 new -Machine <id> -Name <display> -Module <assembly> -Models <profileIds> -Formats <ext>`; `-Models` takes the session's PROFILE IDs (`console1802-1mhz`), never CPU names; `-Cpu/-Video/-Audio` fill the inventory fields. Then `set` the capability statuses and run `validate`.
6. **Docs (same change)**: `machines-roadmap.md` row, `docs/emulation/machines/<id>.md` card, `machines/README.md` row, TWO `docs/project-index.md` rows (machine + module); both `validate` scripts must pass.
7. **Non-6502 session traps**: `IRasterMachineSession.CpuArchitecture` DEFAULTS TO `"MOS 6502"` and leaks into the CPU monitor title, and `FormatRegisters` defaults to the 6502 one-line layout - a machine with a different CPU MUST override both or the debugger shows the wrong CPU and register summary.
8. **Strings**: duplicate the sibling machine's resx keys under the new machine's prefix in BOTH `Strings.resx` and `Strings.pl.resx`.

Runtime verification (see the `wpfapp4-runtime-mcp` skill): add + open the machine via `machines_control`, check the banner/echo with `emulator_control status`, toggle `MachineDebugToggleButton`, and confirm the monitor via `ui_inspect_tree` with `maxDepth` raised (the panel sits below the default 14) plus a screenshot.
