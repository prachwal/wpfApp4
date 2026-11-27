namespace WpfApp4.Emu.Runtime;

/// <summary>Pomiar ostatniego okna ok. 0,5 s: czy emulacja jest za wolna (RunMs bliskie SliceMs) czy to timer spóźnia ticki (GapMs ≫ SliceMs).</summary>
public sealed record RunnerDiagnostics(double SpeedPercent, double SliceMs, double Slices, double AvgRunMs, double MaxRunMs, double AvgGapMs, double MaxGapMs, int OverrunSlices, long LockContentions, double GcPauseMs, double RunP95Ms);

public sealed class MachineRunner : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly Machine _machine;
    private readonly TimeProvider _timeProvider;
    private readonly long _wholeCyclesPerSlice;
    private readonly long _extraCyclesPerSlice;
    private readonly int _slicesPerSecond;
    private readonly TimeSpan _sliceDuration;
    private long _sliceCycleRemainder;
    private CancellationTokenSource? _cancellation;
    private Task? _runTask;
    private bool _disposed;
    private bool _forceFullSpeed;
    private bool _unlimited;
    private double _speedPercent = 100;
    private RunnerDiagnostics? _diagnostics;

    public MachineRunner(Machine machine, TimeProvider timeProvider, int slicesPerSecond = 60)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slicesPerSecond);

        _machine = machine;
        _timeProvider = timeProvider;
        _slicesPerSecond = slicesPerSecond;
        _wholeCyclesPerSlice = machine.Timing.CpuClockHz / slicesPerSecond;
        _extraCyclesPerSlice = machine.Timing.CpuClockHz % slicesPerSecond;
        var sliceTicks = Math.Max(1L, (long)Math.Round((double)TimeSpan.TicksPerSecond / slicesPerSecond));
        _sliceDuration = TimeSpan.FromTicks(sliceTicks);
    }

    /// <summary>Mnożnik cykli na odcinek czasu rzeczywistego (np. tape warp); null albo wartość &lt; 2 oznacza normalne tempo.</summary>
    public Func<int>? SpeedMultiplier { get; set; }

    /// <summary>Gdy true, odcinki, które się spóźniły (maszyna wolniejsza niż czas rzeczywisty), są nadrabiane, by średnie tempo wynosiło 100%.</summary>
    public bool ForceFullSpeed { get => Volatile.Read(ref _forceFullSpeed); set => Volatile.Write(ref _forceFullSpeed, value); }

    /// <summary>Gdy true, wszystkie ograniczenia prędkości są zdjęte: odcinki idą jeden za drugim bez czekania na timer (tempo ogranicza tylko host).</summary>
    public bool Unlimited { get => Volatile.Read(ref _unlimited); set => Volatile.Write(ref _unlimited, value); }

    /// <summary>Tempo emulacji względem czasu rzeczywistego w procentach (uśrednione z ostatnich ok. 0,5 s).</summary>
    public double SpeedPercent => Volatile.Read(ref _speedPercent);

    /// <summary>Statystyki slice'ów z ostatniego okna pomiarowego (null przed pierwszym oknem).</summary>
    public RunnerDiagnostics? Diagnostics => Volatile.Read(ref _diagnostics);

    public event EventHandler<Exception>? Faulted;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_runTask is { IsCompleted: false })
            {
                throw new InvalidOperationException("Runner już działa.");
            }

            _cancellation?.Dispose();
            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            _runTask = Task.Run(() => RunAsync(token));
        }
    }

    public async Task PauseAsync()
    {
        Task? runTask;
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            runTask = _runTask;
            cancellation = _cancellation;
            cancellation?.Cancel();
        }

        if (runTask is not null)
        {
            await runTask.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (ReferenceEquals(_cancellation, cancellation))
            {
                _cancellation?.Dispose();
                _cancellation = null;
                _runTask = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }

        await PauseAsync().ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(_sliceDuration, _timeProvider);
            var windowStart = _timeProvider.GetTimestamp();
            var windowCycles = 0L;
            var origin = windowStart;   // początek rachunku nadrabiania
            var owed = 0L;              // cykle nominalne wykonane od origin
            var wasForced = false;
            long lastTick = 0, runTicks = 0, maxRunTicks = 0, gapTicks = 0, maxGapTicks = 0;
            int slices = 0, overruns = 0;
            var contentions = Monitor.LockContentionCount;
            var gcPause = GC.GetTotalPauseDuration();
            var runMs = new List<double>(64);
            var msPerTick = 1000.0 / _timeProvider.TimestampFrequency;
            while (true)
            {
                if (Unlimited) { cancellationToken.ThrowIfCancellationRequested(); await Task.Yield(); }
                else if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false)) break;
                var now = _timeProvider.GetTimestamp();
                if (lastTick != 0)
                {
                    var gap = now - lastTick;
                    gapTicks += gap;
                    maxGapTicks = Math.Max(maxGapTicks, gap);
                }
                lastTick = now;
                var forced = ForceFullSpeed;
                if (forced && !wasForced) { origin = now; owed = 0; }
                wasForced = forced;
                var multiplier = Math.Max(1, SpeedMultiplier?.Invoke() ?? 1);
                var budget = GetNextSliceCycleBudget();
                var unlimited = Unlimited;
                // Ile cykli powinno być wykonanych do teraz minus ile jest. Budżet z czasu, a nie stały na tick: timer systemowy zaokrągla okres
                // 16,667 ms w dół do 16 ms (63 ticki/s), więc stały budżet dawał ok. 104% tempa (za szybka i za wysoka muzyka, przepełniany bufor audio).
                var due = (long)((double)_machine.Timing.CpuClockHz * _timeProvider.GetElapsedTime(origin, now).TotalSeconds) - owed;
                if (unlimited) { origin = now; owed = 0; }   // bez pacingu; po wyłączeniu rachunek nadrabiania zaczyna od zera
                else if (forced) budget = Math.Clamp(due, budget, budget * 4); // nadrabianie spóźnień, ograniczone, żeby nie wpaść w spiralę
                else
                {
                    // drobne spóźnienie timera (do 4 odcinków) nadrabiamy; dłuższy przestój (zawieszenie, zbyt wolna maszyna) ucinamy do jednego odcinka
                    if (due > budget * 4) { owed += due - budget; due = budget; }
                    budget = Math.Max(0, due);
                    if (budget == 0) continue;
                }
                var runStart = _timeProvider.GetTimestamp();
                var result = _machine.Run(budget * multiplier, cancellationToken);
                var ran = _timeProvider.GetTimestamp() - runStart;
                runTicks += ran;
                runMs.Add(ran * msPerTick);
                maxRunTicks = Math.Max(maxRunTicks, ran);
                slices++;
                if (ran * TimeSpan.TicksPerSecond > _sliceDuration.Ticks * _timeProvider.TimestampFrequency) overruns++;
                owed += budget;
                windowCycles += result.CyclesExecuted;
                if (result.Reason != StopReason.BudgetReached)
                {
                    break;
                }
                var elapsed = _timeProvider.GetElapsedTime(windowStart, _timeProvider.GetTimestamp());
                if (elapsed.TotalSeconds >= 0.5)
                {
                    var speed = windowCycles * 100.0 / (_machine.Timing.CpuClockHz * elapsed.TotalSeconds);
                    Volatile.Write(ref _speedPercent, speed);
                    var toMs = msPerTick;
                    runMs.Sort();
                    var runP95 = runMs.Count == 0 ? 0.0 : runMs[(int)Math.Ceiling(runMs.Count * 0.95) - 1];
                    Volatile.Write(ref _diagnostics, new RunnerDiagnostics(speed, _sliceDuration.TotalMilliseconds, slices / elapsed.TotalSeconds,
                        runTicks * toMs / Math.Max(1, slices), maxRunTicks * toMs, gapTicks * toMs / Math.Max(1, slices - 1), maxGapTicks * toMs, overruns,
                        Monitor.LockContentionCount - contentions, (GC.GetTotalPauseDuration() - gcPause).TotalMilliseconds, runP95));
                    contentions = Monitor.LockContentionCount;
                    gcPause = GC.GetTotalPauseDuration();
                    runMs.Clear();
                    runTicks = maxRunTicks = gapTicks = maxGapTicks = 0;
                    slices = overruns = 0;
                    windowStart = _timeProvider.GetTimestamp();
                    windowCycles = 0;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            try
            {
                Faulted?.Invoke(this, exception);
            }
            catch
            {
            }
        }
    }

    private long GetNextSliceCycleBudget()
    {
        _sliceCycleRemainder += _extraCyclesPerSlice;
        if (_sliceCycleRemainder < _slicesPerSecond)
        {
            return _wholeCyclesPerSlice;
        }

        _sliceCycleRemainder -= _slicesPerSecond;
        return _wholeCyclesPerSlice + 1;
    }
}
