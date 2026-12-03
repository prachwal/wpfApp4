using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.ChipDemos.Tools;

public sealed class ChipHarness(IDevice device, long clockHz)
{
    private const int TraceCapacity = 4096;
    private readonly List<ProbeState> _probes = [];
    public long Cycle { get; private set; }
    public long ClockHz { get; } = clockHz > 0 ? clockHz : throw new ArgumentOutOfRangeException(nameof(clockHz));
    public EventRecorder Events { get; } = new();
    public void Probe(string name, Func<bool> signal, bool recordEdges = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name); ArgumentNullException.ThrowIfNull(signal);
        _probes.Add(new(name, signal, recordEdges, TraceKind.Digital, ClockHz));
    }
    public void ProbeAnalog(string name, Func<double> value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name); ArgumentNullException.ThrowIfNull(value);
        _probes.Add(new(name, () => value() > 0, false, TraceKind.Analog, ClockHz, value));
    }
    // perf-reviewed 2026-12-03: pętla per takt-slice; brak alokacji poza zdarzeniem zbocza. Nie mierzono w T13.04 (przeniesienie 1:1).
    public void Run(long cycles, int slice = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slice);
        ArgumentNullException.ThrowIfNull(device);
        var remaining = cycles;
        while (remaining > 0)
        {
            var step = (int)Math.Min(remaining, slice);
            device.Advance(step);
            Cycle += step;
            SampleProbes();
            remaining -= step;
        }
    }
    public long? RunUntil(Func<bool> condition, long maxCycles, int slice = 1)
    {
        ArgumentNullException.ThrowIfNull(condition); ArgumentOutOfRangeException.ThrowIfNegative(maxCycles); ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slice);
        if (condition()) return 0;
        var start = Cycle;
        while (Cycle - start < maxCycles)
        {
            Run(Math.Min(slice, maxCycles - (Cycle - start)), slice);
            if (condition()) return Cycle - start;
        }
        return null;
    }
    public IReadOnlyList<long> Edges(string probe, bool rising = true) => Events.All.Where(e => e.Source == probe && e.Text == (rising ? "↑" : "↓")).Select(static e => e.Cycle).ToArray();
    public WaveformTrace Trace(string probe, int maxPoints = 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPoints);
        var state = _probes.FirstOrDefault(item => item.Name == probe) ?? throw new KeyNotFoundException(probe);
        var samples = state.Samples();
        var points = samples.Length > maxPoints ? Enumerable.Range(0, maxPoints).Select(i => samples[(int)((long)i * samples.Length / maxPoints)]).ToArray() : samples;
        return new(state.Name, state.Kind, state.SampleRateHz, points);
    }
    public static double MeanPeriod(IReadOnlyList<long> edges) => edges.Count < 2 ? 0 : (edges[^1] - edges[0]) / (double)(edges.Count - 1);
    // perf-reviewed 2026-12-03: wołane per takt (Run z slice=1): bez alokacji, tylko Events.Record przy zboczu (rzadko). Brak pomiaru: kod przeniesiony z wpf-app bez zmian w pętli.
    private void SampleProbes()
    {
        foreach (var probe in _probes)
        {
            var level = probe.Analog is { } analog ? analog() : probe.Signal() ? 1d : 0d;
            probe.AddSample((float)level);
            if (probe.Previous is { } previous && probe.RecordEdges && (level != 0) != previous) Events.Record(Cycle, probe.Name, level != 0 ? "↑" : "↓");
            probe.Previous = level != 0;
            probe.SampleRateHz = ClockHz / (double)Math.Max(1, Cycle - probe.LastSampleCycle);
            probe.LastSampleCycle = Cycle;
        }
    }
    private sealed class ProbeState(string name, Func<bool> signal, bool recordEdges, TraceKind kind, double sampleRateHz, Func<double>? analog = null)
    {
        public string Name { get; } = name;
        public Func<bool> Signal { get; } = signal;
        public bool RecordEdges { get; } = recordEdges;
        public TraceKind Kind { get; } = kind;
        public Func<double>? Analog { get; } = analog;
        private readonly float[] _samples = new float[TraceCapacity];
        private int _head;
        private bool _initialized;
        public long LastSampleCycle { get; set; }
        public double SampleRateHz { get; set; } = sampleRateHz;
        public bool? Previous { get; set; }

        public void AddSample(float value)
        {
            if (!_initialized)
            {
                Array.Fill(_samples, value);
                _initialized = true;
            }

            _samples[_head] = value;
            _head = (_head + 1) % _samples.Length;
        }

        public float[] Samples()
        {
            var result = new float[_samples.Length];
            for (var i = 0; i < result.Length; i++) result[i] = _samples[(_head + i) % _samples.Length];
            return result;
        }
    }
}
