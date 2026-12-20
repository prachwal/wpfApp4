using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.ViewModels;

/// <summary>What a machine is doing, as the start page shows it.</summary>
public enum MachineActivity
{
    /// <summary>Never run in this session, or powered off.</summary>
    Off,

    /// <summary>Has run and keeps its state in memory, but is not stepping now.</summary>
    Paused,

    Running,
}

/// <summary>
/// The lifecycle every emulated machine shares: power, run and pause, the emulation thread with its frame pacing,
/// the UI present timer and disposal. A machine supplies one frame step, its exact frame period and the hooks.
/// A machine keeps running when its view is left: only the picture, the sound and the precise pacing stop.
/// </summary>
public abstract partial class MachineViewModelBase : ViewModelBase, IDisposable
{
    private bool _hasRun;
    private readonly DispatcherTimer? _presentTimer;
    private CancellationTokenSource? _loopCancellation;
    private Thread? _loopThread;
    private volatile bool _runRequested;
    private volatile bool _unlimited;
    private volatile bool _isOnScreen;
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

    /// <summary>Raised, on any thread, when the activity of some machine changed.</summary>
    public static event Action? ActivityChanged;

    /// <summary>" #2" and up for a further copy of a machine, shown after its heading; empty for the first one.</summary>
    public string CopySuffix { get; internal set; } = string.Empty;

    /// <summary>What this machine is doing; <see cref="MachineActivity.Off"/> until it first runs and after disposal.</summary>
    public MachineActivity Activity { get; private set; }

    partial void OnIsPoweredOnChanged(bool value)
    {
        if (!value)
        {
            _hasRun = false;
        }

        PublishActivity();
    }

    partial void OnIsRunningChanged(bool value)
    {
        _hasRun |= value && IsPoweredOn;
        PublishActivity();
    }

    private void PublishActivity()
    {
        // IsPoweredOn is true from the start, so "has run" tells a paused machine from one that was only constructed.
        MachineActivity activity = !IsPoweredOn || !_hasRun ? MachineActivity.Off
            : IsRunning ? MachineActivity.Running
            : MachineActivity.Paused;
        if (activity != Activity)
        {
            Activity = activity;
            ActivityChanged?.Invoke();
        }
    }

    /// <summary>True while the loop should step frames. A paused machine keeps its thread.</summary>
    protected bool IsRunRequested => _runRequested;

    protected bool IsUnlimited
    {
        get => _unlimited;
        set => _unlimited = value;
    }

    /// <summary>Allows a machine to keep host keyboard holds at their natural duration.</summary>
    protected virtual bool RequiresRealtimeInput => false;

    protected bool IsLoopActive => _loopThread is not null;

    /// <summary>True while the machine's own view is shown. Only then is it drawn and heard.</summary>
    public bool IsOnScreen => _isOnScreen;

    /// <summary>For sound or other work that must follow <see cref="IsOnScreen"/> and does not use the audio hooks.</summary>
    protected virtual void OnScreenChanged()
    {
    }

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
        EnterScreen();
        if (!IsPoweredOn)
        {
            return;
        }

        if (!IsLoopActive)
        {
            RequestRun();
            BeginRun();
            return;
        }

        // It ran in the background: keep it running or paused as it is, and give it picture and sound again.
        SetAudioPaused(!IsRunRequested || IsUnlimited);
        StartAudio();
        DispatchUi(StartPresentTimer);
    }

    public override void OnNavigatedFrom()
    {
        _isOnScreen = false;
        _presentTimer?.Stop();
        StopAudio();
        OnScreenChanged();
    }

    protected void EnterScreen()
    {
        // The last frame drawn before the view was left is not the predecessor of the next one: no blending with it.
        ResetFrameHistory();
        _isOnScreen = true;
        OnScreenChanged();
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

        RequestRun();
        if (!IsLoopActive && HasPresentTimer)
        {
            BeginRun(); // started without its view ever being opened (start page menu, MCP)
        }
        else
        {
            SetAudioPaused(IsUnlimited);
        }

        return true;
    }

    [SuppressMessage("Naming", "CA1716", Justification = "Nazwa Stop zgodna z poleceniem maszyny i z kontraktem zadań 3-7; zmiana zerwałaby API bazy.")]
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

    /// <summary>Starts the emulation thread, and on screen also audio and the present timer. Safe to call while they run.</summary>
    protected void BeginRun()
    {
        SetAudioPaused(IsUnlimited);
        if (IsOnScreen)
        {
            StartAudio();
        }

        StartLoop();
        if (IsOnScreen)
        {
            DispatchUi(StartPresentTimer);
        }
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

    /// <summary>The first profile whose id matches, ignoring case; null when none does.</summary>
    protected static T? FindProfile<T>(IEnumerable<T> profiles, string id, Func<T, string> idOf) where T : class =>
        profiles.FirstOrDefault(p => string.Equals(idOf(p), id, StringComparison.OrdinalIgnoreCase));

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
        // The default Windows timer tick is 15.6 ms: a wait for the rest of a 16.7 ms frame then takes 15-31 ms. 1 ms while the loop runs
        // (PcVgaPerformanceBenchmarkTests (c): frame interval stdev 4.4 -> 0.6 ms, frames >2 ms off the 60 Hz grid 11% -> 0%); given back when it ends.
        bool timerRaised = TimerResolution.timeBeginPeriod(1) == 0;
        try
        {
            RunLoopCore(token);
        }
        finally
        {
            if (timerRaised)
            {
                _ = TimerResolution.timeEndPeriod(1);
            }
        }
    }

    private static class TimerResolution
    {
        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint timeEndPeriod(uint period);
    }

    private void RunLoopCore(CancellationToken token)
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

                if (_unlimited && !RequiresRealtimeInput)
                {
                    next = Stopwatch.GetTimestamp();
                    continue;
                }

                long period = (long)Math.Round(Stopwatch.Frequency * FramePeriodSeconds);
                next += period;
                long remaining = next - Stopwatch.GetTimestamp();
                if (remaining > 0)
                {
                    WaitUntil(next, remaining, cancelled, token);
                }
                else if (remaining < -period * (UsesPreciseTiming ? 3 : 4))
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

    private void WaitUntil(long deadline, long remaining, WaitHandle cancelled, CancellationToken token)
    {
        // No spin wait in the background: nobody hears the jitter, and several spinning machines would load the processor.
        if (!UsesPreciseTiming || !IsOnScreen)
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
        if (Activity != MachineActivity.Off)
        {
            Activity = MachineActivity.Off;
            ActivityChanged?.Invoke();
        }
    }
}
