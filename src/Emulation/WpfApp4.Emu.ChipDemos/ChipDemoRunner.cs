namespace WpfApp4.Emu.ChipDemos;

public sealed class ChipDemoRunner(TimeProvider time) : IAsyncDisposable
{
    /// <summary>Maksymalny krok pętli = 1/20 s czasu emulowanego.</summary>
    private const int MaxChunkDivisor = 20;

    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private long _speedBits = BitConverter.DoubleToInt64Bits(1);
    public const int TickMs = 10;
    public ChipDemo? Current { get; private set; }
    public bool IsRunning => _loop is { IsCompleted: false };

    /// <summary>Prędkość emulacji (0.001–1). Pole bitowe, bo wartość czyta wątek pętli.</summary>
    public double Speed
    {
        get => BitConverter.Int64BitsToDouble(Interlocked.Read(ref _speedBits));
        set => Interlocked.Exchange(ref _speedBits, BitConverter.DoubleToInt64Bits(value));
    }

    public Exception? LastError { get; private set; }

    public async Task StartInteractiveAsync(ChipDemo demo)
    {
        ArgumentNullException.ThrowIfNull(demo);
        await StopAsync().ConfigureAwait(false);
        Current = demo;
        LastError = null;
        demo.Reset();
        demo.SetRunning(true);
        _cancellation = new CancellationTokenSource();
        var cancellationToken = _cancellation.Token;
        _loop = Task.Run(() => RunLoop(demo, cancellationToken), CancellationToken.None);
    }

    public Task<DemoVerdict> RunAutoAsync(ChipDemo demo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(demo);
        return RunAutoAfterStopAsync(demo, cancellationToken);
    }

    private async Task<DemoVerdict> RunAutoAfterStopAsync(ChipDemo demo, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        // Token nie idzie do Task.Run: anulowanie ma dać werdykt Cancelled, a nie wyjątek.
        return await Task.Run(() => demo.RunAuto(cancellationToken), CancellationToken.None).ConfigureAwait(false);
    }

    public Task<DemoVerdict> RunScenarioAsync(ChipDemo demo, string scenarioId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(demo);
        return RunScenarioAfterStopAsync(demo, scenarioId, cancellationToken);
    }

    private async Task<DemoVerdict> RunScenarioAfterStopAsync(ChipDemo demo, string scenarioId, CancellationToken cancellationToken)
    {
        await StopAsync().ConfigureAwait(false);
        return await Task.Run(() => demo.RunScenario(scenarioId, cancellationToken), CancellationToken.None).ConfigureAwait(false);
    }

    public void StepPaused(ChipDemo demo, long cycles)
    {
        ArgumentNullException.ThrowIfNull(demo);
        if (IsRunning) throw new InvalidOperationException("Zatrzymaj demo przed ręcznym krokiem.");
        if (!ReferenceEquals(Current, demo)) { Current = demo; demo.Reset(); }
        demo.SetRunning(false);
        demo.Step(cycles);
    }

    public async Task StopAsync()
    {
        var cancellation = _cancellation;
        _cancellation = null;
        cancellation?.Cancel();
        Current?.SetRunning(false);
        if (_loop is not null) { try { await _loop.ConfigureAwait(false); } catch (OperationCanceledException) { } }
        cancellation?.Dispose();
        _loop = null;
    }

    private async Task RunLoop(ChipDemo demo, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(TickMs), time);
            var last = time.GetTimestamp();
            double due = 0;
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                // Takty naliczamy przyrostowo (czas od poprzedniego ticku × bieżące tempo), więc zmiana Speed w trakcie nie zatrzymuje dema.
                var now = time.GetTimestamp();
                due += time.GetElapsedTime(last, now).TotalSeconds * demo.ClockHz * Math.Clamp(Speed, 0.001, 1);
                last = now;
                var maxChunk = Math.Max(1, demo.ClockHz / MaxChunkDivisor);
                var chunk = (long)Math.Min(due, maxChunk);
                // Zaległość ponad jeden krok (zacięcie) jest porzucana zamiast nadganiana lawiną.
                due = due > maxChunk ? 0 : due - chunk;
                if (chunk > 0) demo.Step(chunk);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { LastError = ex; demo.SetRunning(false); }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
