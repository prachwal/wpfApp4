# Module anatomy: GameBoy (worked example)

Accurate as of the `feature/nes` branch, commit `3effe3f`. Verify line numbers against the current tree; the structure changes rarely.

## Files of `WpfApp4.Modules.GameBoy`

```
src/Modules/WpfApp4.Modules.GameBoy/
  GameBoyModule.cs
  GameBoyViewModel.cs
  Resources/GameBoyTemplates.xaml
  Services/GameBoyEmulatorSession.cs
  Views/GameBoyView.xaml            (empty Grid - the shared RasterMachineView does the work)
  Views/GameBoyView.xaml.cs         (InitializeComponent only)
  WpfApp4.Modules.GameBoy.csproj
tests/Modules/WpfApp4.Modules.GameBoy.Tests/
```

Emulation projects it references (no WPF in any of them):

| Project | Role |
|---|---|
| `WpfApp4.Emu.Cpu.Lr35902` | Sharp LR35902 core |
| `WpfApp4.Emu.Devices.GameBoy` | PPU, timers, cartridge MBCs |
| `WpfApp4.Emu.Machines.GameBoy` | `GameBoyMachine` (CPU + memory + chips, `Width`/`Height`, snapshot for save states) |

## `GameBoyModule.cs` - the four IAppModule members

```csharp
public sealed class GameBoyModule : IAppModule
{
    public const string ModuleId = "gameboy";          // also the MachineInstances copy key prefix
    public string Id => ModuleId;
    public string Name => "Nintendo Game Boy";
    public int Order => 69;                            // start-page ordering

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<GameBoyEmulatorSession>();
        services.AddScoped<GameBoyViewModel>();
        services.AddScoped<IEmulatorRuntimeController>(provider => provider.GetRequiredService<GameBoyViewModel>());
        services.AddScoped<IEmulatorCartridgeController>(provider => provider.GetRequiredService<GameBoyViewModel>());
        services.AddScoped<IEmulatorJoystickController>(provider => provider.GetRequiredService<GameBoyViewModel>());
    }

    public IReadOnlyList<ModuleNavigationDescriptor> GetNavigationItems() =>
        [new(ModuleId, "Nav_GameBoy", "", typeof(GameBoyViewModel), Order)];

    public IReadOnlyList<Uri> GetResourceDictionaryUris() =>
        [new Uri("pack://application:,,,/WpfApp4.Modules.GameBoy;component/Resources/GameBoyTemplates.xaml", UriKind.Absolute)];

    public void RegisterCommands(ICommandRegistry commandRegistry, IServiceProvider services)
    {
        var localization = services.GetRequiredService<ILocalizationService>();
        var navigation = services.GetRequiredService<INavigationService>();
        commandRegistry.Register(new CommandPaletteItem("nav.gameboy", localization.GetString("Nav_GameBoy"),
            localization.GetString("Cmd_CategoryNavigation"), string.Empty,
            async () => await navigation.NavigateToAsync<GameBoyViewModel>()));
    }
}
```

Key points:

- Scoped registrations only. `IEmulatorRuntimeController` + the feature controllers (`IEmulatorCartridgeController`, `IEmulatorJoystickController`) are registered pointing at the same VM instance - these are the contracts in `EmulatorExtensionContracts.cs` that MCP tools (`emulator_control`, `machines_control`) resolve per machine copy.
- `GetNavigationItems` uses a localization key (`Nav_GameBoy`), not a literal.
- The palette command is async (`CommandPaletteItem.Execute` is `Func<Task>`).
- The module must be listed in `src/WpfApp4/appsettings.json` under `App:Modules` (`"Assembly": "WpfApp4.Modules.GameBoy\\WpfApp4.Modules.GameBoy.dll"`) or the catalog never loads it.

## `GameBoyEmulatorSession` - the machine wrapper

`public sealed class GameBoyEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable`

- Owns a `GameBoyMachine` instance, guarded by a `Lock _sync`; every public member that touches the machine takes the lock (the raster view and debugger poll from the UI thread while the machine runs).
- Constants: `Clock = 4_194_304`, `FrameRate = 60`; `FrameWidth/FrameHeight` come from `GameBoyMachine`.
- Implements `IRasterMachineSession` (frames, profiles - here a single `dmg` profile, debugger memory access, `MaximumDebugAddress = 0xFFFF`, `CpuArchitecture` label), `IMediaHolder` (cartridge insert/eject, `MediaLocks.Register(this)` so two machine copies cannot hold the same file), `IWavRecordingSession` (via `WavStreamRecorder`).
- Save states: `GameBoySaveState` record + version constant (`SaveStateVersion = 1`, `MaxStateBytes = 16 MB`).
- Input: `HostGamepad` internal delegate set by the VM; keyboard/gamepad/remote button sets merged per frame.
- Injected dependency: only `ILocalizationService` (for profile names and error strings).

## `GameBoyViewModel` - derives the shared raster base

```csharp
public sealed partial class GameBoyViewModel : RasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler
{
    public GameBoyViewModel(GameBoyEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, GameBoyModule.ModuleId, "Nav_GameBoy", "0100")
```

- `RasterMachineViewModel` (Abstractions) provides: the frame buffer and render loop hooks, display options persisted per copy under `UserSettings.MachineDisplays["gameboy"]`, the `CpuMonitorViewModel` monitor card and workbench (built by `CreateCpuMonitor`, wired to the session's `IMachineDebugSession`), fullscreen via optional `IWindowFullscreenService? fullscreenService = null` (DI injects the real singleton; unit tests leave it null and get a private no-op instance), printout preview, gamepad handling.
- The VM adds only GameBoy specifics: held-key set for `IConsoleKeyHandler`, cartridge UI state (`CartridgeName`, `IsCartridgeInserted`), audio (`WinMmPcmPlayer(session.ReadAudioSamples, 44_100, "GameBoy-Audio")`), settings-change subscription.
- Overrides: `StateFileExtension => ".gbstate"`, `InputLabel`, `DebuggerButtonText` (all localization keys).

## View wiring - templates, not code

`Resources/GameBoyTemplates.xaml`:

```xml
<DataTemplate x:Key="GameBoySidePanel"> ... cartridge panel, binds {Binding Loc[GameBoy_*]} ... </DataTemplate>
<DataTemplate DataType="{x:Type vm:GameBoyViewModel}">
    <views:RasterMachineView Tag="{StaticResource GameBoySidePanel}" />
</DataTemplate>
```

The shared `RasterMachineView` (Abstractions/Views) renders frame, debugger, toolbar; the module supplies only its side panel as `Tag`. `Views/GameBoyView.xaml` is a placeholder kept for the project template. App.xaml.cs merges this dictionary at startup, so `ContentControl Content="{Binding CurrentViewModel}"` in MainWindow picks the template implicitly.

## Runtime flow for one machine copy

```
appsettings App:Modules -> ModuleCatalog loads WpfApp4.Modules.GameBoy.dll
  -> GameBoyModule.RegisterServices (scoped session + VM)
MachineInstances.FirstOrAdd / Add(moduleId)  -> new scope -> GameBoyEmulatorSession + GameBoyViewModel
  -> copy key "gameboy", "gameboy-2"...; display options restored from UserSettings.MachineDisplays[key]
Navigation: NavigateToAsync<GameBoyViewModel> (no MachineInstance param)
  -> MachineViewModelResolver.PrepareParameter -> FirstOrAdd -> Resolve -> MachineInstances.Open(scope)
Start page tile: appears because the VM implements IEmulatorRuntimeController
MCP: emulator_control / machines_control resolve IEmulatorRuntimeController per instanceId; UI never has a second control path
```

## Tests (`tests/Modules/WpfApp4.Modules.GameBoy.Tests`)

- VMs constructed manually: `new GameBoyViewModel(new GameBoyEmulatorSession(localization), settings, localization)`; optional services (`IGamepadInputService`, `IWindowFullscreenService`, `IPrintoutFullScreenService`) stay null by design - that is why they are optional with safe fallbacks.
- Module registration tests assert the scoped controller registrations exist (see `AppleLisaModuleTests` for the pattern).
- `InternalsVisibleTo Include="WpfApp4.Modules.GameBoy.Tests"` in the csproj for session internals.

## Gotchas learned the hard way

- `appsettings.json` listing is mandatory - a module without it silently does not load.
- Machine VM ctor params that DI should fill must be optional-with-default only for test convenience; every derived VM must thread them to `base(...)` or DI cannot inject the real service.
- The palette lambda, `RegisterCommands`, and any MCP path must use `NavigateToAsync` - sync `NavigateTo` no longer exists on `INavigationService`.
- A new user-facing feature must be reachable through `EmulatorExtensionContracts.cs` + MCP, not only through the UI (project rule from root AGENTS.md).
