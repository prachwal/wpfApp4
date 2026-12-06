# Analysis Follow-up Fixes Implementation Plan

> Execution: subagents on `haiku`, one task at a time, in order. Steps use `- [ ]`.

**Goal:** Fix the review findings for commits `bcb6d91..4c4470c`.

**Architecture:** Fix each cause in the shared place: one UI-thread hop for MCP emulator tools, one `FrameBlender` for all six emulators, cartridge state inside the Atari save state.

**Tech Stack:** .NET 10, WPF, CommunityToolkit.Mvvm, xUnit.

## Global Constraints

- Follow `AGENTS.md`. 0 warnings, 0 errors.
- UI strings go in `src/WpfApp4/Resources/Strings.resx` (en-US) and `Strings.pl.resx` (pl-PL).
- No new packages. No `git commit` (the user commits).
- Verify: `dotnet build WpfApp4.slnx --nologo -v minimal` then `dotnet test WpfApp4.slnx --no-build --nologo -v minimal`.

## Review Focus

- MCP calls with no `Application.Current` (unit tests) must still run inline.
- A rejected save state must leave RAM, chips and cartridges untouched.
- Releasing a normally typed letter must not clear the queued-text buffer.
- Redrawing the same frame version must not destroy the blend history.

---

### Task 1: MCP debugger and shortcuts

**Files:** `src/WpfApp4/Services/Mcp/McpServerHostedService.cs`, `src/Modules/WpfApp4.Modules.Kaypro/KayproModule.cs`, `src/Modules/WpfApp4.Modules.Atari800/Atari800Module.cs`, `tests/WpfApp4.Tests/McpServerTests.cs`, `tests/Modules/WpfApp4.Modules.Kaypro.Tests/KayproViewModelTests.cs`

- [ ] Test in `McpServerTests`: `ToolsList_EmulatorControlSchema_DeclaresDebuggerAndStateActions`. Call `tools/list`, take tool `emulator_control`. Assert the `action` enum contains `quicksave, quickload, save_state, load_state, debug_open, debug_close, debug_step, debug_bp_toggle, debug_bp_clear, debug_inspect`, and `inputSchema.properties` contains `address` and `count`. Run it, expect FAIL.
- [ ] Schema: add those enum values. Add `address` (integer, minimum 0, maximum 65535) and `count` (integer, minimum 1, maximum 64, default 10). Both `machineId` descriptions list `'c64', 'amstrad', 'msx', 'zxspectrum', 'kaypro', 'atari800'`.
- [ ] In `HandleEmulatorControl`, right after reading `addressArg`: if it has a value outside 0..0xFFFF, throw `ArgumentException("Parameter 'address' must be between 0 and 65535.")`. This must happen before the action runs.
- [ ] Threading (root cause of `debug_step` failing): run both emulator tools on the UI dispatcher. Do NOT edit the ViewModels. In the `HandleToolsCallAsync` switch use `"emulator_media" => await RunOnUiAsync(() => HandleEmulatorMedia(args), cancellationToken).ConfigureAwait(false)` and the same for `emulator_control`.

```csharp
private static async Task<object> RunOnUiAsync(Func<object> action, CancellationToken cancellationToken)
{
    Dispatcher? dispatcher = Application.Current?.Dispatcher;
    if (dispatcher is null || dispatcher.CheckAccess())
    {
        return action();
    }

    return await dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken);
}
```

- [ ] Shortcuts: in `KayproModule` (`"Ctrl+7"`, taken by Music) and `Atari800Module` (`"Ctrl+8"`, taken by Amstrad) pass `string.Empty` as the gesture. Update the Kaypro test assertion at `KayproViewModelTests.cs:124` to `string.Empty`.
- [ ] Run build and tests. Expected: all pass.

### Task 2: Atari save state and keyboard

**Files:** `src/Emulation/WpfApp4.Emu.Machines.Atari800/{AtariCartridge.cs,Atari800SaveState.cs}`, `src/Modules/WpfApp4.Modules.Atari800/{ViewModels/Atari800ViewModel.cs,Behaviors/AtariKeyboardBehavior.cs}`, `src/Modules/WpfApp4.Modules.Kaypro/ViewModels/KayproViewModel.cs`, Kaypro save state in `src/Emulation/WpfApp4.Emu.Machines.Kaypro/KayproSaveState.cs`, `tests/Modules/WpfApp4.Modules.Atari800.Tests/Atari800ViewModelTests.cs`

**Interfaces (produces):**

```csharp
public sealed record AtariCartridgeStateSnapshot(
    int Type, string RomSha256, int Bank, bool Enabled,
    bool CombinedBanks, int CombinedFirst, int CombinedSecond);

// added to IAtariCartridge (AtariRomCartridge is its only implementation)
AtariCartridgeStateSnapshot CaptureState();
void RestoreState(AtariCartridgeStateSnapshot state);
```

`RomSha256` = `Convert.ToHexString(SHA256.HashData(_rom))`.

- [ ] Tests first (use the synthetic-ROM helpers already in the test file):
  - `SaveState_RestoresCartridgeBank`: XEGS cartridge = `AtariCartridgeImage.Create(rom32k, "xegs", forcedType: 12)` where each 8 KB bank is filled with its index. Insert into an `Atari800Bus`, write 3 to `0xD500`, capture, write 0, restore; assert `bus.Read(0x8000) == 3`.
  - `SaveState_CartridgeMismatch_ThrowsAndLeavesRamUntouched`: capture with the cartridge, eject it, change a RAM byte, `Restore` throws `InvalidDataException`, the changed byte is still there.
  - `SaveState_WrongCpuName_ThrowsAndLeavesRamUntouched`: `state with { Cpu = state.Cpu with { CpuName = "x" } }` throws `ArgumentException`, changed RAM byte survives.
- [ ] `Atari800SaveState`: add trailing optional record parameters `AtariCartridgeStateSnapshot? LeftCartridge = null, AtariCartridgeStateSnapshot? RightCartridge = null`. Set `CurrentVersion = 2` (version 1 files have no cartridge data; the feature is unreleased, so rejecting them is fine). `Capture` fills them from `bus.LeftCartridge?.CaptureState()` / right.
- [ ] `Restore` order: (1) validate both slots: same presence, same `Type`, same `RomSha256`, else throw `InvalidDataException` naming the slot; (2) `cpu.Restore(Cpu)` moved to be the first mutation, since it throws on a wrong CPU name before changing anything; (3) the existing bus restore calls; (4) cartridge `RestoreState`; (5) the existing `SetIrq` block last.
- [ ] `Atari800ViewModel.LoadStateFromFile`: add `ArgumentException` to the catch filter. In `KayproViewModel.LoadStateFromFile` do the same, and in `KayproSaveState.Restore` make `cpu.Restore` the first mutation if it is not already (keep any interrupt-line update last).
- [ ] Keyboard: Ctrl+letter and Ctrl+digit must reach POKEY while the CRT has focus. Ctrl+K stays unhandled (app command palette). Add to `AtariKeyboardBehavior`:

```csharp
public static bool TryMapControlChord(Key key, out byte keyCode)
```

Maps `Key.A..Key.Z` (except `Key.K`) and `Key.D0..Key.D9` through `Atari800Keyboard.TryMapAscii`; false for everything else. In `OnPreviewKeyDown`, inside the existing Control branch (after `TryMapSpecialKey`): on success call `sink.SetKeyCode(keyCode, shiftHeld, control: true)`, remember the key in a `private static Key _heldControlKey`, set `e.Handled`. In `OnPreviewKeyUp`: release (`sink.SetKeyCode(null)`, reset field to `Key.None`) only when `key == _heldControlKey`; a normally typed letter must not call `SetKeyCode(null)`. Reset the field in `OnLostKeyboardFocus`.
- [ ] Test `TryMapControlChord_MapsLettersAndDigits_ButNotPaletteKey`: `Key.A` -> true, `0x3F`; `Key.D1` -> true, `0x1F`; `Key.K` and `Key.F1` -> false.
- [ ] Run build and tests. Expected: all pass.

### Task 2b: A rejected state must not switch the profile

**Files:** `src/Modules/WpfApp4.Modules.Atari800/Services/Atari800EmulatorSession.cs`, its test file. Check `KayproEmulatorSession.RestoreSaveState` for the same pattern and fix it the same way.

`RestoreSaveState` calls `SwitchProfileIfNeededUnsafe` (drops the machine and media) before `state.Restore` can reject the snapshot.

- [ ] Test `RejectedStateFromOtherProfile_KeepsCurrentMachine` (synthetic ROMs): on a session, capture a state, make it `with { ProfileId = <another profile id>, Cpu = state.Cpu with { CpuName = "x" } }`, call `RestoreSaveState`, assert it throws and that `SelectedProfile`, `TotalCycles` and `MountedCartridgePath` are unchanged and the machine is still initialized. Note that `ReconfigureWithRoms` sets custom ROMs, so check that the target profile can initialize with them (same OS ROM size).
- [ ] Before the switch, save `SelectedProfile`, `_built`, `MountedDiskPath`, `MountedCartridgePath`, `TotalCycles`. Wrap switch + initialize + `state.Restore` in try/catch; on any exception put those back, call `UpdateRomProbeStatus()`, and rethrow.

### Task 3: FrameBlender (screenshots and redraw)

**Files:** Create `src/WpfApp4.Abstractions/Services/FrameBlender.cs`, `tests/WpfApp4.Abstractions.Tests/FrameBlenderTests.cs`. Modify the six ViewModels: `Amstrad`, `Atari800`, `Emulator` (C64), `Kaypro`, `Msx`, `ZxSpectrum`. Use the same namespace as `PngFrameExporter`.

**Produces:**

```csharp
public sealed class FrameBlender
{
    public int PixelCount { get; }            // 0 when empty
    public bool HasFrame { get; }
    public void Push(ReadOnlySpan<uint> frame, long version);
    public void Compose(bool blend, Span<uint> destination);
    public void Reset();
}
```

Behaviour: keeps the last two distinct raw frames. `Push` with the same version as the last push only overwrites the latest frame and does not shift history. A new length clears history. `Compose` writes `PngFrameExporter.BlendFrames50(older, latest, destination)` when `blend` and two frames exist, else copies the latest.

- [ ] Tests: one frame -> compose returns it; two versions with blend -> equals `BlendFrames50(a, b)`; blend false -> b; pushing b again with the same version keeps the blend of a and b; `Reset` -> `HasFrame` false; size change -> no blending with the old frame.
- [ ] In each VM replace `_previousFrameBuffer` and `_hasPreviousFrame` with `private readonly FrameBlender _frameBlender = new();`. Every `_hasPreviousFrame = false` becomes `_frameBlender.Reset()`. In `PresentLatestFrameOnUi`: `Push(_uiFrameBuffer.AsSpan(0, pixelCount), _lastPresentedVersion)`, `Compose(EnableFrameBlending, _presentFrameBuffer.AsSpan(0, pixelCount))`, then the existing phosphor filter and bitmap write unchanged.
- [ ] `SaveScreenshotToFile` in all six: keep getting `pixels, w, h` from the session as today; if `_frameBlender.PixelCount == w * h`, call `_frameBlender.Compose(EnableFrameBlending, pixels.AsSpan(0, w * h))` so the PNG equals the screen; then apply the phosphor filter as that VM already does and save. Read each method first; they differ.
- [ ] All six must redraw when blending is toggled while paused: `OnEnableFrameBlendingChanged` does the same as that VM's `OnPhosphorModeChanged` redraw (`_lastPresentedVersion = -1;` then present on the UI). Amstrad, Msx, ZxSpectrum and Kaypro currently lack this. The re-copied frame keeps its version, so history survives.
- [ ] Run build and tests, including the existing `Atari800ViewModel_FrameBlending_DefaultsTrueAndBlendsConsecutiveFrames`.

### Task 4: Localization

**Files:** `src/WpfApp4.Abstractions/Controls/Z80DebuggerPanel.xaml`, the five emulator views with a debugger toggle, `Atari800View.xaml`, `Atari800ViewModel.cs`, `KayproViewModel.cs`, both `Strings*.resx`.

- [ ] Replace every hardcoded user-facing string with a key, using the binding pattern already used by neighbouring localized text in the same file. Reuse an existing key when its en-US text matches.
- [ ] Scope: `Step`, `Frame`, `Clr`, `Go`, `Debug Z80`, `Debug 6502`; in `Atari800View.xaml` all remaining literal `Text`/`Content`/`Header`/`ToolTip` (for example `Console Keys (GTIA)`, `Atari 810 SIO Drive D1: (.atr)`, `Insert ATR`, `Cartridge Slot (.car / .rom)`, `F5 Save`); the dialog `Title`s in `Atari800ViewModel.cs` and `KayproViewModel.cs`; audio badge texts in those two ViewModels. Key prefixes: `Debugger_`, `Atari800_`, `Kaypro_`. Dialog file filters and hardware names alone may stay.
- [ ] Every new key exists in both resx files with a real Polish translation.
- [ ] Run build and tests. Fix any test that asserted a replaced literal.
