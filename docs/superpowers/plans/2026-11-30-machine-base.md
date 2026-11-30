# Shared Machine Base (stage 1) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** All 13 emulated machines run their power/run lifecycle, emulation thread and audio player from one shared implementation, with no change in behaviour.

**Architecture:** A new `MachineViewModelBase` in `WpfApp4.Abstractions` owns power state, the emulation thread, frame pacing, the present timer and disposal. The six standalone view models derive from it; `RasterMachineViewModel` (7 more machines) derives from it too. One `WinMmAudioStreamPlayer` replaces six copies.

**Tech Stack:** .NET 10, WPF, CommunityToolkit.Mvvm, xUnit 2.9.3.

**Spec:** `docs/superpowers/specs/2026-11-30-machine-base-design.md`

## Global Constraints
- This is a refactor. **Behaviour must not change.** No XAML edits. No new features. No background running yet.
- Public command and property names bound by XAML stay: `TogglePowerCommand`, `ToggleRunPauseCommand`, `ResetMachineCommand`, `IsPoweredOn`, `IsRunning`.
- Zero code-behind. `[LoggerMessage]` for logging. No new NuGet packages.
- Build must finish with **0 warnings and 0 errors**: `dotnet build WpfApp4.slnx --nologo -v minimal`.
- **Never edit or weaken an existing test assertion.** The only allowed test edits are type renames and `using` lines caused by moving the audio player. If an existing test fails, fix the product code. If you cannot, stop and report BLOCKED.
- Files are CRLF in the working copy. Keep each file's encoding and line endings. Polish comments stay Polish; do not corrupt non-ASCII characters (`•`, `ł`). Do not rewrite files through tools that change encoding.
- Never add ROM files. Do not push. Do not touch `main`. Stay on branch `refactor/machine-base`.
- Run tests with `DOTNET_CLI_UI_LANGUAGE=en`. The full suite takes more than 10 minutes: run only the test projects named in your task, in the foreground.
- Commit message trailer: `Co-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>`
- Report what you actually ran and its real output. If a step was skipped, say so.

## Review Focus
1. Leaving a machine view must still stop its thread and audio; returning must resume it. Pinned in Task 2.
2. Power off must leave no running thread; power on must not start a second thread. Pinned in Task 2.
3. A breakpoint must stop stepping until `Start`. Pinned in Task 2.
4. Frame period must stay per machine and exact (no integer-fps rounding for the six). Checked in review of Tasks 3-6.
5. C64 boot splash and ZX Microdrive flush on power off must survive. Existing module tests plus review.

---

### Task 1: One shared WinMM audio player

**Files:**
- Create: `src/WpfApp4.Abstractions/Services/WinMmAudioStreamPlayer.cs` (namespace `WpfApp4.Services`), moved from `src/Modules/WpfApp4.Modules.ZxSpectrum/Services/WinMmZxAudioPlayer.cs`
- Delete: `WinMmCpcAudioPlayer.cs` (Amstrad), `WinMmAtariAudioPlayer.cs` (Atari800), `WinMmKayproAudioPlayer.cs` (Kaypro), `WinMmMsxAudioPlayer.cs` (Msx), `WinMmZxAudioPlayer.cs` (ZxSpectrum), `WinMmAudioStreamPlayer.cs` (Emulator), all under each module's `Services/`
- Modify: the six `*ViewModel.cs` that construct a player; the tests in `tests/Modules/` for Amstrad, Emulator, Msx, ZxSpectrum that name the old classes
- Do NOT touch `WinMmMusicStreamPlayer.cs` (Music module).

**Interfaces — Produces:**
`public sealed class WinMmAudioStreamPlayer : IDisposable` with constructor `(Func<Span<short>, int> readSamples, int sampleRate = 44_100, string threadName = "Emulator-Audio")`. `WaveMapper`, `ResolveDeviceId` and `ApplyVolume` become `public` (module tests call them). Every other member keeps its signature. Use `private readonly Lock _stateLock = new();`.

- [ ] **Step 1:** Confirm the copies are equivalent before deleting: diff each against the Zx one. Expected differences only: class name, namespace, comments, thread name, `object` vs `Lock`, `_ =` before `Join`. Any other difference: STOP and report it.
- [ ] **Step 2:** Create the shared class. Keep thread names per machine by passing: `"C64-SidAudio"`, `"CPC-AyAudio"`, `"Atari800-Audio"`, `"Kaypro-Audio"`, `"MSX-AyAudio"`, `"ZX-Audio"`.
- [ ] **Step 3:** Update the six view models and the tests (rename types only); delete the six old files.
- [ ] **Step 4:** Build (0/0). Run `dotnet test` for `WpfApp4.Modules.{Amstrad,Atari800,Emulator,Kaypro,Msx,ZxSpectrum}.Tests`. All pass.
- [ ] **Step 5:** Commit `refactor: share one WinMM audio player between the machines`.

---

### Task 2: `MachineViewModelBase` and its tests

**Files:**
- Create: `src/WpfApp4.Abstractions/ViewModels/MachineViewModelBase.cs`
- Create: `tests/WpfApp4.Abstractions.Tests/MachineViewModelBaseTests.cs`

**Interfaces — Produces:** the class below. Tasks 3-7 depend on these exact names.

- [ ] **Step 1: Write the class** exactly as follows (adjust only what the compiler or analyzers require, and report any change):

```csharp
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels;

/// <summary>
/// The lifecycle every emulated machine shares: power, run and pause, the emulation thread with its frame pacing,
/// the UI present timer and disposal. A machine supplies one frame step, its exact frame period and the hooks.
/// </summary>
public abstract partial class MachineViewModelBase : ViewModelBase, IDisposable
{
    private readonly DispatcherTimer? _presentTimer;
    private CancellationTokenSource? _loopCancellation;
    private Thread? _loopThread;
    private volatile bool _runRequested;
    private volatile bool _unlimited;
    private long _framesCompleted;

    /// <param name="presentDispatcher">The UI dispatcher that drives <see cref="OnPresentTick"/>; null in tests without one.</param>
    protected MachineViewModelBase(Dispatcher? presentDispatcher)
    {
        if (presentDispatcher is not null)
        {
            _presentTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, PresentTimerTick, presentDispatcher);
            _presentTimer.Stop();
        }
    }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>True while the loop should step frames. A paused machine keeps its thread.</summary>
    protected bool IsRunRequested => _runRequested;

    protected bool IsUnlimited
    {
        get => _unlimited;
        set => _unlimited = value;
    }

    protected bool IsLoopActive => _loopThread is not null;

    protected bool HasPresentTimer => _presentTimer is not null;

    protected bool IsDisposed { get; private set; }

    protected long FramesCompleted => Interlocked.Read(ref _framesCompleted);

    protected void CountFrame() => _ = Interlocked.Increment(ref _framesCompleted);

    // ----- what a machine supplies -----

    protected abstract string LoopThreadName { get; }

    /// <summary>The machine's exact frame period, read every frame (a region change alters it while the loop runs).</summary>
    protected abstract double FramePeriodSeconds { get; }

    /// <summary>Runs one frame on the emulation thread. True when a breakpoint was hit.</summary>
    protected abstract bool StepLoopFrame();

    /// <summary>False while there is nothing to step, for example before the ROMs are loaded.</summary>
    protected virtual bool CanStepFrame => true;

    /// <summary>Runs on the emulation thread before the first frame. False ends the loop.</summary>
    protected virtual bool PrepareLoop(CancellationToken cancellationToken) => true;

    /// <summary>Runs on the emulation thread after the loop stopped stepping because of a breakpoint.</summary>
    protected virtual void OnBreakpointHit()
    {
    }

    /// <summary>True: high priority thread with a spin wait for the last 2 ms, as sound needs. False: a plain timed wait.</summary>
    protected virtual bool UsesPreciseTiming => true;

    protected virtual void StartAudio()
    {
    }

    protected virtual void StopAudio()
    {
    }

    protected virtual void SetAudioPaused(bool paused)
    {
    }

    /// <summary>Called on the UI thread about 60 times a second while the present timer runs.</summary>
    protected virtual void OnPresentTick()
    {
    }

    /// <summary>Rebuilds or resets the machine and clears the screen for a power on.</summary>
    protected virtual void OnPoweringOn()
    {
    }

    /// <summary>Clears the screen and saves what must survive, after the loop has stopped.</summary>
    protected virtual void OnPoweredOff()
    {
    }

    /// <summary>Releases machine resources. Runs once, after the present timer stopped and before the loop is stopped.</summary>
    protected virtual void OnDisposing()
    {
    }

    // ----- lifecycle -----

    public override void OnNavigatedTo()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        IsRunning = true;
        _runRequested = true;
        BeginRun();
    }

    public override void OnNavigatedFrom()
    {
        _presentTimer?.Stop();
        StopAudio();
        StopLoop();
        IsRunning = false;
    }

    public virtual bool PowerOn()
    {
        IsPoweredOn = true;
        IsRunning = true;
        _runRequested = true;
        OnPoweringOn();

        // Without a dispatcher (unit tests) the machine is stepped explicitly.
        if (HasPresentTimer)
        {
            BeginRun();
        }

        return true;
    }

    public virtual bool PowerOff()
    {
        IsPoweredOn = false;
        IsRunning = false;
        _runRequested = false;
        DispatchUi(StopPresentTimer);
        StopAudio();
        StopLoop();
        OnPoweredOff();
        return true;
    }

    public virtual bool Start()
    {
        if (!IsPoweredOn)
        {
            return PowerOn();
        }

        IsRunning = true;
        _runRequested = true;
        SetAudioPaused(IsUnlimited);
        return true;
    }

    public virtual bool Stop()
    {
        if (!IsPoweredOn)
        {
            return true;
        }

        IsRunning = false;
        _runRequested = false;
        SetAudioPaused(true);
        return true;
    }

    /// <summary>Starts audio, the emulation thread and the present timer. Safe to call while they already run.</summary>
    protected void BeginRun()
    {
        SetAudioPaused(IsUnlimited);
        StartAudio();
        StartLoop();
        DispatchUi(StartPresentTimer);
    }

    /// <summary>Marks the machine as running again without touching audio or the thread.</summary>
    protected void RequestRun()
    {
        IsRunning = true;
        _runRequested = true;
    }

    protected void StartPresentTimer() => _presentTimer?.Start();

    protected void StopPresentTimer() => _presentTimer?.Stop();

    protected static void DispatchUi(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Dispatcher? uiDispatcher = Application.Current?.Dispatcher;
        if (uiDispatcher is null || uiDispatcher.CheckAccess())
        {
            action();
        }
        else if (!uiDispatcher.HasShutdownStarted)
        {
            _ = uiDispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
    }

    [RelayCommand]
    private void TogglePower() => _ = IsPoweredOn ? PowerOff() : PowerOn();

    [RelayCommand]
    private void ToggleRunPause()
    {
        if (!IsPoweredOn)
        {
            _ = PowerOn();
            return;
        }

        _ = IsRunning ? Stop() : Start();
    }

    // ----- emulation thread -----

    protected void StartLoop()
    {
        if (_loopThread is not null)
        {
            return;
        }

        CancellationTokenSource cancellation = new();
        _loopCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        Thread thread = new(() => RunLoop(token))
        {
            Name = LoopThreadName,
            IsBackground = true,
            Priority = UsesPreciseTiming ? ThreadPriority.AboveNormal : ThreadPriority.Normal,
        };
        _loopThread = thread;
        thread.Start();
    }

    protected void StopLoop()
    {
        _runRequested = false;
        CancellationTokenSource? cancellation = _loopCancellation;
        Thread? thread = _loopThread;
        _loopCancellation = null;
        _loopThread = null;

        if (cancellation is null)
        {
            return;
        }

        cancellation.Cancel();
        if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
        {
            _ = thread.Join(millisecondsTimeout: 400);
        }

        cancellation.Dispose();
    }

    private void RunLoop(CancellationToken token)
    {
        try
        {
            // Taken once: after Dispose of the source, the handle of this token must not be asked for again.
            WaitHandle cancelled = token.WaitHandle;
            if (!PrepareLoop(token))
            {
                return;
            }

            long next = Stopwatch.GetTimestamp();
            while (!token.IsCancellationRequested)
            {
                if (!_runRequested || !CanStepFrame)
                {
                    _ = cancelled.WaitOne(16);
                    next = Stopwatch.GetTimestamp();
                    continue;
                }

                bool breakpoint = StepLoopFrame();
                CountFrame();
                if (breakpoint)
                {
                    _runRequested = false;
                    OnBreakpointHit();
                    next = Stopwatch.GetTimestamp();
                    continue;
                }

                if (_unlimited)
                {
                    next = Stopwatch.GetTimestamp();
                    continue;
                }

                long period = (long)Math.Round(Stopwatch.Frequency * FramePeriodSeconds);
                next += period;
                WaitUntil(next, period, cancelled, token);
                if (next - Stopwatch.GetTimestamp() < -period * (UsesPreciseTiming ? 3 : 4))
                {
                    next = Stopwatch.GetTimestamp(); // after a sleep of the host, do not run flat out to catch up
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException) when (token.IsCancellationRequested)
        {
        }
    }

    private void WaitUntil(long deadline, long period, WaitHandle cancelled, CancellationToken token)
    {
        long remaining = deadline - Stopwatch.GetTimestamp();
        if (remaining <= 0 || period <= 0)
        {
            return;
        }

        if (!UsesPreciseTiming)
        {
            _ = cancelled.WaitOne(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
            return;
        }

        double remainingMs = remaining * 1000.0 / Stopwatch.Frequency;
        if (remainingMs > 2.5)
        {
            Thread.Sleep((int)(remainingMs - 2.0));
        }

        while (!token.IsCancellationRequested && !_unlimited && Stopwatch.GetTimestamp() < deadline)
        {
            Thread.SpinWait(40);
        }
    }

    private void PresentTimerTick(object? sender, EventArgs e) => OnPresentTick();

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (IsDisposed || !disposing)
        {
            return;
        }

        IsDisposed = true;
        _presentTimer?.Stop();
        OnDisposing();
        StopLoop();
    }
}
```

- [ ] **Step 2: Write the tests** with a private fake subclass `FakeMachine(Action? onStep)` : `MachineViewModelBase(null)`, `Title => "fake"`, `LoopThreadName => "fake-loop"`, `FramePeriodSeconds => 0.001`. It counts calls of every hook into a `List<string> Calls`, `StepLoopFrame` increments `int Steps` and returns `volatile bool Break`; it exposes `Frames => FramesCompleted`, `LoopActive => IsLoopActive`. Wait for thread effects with `SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5))` and assert it returned true. Dispose every fake.
  - `NewMachine_IsPoweredOnButNotRunning_AndHasNoThread`: `IsPoweredOn` true, `IsRunning` false, `LoopActive` false.
  - `NavigatedTo_StartsTheLoop_NavigatedFrom_StopsIt_AndReturningResumes`: after `OnNavigatedTo` steps > 0; after `OnNavigatedFrom` `IsRunning` false, `LoopActive` false, `Steps` unchanged after `Thread.Sleep(50)`, `Calls` contains `"StopAudio"`; after a second `OnNavigatedTo` steps grow again.
  - `NavigatedTo_WhilePoweredOff_DoesNothing`.
  - `Stop_PausesSteppingButKeepsTheThread_StartResumes`: after `Stop`, wait 50 ms, record `Steps`, wait 50 ms, unchanged; `LoopActive` true; `Start` makes them grow.
  - `PowerOff_StopsTheLoop_AndCallsOnPoweredOffAfterwards`: `LoopActive` false inside `OnPoweredOff` (record it there).
  - `PowerOn_WithoutDispatcher_SetsStateButStartsNoThread`: `OnPoweringOn` called once, `LoopActive` false, `IsRunning` true.
  - `Start_WhilePoweredOff_PowersOn`.
  - `NavigatedToTwice_KeepsOneThread`: record `Thread.CurrentThread.ManagedThreadId` in `StepLoopFrame`; after two `OnNavigatedTo` only one distinct id.
  - `Breakpoint_StopsSteppingUntilStart`: set `Break`, `OnNavigatedTo`, wait for `OnBreakpointHit`, `Steps` stays 1; set `Break` false, `Start`, steps grow.
  - `Dispose_StopsTheLoop_AndCallsOnDisposingOnce`: dispose twice, one `OnDisposing`.
- [ ] **Step 3:** Run `dotnet test tests/WpfApp4.Abstractions.Tests`. All pass. Build 0/0.
- [ ] **Step 4:** Commit `refactor: add the shared machine lifecycle base`.

---

### Task 3: Move Amstrad onto the base (pilot)

**Files:** Modify `src/Modules/WpfApp4.Modules.Amstrad/ViewModels/AmstradViewModel.cs`.

**Interfaces — Consumes:** Task 2.

Read your view model's current lifecycle methods completely BEFORE editing; they are the specification. Mapping:

| Old member | New |
|---|---|
| `: ViewModelBase, ..., IDisposable` | `: MachineViewModelBase, ...` (keep the other interfaces; drop `IDisposable`) |
| `[ObservableProperty] IsPoweredOn`, `IsRunning` | delete (inherited). Keep initial values: if the old default differs from `IsPoweredOn=true`, `IsRunning=false`, set it in the constructor |
| `_uiPresentTimer` and its construction | delete; pass the same dispatcher expression to `base(...)`; `_uiPresentTimer is not null` → `HasPresentTimer`; `.Start()/.Stop()` → `StartPresentTimer()/StopPresentTimer()` |
| `_emuThread`, `_emuLoopCts`, `StartEmulationThread`, `StopEmulationThread` | delete; use `StartLoop()`, `StopLoop()`, `IsLoopActive` |
| `_isRunningFlag` | read: `IsRunRequested`; setting true together with `IsRunning = true`: `RequestRun()` |
| `_isUnlimitedSpeedFlag` | `IsUnlimited` |
| `_emuFramesCompleted` | `FramesCompleted` (reads), `CountFrame()` (writes outside the loop) |
| `RunEmulationLoop` start-up part | `PrepareLoop` |
| its per-frame call | `StepLoopFrame` => `bool hit = _session.StepAndPublishFrame(); return hit \|\| _session.BreakpointHit;` |
| `!_session.IsInitialized` wait | `CanStepFrame => _session.IsInitialized` |
| its breakpoint branch (minus the flag) | `OnBreakpointHit` |
| `framePeriodTicks` expression | `FramePeriodSeconds` = the same cycles / clock as a `double`. Do NOT replace it with 1/50 or 1/60 |
| audio calls inside lifecycle methods | `StartAudio`, `StopAudio`, `SetAudioPaused` overrides |
| `OnNavigatedTo` | `override`: `SyncAudioFromSettings(...); base.OnNavigatedTo();` |
| `OnNavigatedFrom`, `Start`, `Stop` | delete (base) |
| `PowerOn` body between the flags and the `if (_uiPresentTimer...)` | `OnPoweringOn` |
| `PowerOff` body after `StopEmulationThread()` | `OnPoweredOff` |
| `OnUiPresentTick(sender, e)` | `protected override void OnPresentTick()`; `_disposed` → `IsDisposed` |
| `Dispose` | `protected override void OnDisposing()` for what ran before the thread stop; unsubscriptions go there too. Delete `_disposed` |
| local `DispatchUi` | delete (base) |
| `TogglePower`, `ToggleRunPause` commands | delete (base) |
| `Reset`, `ResetMachine`, restart helpers | stay in the view model, rewritten with the members above, same order of calls |

If the `.resx`, XAML or session classes seem to need a change, STOP and report. If a call would need a base member that does not exist, STOP and report; do not change the base on your own.

- [ ] **Step 1:** Apply the mapping.
- [ ] **Step 2:** Build 0/0. `dotnet test tests/Modules/WpfApp4.Modules.Amstrad.Tests` passes with the same test count as before your change (record both).
- [ ] **Step 3:** In your report list, for each deleted method, every statement it had and where it now lives.
- [ ] **Step 4:** Commit `refactor(amstrad): use the shared machine base`.

---

### Task 4: MSX and Atari 800

Same mapping and steps as Task 3 for `MsxViewModel.cs` and `Atari800ViewModel.cs`, one commit each (`refactor(msx): …`, `refactor(atari800): …`). Test projects: `WpfApp4.Modules.Msx.Tests`, `WpfApp4.Modules.Atari800.Tests`. Atari: the old loop read the profile once at start; `FramePeriodSeconds` reads `_session.SelectedProfile` — check that a profile change restarts or keeps the loop as before, and report it. Atari `Reset` clears the frame blender before dispatching; keep that.

---

### Task 5: Kaypro and ZX Spectrum

Same mapping and steps, one commit each. Test projects: `WpfApp4.Modules.Kaypro.Tests`, `WpfApp4.Modules.ZxSpectrum.Tests`.
- Kaypro: `OnPresentTick` calls `Serial.Refresh()` BEFORE the powered-off guard. `Dispose` called `Serial.Dispose()` first, even on a second call: keep it by overriding `Dispose(bool)`, calling `Serial.Dispose()`, then `base.Dispose(disposing)`.
- ZX: the Microdrive flush and `RefreshMicrodriveState()` go at the START of `OnPoweredOff`, before the screen is cleared. Any other place that flushes cartridges on dispose or navigation must keep doing so.

---

### Task 6: Commodore 64

Same mapping and steps for `EmulatorViewModel.cs`. Test project: `WpfApp4.Modules.Emulator.Tests`. Specifics, all must survive:
- `PowerOn`: override as `StopLoop(); return base.PowerOn();`. The rest of the old body (screen, blender, `_hasBootedOnce`, `IsBooting`, `BootProgressPercent`, `_session.Reset()`) goes to `OnPoweringOn`.
- `PowerOff`: the splash fields are cleared in `OnPoweredOff`.
- `OnNavigatedTo`: `SyncAudioFromSettings(...); base.OnNavigatedTo();`.
- The boot burst needs `bootRequired`. Replace the parameter with a field `private volatile bool _bootRequired;`. Every old `StartEmulationThread(bootRequired: X)` sets `_bootRequired = X` before `StartLoop()`/`BeginRun()`; for `OnNavigatedTo` and `PowerOn` set it to the old value (`!_hasBootedOnce`, `true`). `PrepareLoop` runs the old pre-loop code and returns false where the old code returned.
- If the thread is already running, the old code ignored a new `bootRequired`; setting the field has no effect on a running loop, which matches.
- `FramePeriodSeconds`: `C64RegionTiming.For(_session.Region == TvStandard.Ntsc)` → `(double)FrameCycles / ClockHz`.
- `ReconfigureAsync` and `ResetMachine` keep their order of calls.
- `IsPoweredOn` initial value stays as before.

---

### Task 7: `RasterMachineViewModel` onto the base

**Files:** Modify `src/WpfApp4.Abstractions/ViewModels/RasterMachineViewModel.cs`; modify subclasses only if the compiler requires it.

- `: MachineViewModelBase, ...`; call `base(Application.Current?.Dispatcher)` (application dispatcher only — keep the existing comment explaining why). Delete its own timer, thread, loop, `IsPoweredOn`, `IsRunning`, `TogglePower`, `ToggleRunPause`.
- `LoopThreadName => $"{MachineId}-EmulatorLoop"`; `FramePeriodSeconds => 1.0 / _session.FramesPerSecond`; `StepLoopFrame => _session.StepFrame()`; `UsesPreciseTiming => false`; no audio overrides.
- `OnNavigatedTo` override: `if (IsPoweredOn) _ = Start();` (do not call base).
- `OnNavigatedFrom`: inherited.
- `PowerOn` override: the old body (`PowerCycle`, blender reset, `IsPoweredOn = true`, bitmap, version, `return Start();`). Do not call base.
- `PowerOff` override (stays `virtual` for subclasses): old order — `StopPresentTimer(); StopLoop();` then the state and screen fields. Do not call base.
- `Start` override: `if (!IsPoweredOn) return PowerOn(); RequestRun();` + fps restart + `Present()` + `if (HasPresentTimer) { StartLoop(); StartPresentTimer(); }`.
- `Stop` override: the old code had no powered-off guard: `IsRunning = false;` , stop the run request without stopping the thread, `UpdateTelemetry(...)`. Calling `base.Stop()` when powered on and setting `IsRunning = false` otherwise does this.
- `_isUnlimitedFlag` → `IsUnlimited`; `_emulatedFrames` → `FramesCompleted` / `CountFrame()`.
- `OnPresentTick(sender, e)` → `protected override void OnPresentTick()`.
- `Dispose(bool)`: keep it virtual for subclasses: it becomes `override`; unsubscribe `LanguageChanged` in `OnDisposing`. Remove `_disposed` if unused. Check every subclass `Dispose` override still compiles and still calls base.
- [ ] Build 0/0. Run test projects: `WpfApp4.Abstractions.Tests`, `WpfApp4.Modules.{Console6502,Apple1,Cpm,Trs80,Vic20,Plus4,Pet}.Tests`, `WpfApp4.Tests`. Same counts as before.
- [ ] Commit `refactor: raster machines use the shared machine base`.

---

### Task 8: Verification and docs (controller, not delegated)
- Full rebuild 0/0, full test suite, `pwsh -File scripts/emulation-checklist.ps1 validate`.
- No leftover copies: no `StartEmulationThread`, `StopEmulationThread`, `_emuThread` in `src/`.
- Running app through MCP, with `settings.json` backed up and restored: for each of the 13 machines open it, check frames advance, pause, resume, power off, power on, leave to Home and return; check logs for errors; listen is not possible, so state that sound was not checked by ear.
- Update `docs/import/new-machine-pattern.md` to say new machines derive from `RasterMachineViewModel` or `MachineViewModelBase`.
