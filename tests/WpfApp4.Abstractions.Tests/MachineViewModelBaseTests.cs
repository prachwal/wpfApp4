using System.Windows.Media.Imaging;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class MachineViewModelBaseTests
{
    [Fact]
    public void NewMachine_IsPoweredOnButNotRunning_AndHasNoThread()
    {
        using FakeMachine machine = new();

        Assert.True(machine.IsPoweredOn);
        Assert.False(machine.IsRunning);
        Assert.False(machine.LoopActive);
    }

    [Fact]
    public void LeavingTheView_KeepsTheMachineRunning_ButSilent_AndReturningRestoresSound()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);
        Assert.True(machine.IsOnScreen);

        machine.OnNavigatedFrom();
        int stepsAfterLeaving = machine.Steps;
        WaitUntil(() => machine.Steps > stepsAfterLeaving + 3);
        Assert.False(machine.IsOnScreen);
        Assert.True(machine.IsRunning);
        Assert.Equal("StopAudio", machine.Calls.Last(call => call is "StartAudio" or "StopAudio"));

        machine.OnNavigatedTo();
        Assert.Equal("StartAudio", machine.Calls.Last(call => call is "StartAudio" or "StopAudio"));
    }

    [Fact]
    public void APausedMachine_StaysPaused_WhenItsViewIsOpenedAgain()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);
        machine.Stop();
        machine.OnNavigatedFrom();

        machine.OnNavigatedTo();
        Thread.Sleep(50);
        int paused = machine.Steps;
        Thread.Sleep(50);

        Assert.False(machine.IsRunning);
        Assert.Equal(paused, machine.Steps);
    }

    /// <summary>Restarts happen off screen too (the start page menu, MCP): they must not make a hidden machine audible.</summary>
    [Fact]
    public void OffScreen_NothingStartsTheSound()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        machine.OnNavigatedFrom();
        int starts = machine.Calls.Count(call => call == "StartAudio");

        machine.RestartForTest();
        machine.Stop();
        machine.Start();

        Assert.Equal(starts, machine.Calls.Count(call => call == "StartAudio"));
    }

    [Fact]
    public void NavigatedTo_WhilePoweredOff_DoesNothing()
    {
        using FakeMachine machine = new();
        machine.PowerOff();

        machine.OnNavigatedTo();

        Assert.False(machine.IsRunning);
        Assert.False(machine.LoopActive);
    }

    [Fact]
    public void Stop_PausesSteppingButKeepsTheThread_StartResumes()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);

        machine.Stop();
        Thread.Sleep(50);
        int paused = machine.Steps;
        Thread.Sleep(50);
        Assert.Equal(paused, machine.Steps);
        Assert.True(machine.LoopActive);

        machine.Start();
        WaitUntil(() => machine.Steps > paused);
    }

    [Fact]
    public void PowerOff_StopsTheLoop_AndCallsOnPoweredOffAfterwards()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);

        machine.PowerOff();

        Assert.False(machine.LoopActive);
        Assert.Equal(false, machine.LoopActiveWhenPoweredOff);
        int stepsAfterOff = machine.Steps;
        Thread.Sleep(50);
        Assert.Equal(stepsAfterOff, machine.Steps);
    }

    [Fact]
    public void PowerOn_WithoutDispatcher_SetsStateButStartsNoThread()
    {
        using FakeMachine machine = new();
        machine.PowerOff();

        machine.PowerOn();

        Assert.Equal(1, machine.Calls.Count(call => call == "OnPoweringOn"));
        Assert.False(machine.LoopActive);
        Assert.True(machine.IsRunning);
    }

    [Fact]
    public void Start_WhilePoweredOff_PowersOn()
    {
        using FakeMachine machine = new();
        machine.PowerOff();

        machine.Start();

        Assert.True(machine.IsPoweredOn);
        Assert.True(machine.IsRunning);
    }

    [Fact]
    public void NavigatedToTwice_KeepsOneThread()
    {
        using FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);
        int stepsBefore = machine.Steps;

        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > stepsBefore + 5);

        Assert.Single(machine.StepThreadIds());
    }

    [Fact]
    public void Breakpoint_StopsSteppingUntilStart()
    {
        using FakeMachine machine = new();
        machine.Break = true;

        machine.OnNavigatedTo();
        WaitUntil(() => machine.Calls.Contains("OnBreakpointHit"));
        Assert.Equal(1, machine.Steps);
        Thread.Sleep(50);
        Assert.Equal(1, machine.Steps);

        machine.Break = false;
        machine.Start();
        WaitUntil(() => machine.Steps > 1);
    }

    [Fact]
    public void Dispose_StopsTheLoop_AndCallsOnDisposingOnce()
    {
        FakeMachine machine = new();
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);

        machine.Dispose();
        machine.Dispose();

        Assert.False(machine.LoopActive);
        Assert.Equal(1, machine.Calls.Count(call => call == "OnDisposing"));
    }

    /// <summary>The start page reads this without constructing a machine; IsPoweredOn alone would show every machine as loaded.</summary>
    [Fact]
    public void Activity_FollowsTheMachine_FromOffThroughRunningAndPaused()
    {
        List<MachineActivity> seen = [];
        ActivityMachine? machine = null;
        void Record() => seen.Add(machine!.Activity);
        using ActivityMachine other = new();
        machine = other;
        Assert.Equal(MachineActivity.Off, other.Activity); // only constructed
        MachineViewModelBase.ActivityChanged += Record;
        try
        {
            other.OnNavigatedTo();
            other.OnNavigatedFrom(); // leaving the view changes nothing: it keeps running
            other.Stop();
            other.PowerOff();
            other.PowerOn();
            other.Dispose();
        }
        finally
        {
            MachineViewModelBase.ActivityChanged -= Record;
        }

        Assert.Equal(
            [MachineActivity.Running, MachineActivity.Paused, MachineActivity.Off, MachineActivity.Running, MachineActivity.Off],
            seen);
    }

    [Fact]
    public void Screenshot_UsesThePhosphorFilterOnlyWhenTheMachineWantsIt()
    {
        using ScreenMachine machine = new();
        machine.PhosphorMode = MonitorPhosphorMode.Green;
        Assert.True(machine.Compose(out uint[] green, out _, out _));
        Assert.Equal(0xFFFFFFFFu, green[0]);

        machine.PhosphorMode = MonitorPhosphorMode.Amber;
        Assert.True(machine.Compose(out uint[] amber, out _, out _));
        Assert.NotEqual(0xFFFFFFFFu, amber[0]);
    }

    /// <summary>Frames drawn before the view was left are not the predecessors of what is there on return.</summary>
    [Fact]
    public void ReturningToTheView_DoesNotBlendWithTheFrameFromBeforeItWasLeft()
    {
        using ScreenMachine machine = new();
        machine.EnableFrameBlending = true;
        machine.OnNavigatedTo();
        machine.Draw(0xFFFFFFFFu);
        machine.OnNavigatedFrom();

        machine.OnNavigatedTo();
        machine.Draw(0xFF000000u);

        Assert.Equal(0xFF000000u, machine.ScreenPixel());
    }

    /// <summary>Off screen nothing is presented, so the last presented frame is old: a screenshot takes the newest one.</summary>
    [Fact]
    public void Screenshot_OfAMachineOffScreen_ShowsTheNewestFrame_NotTheLastPresentedOne()
    {
        using ScreenMachine machine = new();
        machine.OnNavigatedTo();
        machine.Draw(0xFF000000u);
        machine.OnNavigatedFrom();

        Assert.True(machine.Compose(out uint[] pixels, out _, out _));

        Assert.Equal(0xFFFFFFFFu, pixels[0]); // ScreenMachine captures white
    }

    [Fact]
    public void CrtColour_DefaultsLeaveThePicture_AndChangingItRedrawsTheScreen()
    {
        using ScreenMachine machine = new();
        Assert.Equal((0, 0, 100), (machine.CrtStrength, machine.ColorBleed, machine.Saturation));

        machine.OnNavigatedTo();
        machine.Draw(0xFFFF0000u);
        Assert.Equal(0xFFFF0000u, machine.ScreenPixel());

        int changesBefore = machine.DisplayChanges;
        machine.CrtStrength = 100;
        machine.Saturation = 0;
        Assert.Equal(changesBefore + 2, machine.DisplayChanges);

        // ScreenMachine overrides the change hook without a redraw, so the next frame shows the new settings.
        machine.Draw(0xFFFF0000u);
        Assert.Equal(0xFF4C4C4Cu, machine.ScreenPixel()); // grey of the red's luma
    }

    [Fact]
    public void InitializingDisplayOptions_DrawsNothing()
    {
        using ScreenMachine machine = new();
        machine.Initialize();
        Assert.Equal(0, machine.DisplayChanges);

        machine.PhosphorMode = MonitorPhosphorMode.Amber;
        Assert.Equal(1, machine.DisplayChanges);
    }

    /// <summary>Its own type: activity is kept per type, and no other test uses this one.</summary>
    private sealed class ActivityMachine : MachineViewModelBase
    {
        public ActivityMachine() : base(null)
        {
        }

        public override string Title => "activity";

        protected override object CaptureQuickState() => throw new NotSupportedException();

        protected override void RestoreQuickState(object state) => throw new NotSupportedException();

        protected override byte[] SerializeState(string filePath) => throw new NotSupportedException();

        protected override void RestoreStateBytes(string filePath, byte[] data) => throw new NotSupportedException();

        protected override void OnStateSucceeded(StateOperation operation, string filePath) => throw new NotSupportedException();

        protected override void RefreshDebugger()
        {
        }

        protected override string LoopThreadName => "activity-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame() => false;

        protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height)
        {
            width = 0;
            height = 0;
            return false;
        }

        protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
        {
            pixels = [];
            width = 0;
            height = 0;
            return false;
        }
    }

    private sealed class ScreenMachine : MachineViewModelBase
    {
        public ScreenMachine() : base(null)
        {
        }

        public override string Title => "screen";

        protected override object CaptureQuickState() => throw new NotSupportedException();

        protected override void RestoreQuickState(object state) => throw new NotSupportedException();

        protected override byte[] SerializeState(string filePath) => throw new NotSupportedException();

        protected override void RestoreStateBytes(string filePath, byte[] data) => throw new NotSupportedException();

        protected override void OnStateSucceeded(StateOperation operation, string filePath) => throw new NotSupportedException();

        protected override void RefreshDebugger()
        {
        }

        public int DisplayChanges { get; private set; }

        protected override string LoopThreadName => "screen-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame() => false;

        private uint _pixel;
        private long _version;

        /// <summary>Publishes a new one-pixel frame and presents it.</summary>
        public void Draw(uint pixel)
        {
            _pixel = pixel;
            _version++;
            PresentFrame();
        }

        public uint ScreenPixel()
        {
            uint[] pixels = new uint[1];
            Assert.IsAssignableFrom<BitmapSource>(ScreenImage).CopyPixels(pixels, 4, 0);
            return pixels[0];
        }

        protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height)
        {
            width = 1;
            height = 1;
            if (version == _version)
            {
                return false;
            }

            version = _version;
            destination = [_pixel];
            return true;
        }

        protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
        {
            pixels = [0xFFFFFFFFu];
            width = 1;
            height = 1;
            return true;
        }

        protected override bool FiltersPhosphor(MonitorPhosphorMode mode) => mode != MonitorPhosphorMode.Green;

        protected override void OnDisplayOptionChanged(string propertyName) => DisplayChanges++;

        public void Initialize() => InitializeDisplayOptions(true, MonitorPhosphorMode.Green);

        public bool Compose(out uint[] pixels, out int width, out int height) => TryComposeScreenshot(out pixels, out width, out height);
    }

    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)));

    private sealed class FakeMachine : MachineViewModelBase
    {
        private readonly List<string> _calls = [];
        private readonly HashSet<int> _stepThreadIds = [];
        private volatile bool _break;
        private int _steps;

        public FakeMachine() : base(null)
        {
        }

        public override string Title => "fake";

        protected override object CaptureQuickState() => throw new NotSupportedException();

        protected override void RestoreQuickState(object state) => throw new NotSupportedException();

        protected override byte[] SerializeState(string filePath) => throw new NotSupportedException();

        protected override void RestoreStateBytes(string filePath, byte[] data) => throw new NotSupportedException();

        protected override void OnStateSucceeded(StateOperation operation, string filePath) => throw new NotSupportedException();

        protected override void RefreshDebugger()
        {
        }

        /// <summary>A snapshot: the loop thread records calls while the test reads them.</summary>
        public IReadOnlyList<string> Calls
        {
            get
            {
                lock (_calls)
                {
                    return [.. _calls];
                }
            }
        }

        public bool? LoopActiveWhenPoweredOff { get; private set; }

        public bool Break
        {
            get => _break;
            set => _break = value;
        }

        public int Steps => Volatile.Read(ref _steps);

        public bool LoopActive => IsLoopActive;

        public void RestartForTest()
        {
            StopLoop();
            RequestRun();
            BeginRun();
        }

        public int[] StepThreadIds()
        {
            lock (_stepThreadIds)
            {
                return [.. _stepThreadIds];
            }
        }

        protected override string LoopThreadName => "fake-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame()
        {
            lock (_stepThreadIds)
            {
                _ = _stepThreadIds.Add(Environment.CurrentManagedThreadId);
            }

            _ = Interlocked.Increment(ref _steps);
            return _break;
        }

        protected override bool TryCopyPublishedFrame(ref long version, ref uint[] destination, out int width, out int height)
        {
            width = 0;
            height = 0;
            return false;
        }

        protected override bool TryCopyFrameForCapture(out uint[] pixels, out int width, out int height)
        {
            pixels = [];
            width = 0;
            height = 0;
            return false;
        }

        protected override bool PrepareLoop(CancellationToken cancellationToken)
        {
            Record("PrepareLoop");
            return true;
        }

        protected override void OnBreakpointHit() => Record("OnBreakpointHit");

        protected override void StartAudio() => Record("StartAudio");

        protected override void StopAudio() => Record("StopAudio");

        protected override void SetAudioPaused(bool paused) => Record("SetAudioPaused");

        protected override void OnPoweringOn() => Record("OnPoweringOn");

        protected override void OnPoweredOff()
        {
            LoopActiveWhenPoweredOff = LoopActive;
            Record("OnPoweredOff");
        }

        protected override void OnDisposing() => Record("OnDisposing");

        private void Record(string call)
        {
            lock (_calls)
            {
                _calls.Add(call);
            }
        }
    }
}
