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
        void Record() => seen.Add(MachineViewModelBase.ActivityOf(typeof(ActivityMachine)));
        using ActivityMachine machine = new();
        Assert.Equal(MachineActivity.Off, MachineViewModelBase.ActivityOf(typeof(ActivityMachine))); // only constructed
        MachineViewModelBase.ActivityChanged += Record;
        try
        {
            machine.OnNavigatedTo();
            machine.OnNavigatedFrom(); // leaving the view changes nothing: it keeps running
            machine.Stop();
            machine.PowerOff();
            machine.PowerOn();
            machine.Dispose();
        }
        finally
        {
            MachineViewModelBase.ActivityChanged -= Record;
        }

        Assert.Equal(
            [MachineActivity.Running, MachineActivity.Paused, MachineActivity.Off, MachineActivity.Running, MachineActivity.Off],
            seen);
    }

    /// <summary>Its own type: activity is kept per type, and no other test uses this one.</summary>
    private sealed class ActivityMachine : MachineViewModelBase
    {
        public ActivityMachine() : base(null)
        {
        }

        public override string Title => "activity";

        protected override string LoopThreadName => "activity-loop";

        protected override double FramePeriodSeconds => 0.001;

        protected override bool StepLoopFrame() => false;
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
