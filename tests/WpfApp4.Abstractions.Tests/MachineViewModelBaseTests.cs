using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class MachineViewModelBaseTests
{
    [Fact]
    public void NewMachine_IsPoweredOnButNotRunning_AndHasNoThread()
    {
        using FakeMachine machine = new(null);

        Assert.True(machine.IsPoweredOn);
        Assert.False(machine.IsRunning);
        Assert.False(machine.LoopActive);
    }

    [Fact]
    public void NavigatedTo_StartsTheLoop_NavigatedFrom_StopsIt_AndReturningResumes()
    {
        using FakeMachine machine = new(null);

        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);

        machine.OnNavigatedFrom();
        Assert.False(machine.IsRunning);
        Assert.False(machine.LoopActive);
        int stepsAfterLeaving = machine.Steps;
        Thread.Sleep(50);
        Assert.Equal(stepsAfterLeaving, machine.Steps);
        Assert.Contains("StopAudio", machine.Calls);

        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > stepsAfterLeaving);
    }

    [Fact]
    public void NavigatedTo_WhilePoweredOff_DoesNothing()
    {
        using FakeMachine machine = new(null);
        machine.PowerOff();

        machine.OnNavigatedTo();

        Assert.False(machine.IsRunning);
        Assert.False(machine.LoopActive);
    }

    [Fact]
    public void Stop_PausesSteppingButKeepsTheThread_StartResumes()
    {
        using FakeMachine machine = new(null);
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
        using FakeMachine machine = new(null);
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
        using FakeMachine machine = new(null);
        machine.PowerOff();

        machine.PowerOn();

        Assert.Equal(1, machine.Calls.Count(call => call == "OnPoweringOn"));
        Assert.False(machine.LoopActive);
        Assert.True(machine.IsRunning);
    }

    [Fact]
    public void Start_WhilePoweredOff_PowersOn()
    {
        using FakeMachine machine = new(null);
        machine.PowerOff();

        machine.Start();

        Assert.True(machine.IsPoweredOn);
        Assert.True(machine.IsRunning);
    }

    [Fact]
    public void NavigatedToTwice_KeepsOneThread()
    {
        using FakeMachine machine = new(null);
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
        using FakeMachine machine = new(null);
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
        FakeMachine machine = new(null);
        machine.OnNavigatedTo();
        WaitUntil(() => machine.Steps > 0);

        machine.Dispose();
        machine.Dispose();

        Assert.False(machine.LoopActive);
        Assert.Equal(1, machine.Calls.Count(call => call == "OnDisposing"));
    }

    private static void WaitUntil(Func<bool> condition) =>
        Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)));

    private sealed class FakeMachine : MachineViewModelBase
    {
        private readonly Action? _onStep;
        private readonly HashSet<int> _stepThreadIds = [];
        private volatile bool _break;
        private int _steps;

        public FakeMachine(Action? onStep) : base(null)
        {
            _onStep = onStep;
        }

        public override string Title => "fake";

        public List<string> Calls { get; } = [];

        public bool? LoopActiveWhenPoweredOff { get; private set; }

        public bool Break
        {
            get => _break;
            set => _break = value;
        }

        public int Steps => Volatile.Read(ref _steps);

        public long Frames => FramesCompleted;

        public bool LoopActive => IsLoopActive;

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

            _onStep?.Invoke();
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
            lock (Calls)
            {
                Calls.Add(call);
            }
        }
    }
}
