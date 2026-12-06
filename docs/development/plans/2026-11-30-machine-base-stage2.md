# Shared Machine Base (stage 2) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development.

**Goal:** The screen, screenshots, WAV recording, debugger and save-state flow of all 13 machines live in `MachineViewModelBase`, with no change in behaviour.

**Architecture:** `MachineViewModelBase` grows in partial files (`.Screen.cs`, `.Recording.cs`, `.Debugging.cs`, `.States.cs`). A machine keeps only what its hardware needs, expressed as hooks. `RasterMachineViewModel` uses the same members.

**Spec:** `docs/development/specs/2026-11-30-machine-base-design.md` (stage 2).

## Global Constraints
- Refactor. **Behaviour must not change**, except where a task says so explicitly. No XAML edits: every bound property and command name stays (`ScreenImage`, `ShowScanlines`, `EnableFrameBlending`, `PhosphorMode`, `IsRecordingWav`, `ShowDebugger`, `HasQuickSave`, `ToggleWavRecordingCommand`, `CaptureScreenshotCommand`, `QuickSaveCommand`, `QuickLoadCommand`, `SaveStateFileCommand`, `LoadStateFileCommand`).
- Build: **0 warnings, 0 errors** (`dotnet build WpfApp4.slnx --nologo -v minimal`).
- **Never edit or weaken an existing test assertion.** Test edits only for compile reasons caused by a move; report each one. If a test fails, fix the product code or report BLOCKED.
- Files are CRLF with Polish and symbol characters: edit with the Edit tool, keep encoding. Polish comments stay.
- No new packages. No ROM files. Do not push. Stay on branch `refactor/machine-base`.
- Run `dotnet test` per project, in the foreground, with `DOTNET_CLI_UI_LANGUAGE=en`; the whole suite is too slow.
- Commit trailer: `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`
- A machine that differs from the others keeps its difference through a hook. If no hook fits, report BLOCKED; do not flatten the difference.

## Review Focus
1. Pictures must keep their shape: C64 square pixels, the others 4:3; the CPC green monitor is done by its session, so the base must not tint green again there.
2. Changing a display option during construction or syncing must not draw early or persist anything.
3. A screenshot must look like the screen (blending and phosphor), raster machines without blending as before.
4. Quick save and load must keep each machine's refusal reasons and error messages.
5. The debugger of a Z80 machine must keep its own view model and refresh calls.

---

### Task 1: Shared screen in the base; raster machines use it

**Files:** Create `src/WpfApp4.Abstractions/ViewModels/MachineViewModelBase.Screen.cs`; modify `RasterMachineViewModel.cs` (and subclasses only if the compiler requires it); modify `tests/WpfApp4.Abstractions.Tests/MachineViewModelBaseTests.cs` (the fakes need the two new abstract members).

**Interfaces - Produces** (Task 2 depends on these names):

```csharp
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>The picture of a machine: blending, phosphor filter, the bitmap on screen and the frame for screenshots.</summary>
public abstract partial class MachineViewModelBase
{
    private readonly FrameBlender _frameBlender = new();
    private uint[] _publishedFrame = [];
    private uint[] _presentFrame = [];
    private WriteableBitmap? _screenBitmap;
    private long _presentedVersion = -1;
    private bool _initializingDisplay;

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; }

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; }

    /// <summary>Copies the newest frame when it is newer than <paramref name="version"/>, and updates the version.</summary>
    protected abstract bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height);

    /// <summary>A private copy of the newest frame, for a screenshot.</summary>
    protected abstract bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height);

    /// <summary>False shows the picture with the 4:3 shape of the CRT; true keeps pixels square.</summary>
    protected virtual bool HasSquarePixels => false;

    /// <summary>False for a phosphor mode that the machine already produces itself.</summary>
    protected virtual bool FiltersPhosphor(MonitorPhosphorMode mode) => true;

    /// <summary>Whether a screenshot gets the same frame blending as the screen.</summary>
    protected virtual bool BlendsScreenshots => true;

    /// <summary>A display option changed (not raised by <see cref="InitializeDisplayOptions"/>).</summary>
    protected virtual void OnDisplayOptionChanged(string propertyName)
    {
        if (propertyName is nameof(PhosphorMode) or nameof(EnableFrameBlending))
        {
            RedrawScreen();
        }
    }

    /// <summary>Sets the options a machine starts with, without drawing.</summary>
    protected void InitializeDisplayOptions(bool frameBlending, MonitorPhosphorMode phosphorMode)
    {
        _initializingDisplay = true;
        EnableFrameBlending = frameBlending;
        PhosphorMode = phosphorMode;
        _initializingDisplay = false;
    }

    /// <summary>The next present draws the current frame again.</summary>
    protected void InvalidateFrame() => _presentedVersion = -1;

    /// <summary>For a machine that was reset or replaced: also forget the blended history.</summary>
    protected void ResetFrameHistory()
    {
        _presentedVersion = -1;
        _frameBlender.Reset();
    }

    /// <summary>Also drop the bitmap, so that the next frame makes a new one.</summary>
    protected void DiscardScreen()
    {
        _screenBitmap = null;
        ResetFrameHistory();
    }

    /// <summary>For power off: nothing stays on screen.</summary>
    protected void ClearScreen()
    {
        ScreenImage = null;
        DiscardScreen();
    }

    protected void RedrawScreen()
    {
        InvalidateFrame();
        DispatchUi(PresentFrame);
    }

    /// <summary>Draws the newest frame. UI thread only.</summary>
    protected void PresentFrame()
    {
        if (!IsPoweredOn || !TryCopyPublishedFrame(ref _presentedVersion, ref _publishedFrame, out int width, out int height))
        {
            return;
        }

        int pixelCount = width * height;
        if (_presentFrame.Length != pixelCount)
        {
            _presentFrame = new uint[pixelCount];
        }

        _frameBlender.Push(_publishedFrame.AsSpan(0, pixelCount), _presentedVersion);
        _frameBlender.Compose(EnableFrameBlending, _presentFrame.AsSpan(0, pixelCount));
        ApplyPhosphor(_presentFrame.AsSpan(0, pixelCount));

        if (_screenBitmap is null || _screenBitmap.PixelWidth != width || _screenBitmap.PixelHeight != height)
        {
            // The vertical DPI gives the picture its shape at no cost in processor time.
            double dpiY = HasSquarePixels ? 96.0 : 96.0 * (height * 4.0) / (width * 3.0);
            _screenBitmap = new WriteableBitmap(width, height, 96.0, dpiY, PixelFormats.Bgra32, null);
            ScreenImage = _screenBitmap;
        }

        _screenBitmap.WritePixels(new Int32Rect(0, 0, width, height), _presentFrame, width * 4, 0);
    }

    /// <summary>The frame as the screen shows it, ready to be saved.</summary>
    protected bool TryComposeScreenshot(out uint[] pixels, out int width, out int height)
    {
        if (!TryCopyFrameForCapture(out pixels, out width, out height))
        {
            return false;
        }

        int pixelCount = width * height;
        if (BlendsScreenshots && _frameBlender.PixelCount == pixelCount)
        {
            _frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, pixelCount));
        }

        ApplyPhosphor(pixels.AsSpan(0, pixelCount));
        return true;
    }

    private void ApplyPhosphor(Span<uint> pixels)
    {
        if (FiltersPhosphor(PhosphorMode))
        {
            PngFrameExporter.ApplyPhosphorFilter(pixels, PhosphorMode);
        }
    }

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value) => RaiseDisplayOptionChanged(nameof(PhosphorMode));

    partial void OnEnableFrameBlendingChanged(bool value) => RaiseDisplayOptionChanged(nameof(EnableFrameBlending));

    partial void OnShowScanlinesChanged(bool value) => RaiseDisplayOptionChanged(nameof(ShowScanlines));

    private void RaiseDisplayOptionChanged(string propertyName)
    {
        if (!_initializingDisplay)
        {
            OnDisplayOptionChanged(propertyName);
        }
    }
}
```

- [ ] Step 1: create the file as above (change only what compiler/analyzers force, and report it).
- [ ] Step 2: `RasterMachineViewModel`: delete its own `ScreenImage`, `ShowScanlines`, `EnableFrameBlending`, `PhosphorMode`, `_frameBlender`, `_bitmap`, `_renderedVersion`, its `On...Changed` partials for these. Call `InitializeDisplayOptions(true, MonitorPhosphorMode.Color)` in its constructor. Implement `TryCopyPublishedFrame` with `_session.TryRender(ref version, _frame)` (destination = `_frame`, size = session frame size) and `TryCopyFrameForCapture` as the old screenshot code did (new buffer, `version = -1`, same return behaviour as before: the old code ignored the result of `TryRender`). `BlendsScreenshots => false` (the old raster screenshot did not blend). `Present()` stays as a `protected` method that calls `PresentFrame()`, so subclasses compile unchanged. Old `Redraw()` becomes `InvalidateFrame(); Present();` (synchronous, as before - do NOT use `RedrawScreen` there) and `OnDisplayOptionChanged` calls it for phosphor and blending. `PowerOn` override: old calls map to `ResetFrameHistory`/`DiscardScreen`; `PowerOff` to `ClearScreen`; keep the order of the other statements.
- [ ] Step 3: Add to the abstractions tests: `Screenshot_UsesThePhosphorFilterOnlyWhenTheMachineWantsIt` using a fake whose `TryCopyFrameForCapture` returns one white pixel and whose `FiltersPhosphor` returns false for `Green`; assert the pixel is unchanged for Green and changed for Amber (expose `TryComposeScreenshot` through the fake). And `InitializingDisplayOptions_DrawsNothing`: the fake counts `OnDisplayOptionChanged`; after `InitializeDisplayOptions` it is 0; after setting `PhosphorMode` it is 1.
- [ ] Step 4: Build 0/0. Tests: `WpfApp4.Abstractions.Tests`, `WpfApp4.Modules.{Console6502,Apple1,Cpm,Trs80,Vic20,Plus4,Pet}.Tests`, `WpfApp4.Tests`. The six standalone view models also derive from the base: give them temporary `new`/override members only if needed to compile - if that is needed, instead do Task 1 and Task 2 in separate commits but report it.
- Note: the six standalone view models declare the same four properties, which would hide the base ones (warning CS0108) and they lack the two abstract members. Therefore Task 1 and Task 2 are dispatched together as one agent, with two commits where each builds is NOT required between them; the build must be 0/0 after the second.

### Task 2: The six standalone machines use the shared screen

**Files:** the six view models (Amstrad, Atari800, Emulator (C64), Kaypro, Msx, ZxSpectrum).

- Delete `ScreenImage`, `ShowScanlines`, `EnableFrameBlending`, `PhosphorMode` properties, `_frameBlender`, `_uiFrameBuffer`, `_presentFrameBuffer`, `_screenBitmap`, `_lastPresentedVersion`, `PresentLatestFrameOnUi`.
- `TryCopyPublishedFrame` => the session's method of the same name. `TryCopyFrameForCapture` => the session's `TryCopyLatestFrameForCapture` / `TryCopyLatestFrame` / `TryGetLatestFrame`.
- `PresentLatestFrameOnUi` calls become `PresentFrame`. Map each old statement group exactly: only `_lastPresentedVersion = -1` => `InvalidateFrame()`; with `_frameBlender.Reset()` => `ResetFrameHistory()`; with `_screenBitmap = null` too => `DiscardScreen()`; with `ScreenImage = null` => `ClearScreen()`. A `_frameBlender.Reset()` alone => `ResetFrameHistory()` only if the next statement invalidates anyway; otherwise report it.
- `_screenBitmap = null` without a blender reset anywhere: report it.
- `HasSquarePixels => true` for C64 only. `FiltersPhosphor` for Amstrad: only `Amber` or `Monochrome`.
- Initial values: keep each machine's (some initialisers on the old properties, some constructor assignments under `_isSyncing`). Use `InitializeDisplayOptions` for the old initialiser values, before any code that reads them.
- `On...Changed` partials move into `protected override void OnDisplayOptionChanged(string propertyName)`; keep each machine's guard (`_isSyncing`), its extra work (CPC syncs `GreenMonitor`) and whether it presented directly or through `DispatchUi` (C64: phosphor directly, blending dispatched; CPC: both directly). `ShowScanlines` had no handler: do nothing for it.
- `SaveScreenshotToFile` keeps each machine's argument checks, error handling and status text; only the compose part becomes `TryComposeScreenshot`. The old ZX/MSX/Kaypro/Atari versions may differ in `catch` and status: keep them.
- [ ] Build 0/0. Tests: `WpfApp4.Modules.{Amstrad,Atari800,Emulator,Kaypro,Msx,ZxSpectrum}.Tests`, `WpfApp4.Tests`, with the same counts as before.

### Task 3: WAV recording

**Files:** create `MachineViewModelBase.Recording.cs` and `src/WpfApp4.Abstractions/Services/IWavRecordingSession.cs` (`bool IsRecordingWav { get; } void StartWavRecording(string filePath); string? StopWavRecording();`); the six sessions implement it; the six view models; `RasterMachineViewModel` and `CbmViewModel`.

**Produces:** in the base: `[ObservableProperty] bool IsRecordingWav`; `protected virtual IWavRecordingSession? WavSession => null`; `public virtual bool StartWavRecording(string filePath)`; `public virtual string? StopWavRecording()`; hooks `protected virtual void OnWavStarted(string filePath)`, `OnWavStopped(string? filePath)`, `OnWavFailed(Exception exception, string filePath)`; `protected virtual (string Title, string FileName, string InitialDirectory, string Filter)? DescribeWavDialog() => null`; `[RelayCommand] ToggleWavRecording` (stops if recording; else shows a `SaveFileDialog` from the description).
- Base `StartWavRecording`: false for a blank path or no session; calls the session; `IsRecordingWav = session.IsRecordingWav`; `OnWavStarted`; returns `IsRecordingWav`. It catches `IOException`, `UnauthorizedAccessException`, `ArgumentException`, `NotSupportedException`, refreshes `IsRecordingWav` and calls `OnWavFailed`, returning false. **Allowed behaviour change:** machines that did not catch these now report instead of crashing.
- Each machine keeps its status texts (ZX uses its `Report(ZxError...)`), dialog title, file name pattern, filter, `DefaultExt` if it had one (set `DefaultExt = ".wav"` for all: allowed change).
- `RasterMachineViewModel`/`CbmViewModel`: `IsRecordingWav` becomes the base property; CBM sets it where it used to raise `OnPropertyChanged(nameof(IsRecordingWav))`; CBM keeps its own overrides of Start/Stop.
- [ ] Build 0/0, tests as Task 2 plus the raster module tests. Add one base test: a fake session that throws `IOException` from `StartWavRecording` gives false, not recording, `OnWavFailed` called.

### Task 4: Debugger

**Files:** create `MachineViewModelBase.Debugging.cs`, `src/WpfApp4.Abstractions/Services/IMachineDebugSession.cs`; sessions, view models, `IRasterMachineSession`.

**Produces:** `IMachineDebugSession` with the members the sessions already have: `bool EnsureInitialized()`, `IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()`, `byte[] ReadMemory(ushort address, int length)`, `string DisassembleAt(ushort address, int instructionCount)`, `bool ToggleBreakpoint(ushort address)`, `void ClearBreakpoints()`, `IReadOnlyList<ushort> GetBreakpoints()`. First list the real signatures of all six sessions and of `IRasterMachineSession`; if one differs, adapt in the session by explicit interface implementation, never by changing what callers get. In the base: `protected virtual IMachineDebugSession? DebugSession => null`, `[ObservableProperty] bool ShowDebugger`, `public bool IsDebuggerOpen` (get/set ShowDebugger), public `ReadRegisters`, `ReadMemory`, `DisassembleAt`, `ToggleBreakpoint`, `ClearBreakpoints`, `GetBreakpoints`, and `protected abstract void RefreshDebugger()` (each machine refreshes its own debugger view model; the base calls it after toggle/clear only if `ShowDebugger`).
- A machine whose method does more or less than "ensure initialised, call the session" (for example it returns empty when not initialised instead of ensuring) keeps that by overriding a `virtual` member. `StepInstruction` stays per machine.
- Raster: today it does not call `EnsureInitialized`: give `IRasterMachineSession` a default `bool EnsureInitialized() => true`.
- Move `OnShowDebuggerChanged` partials into a `protected virtual void OnShowDebuggerChanged...` hook named `OnDebuggerVisibilityChanged()` (default: `RefreshDebugger()` when shown), keeping each machine's old body.
- Profiles: add only `protected static T? FindProfile<T>(IEnumerable<T> profiles, string id, Func<T, string> idOf) where T : class` and use it in the `SelectProfile` methods that have exactly that lookup.
- [ ] Build 0/0 and all module tests of the 13 machines plus `WpfApp4.Tests`.

### Task 5: Save states

**Files:** create `MachineViewModelBase.States.cs`; the six view models and `RasterMachineViewModel`.

First compare all seven implementations of `QuickSave`, `QuickLoad`, `SaveStateToFile`, `LoadStateFromFile`, `SaveStateFile`, `LoadStateFile` and write the comparison table into your report BEFORE editing.
**Produces:** in the base: `[ObservableProperty][NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))] bool HasQuickSave`; `private object? _quickState`; commands `QuickSave`, `QuickLoad`, `SaveStateFile`, `LoadStateFile`; public methods `QuickSaveState()`, `QuickLoadState()`, `SaveStateToFile(string)`, `LoadStateFromFile(string)` returning bool; hooks:
`protected virtual bool CanUseState(StateOperation operation, string? filePath)` (all the old guard checks, including C64 refusal reasons), `protected abstract object CaptureQuickState()`, `protected abstract void RestoreQuickState(object state)`, `protected abstract byte[] SerializeState(string filePath)`, `protected abstract void RestoreStateBytes(string filePath, byte[] data)`, `protected virtual void AfterStateRestored()`, `protected abstract void OnStateSucceeded(StateOperation operation, string? filePath)`, `protected virtual bool TryReportStateFailure(StateOperation operation, Exception exception, string? filePath) => false` (false rethrows), `protected virtual (string Title, string FileName, string InitialDirectory, string Filter, string DefaultExt)? DescribeStateDialog(bool saving)`. `enum StateOperation { QuickSave, QuickLoad, SaveFile, LoadFile }`.
- Each machine's `IEmulatorStateController` implementation forwards to the base methods.
- Per machine keep: which exceptions are caught per operation (the filter lives in `TryReportStateFailure`), the order of post-restore statements, creating the target directory (all that did it keep doing it), and the texts.
- [ ] Build 0/0 and all module tests of the 13 machines plus `WpfApp4.Tests`, same counts as before. Add base tests with a fake: failed guard saves nothing; quick load without a quick save returns false; a reported failure returns false and keeps the quick state; an unreported exception propagates.

### Task 6: Verification and docs (controller)
Full rebuild 0/0, full suite, checklist validate; isolated 13-machine harness (screen composes for every machine, screenshot saved, quick save/load round trip, debugger reads registers); live check through MCP if the app is free; update the spec and `docs/import/new-machine-pattern.md`.
