using WpfApp4.Emu.Devices.Audio;

namespace WpfApp4.Emu.ChipDemos;

[Flags]
public enum DemoCapabilities { None = 0, Audio = 1, Waveform = 2, Registers = 4, Events = 8, Leds = 16, Pad = 32, Frame = 64, Text = 128 }
public enum DemoParameterKind { Number, Choice, Toggle, Action }
public enum VerdictStatus { NotRun, Running, Passed, Failed, Error, Cancelled }
public enum TraceKind { Analog, Digital }
public enum LedColor { Green, Red, Amber }
public enum DemoFamily { Graphics, Sound, Scenario }
public sealed record DemoChoice(double Value, string Label);
public sealed record DemoParameter(string Key, string Label, DemoParameterKind Kind, double Default, double Min = 0, double Max = 1, double Step = 1, string? Unit = null, IReadOnlyList<DemoChoice>? Choices = null);
/// <summary>Nazwany, realny przebieg układu. Preset ustawia parametry przy wyborze; ParameterKeys = parametry widoczne w tym scenariuszu (null = wszystkie).</summary>
public sealed record ChipScenario(string Id, string Title, string Description, IReadOnlyDictionary<string, double>? Preset = null, IReadOnlyList<string>? ParameterKeys = null)
{
    // Scenariusze są budowane przy każdym odczycie Scenarios (nowe słowniki), więc równość po Id; inaczej ComboBox.SelectedItem nigdy nie pasuje do listy.
    public bool Equals(ChipScenario? other) => other is not null && Id == other.Id;

    public override int GetHashCode() => Id.GetHashCode();
}
public sealed record DemoCheck(string Name, bool Passed, string Expected, string Actual, string? Detail = null)
{
    public static DemoCheck Equal<T>(string name, T expected, T actual) where T : IEquatable<T> => new(name, expected.Equals(actual), expected.ToString() ?? "", actual.ToString() ?? "");
    private static readonly System.Globalization.CultureInfo Pl = System.Globalization.CultureInfo.GetCultureInfo("pl-PL");
    private static string F(double value) => value.ToString("0.###", Pl);
    public static DemoCheck Within(string name, double expected, double actual, double tolerance, string unit) => new(name, Math.Abs(actual - expected) <= tolerance, $"{F(expected)} ±{F(tolerance)} {unit}", $"{F(actual)} {unit}");
    public static DemoCheck WithinPercent(string name, double expected, double actual, double percent, string unit) => Within(name, expected, actual, Math.Abs(expected) * percent / 100, unit);
    public static DemoCheck True(string name, bool condition, string expected, string actual) => new(name, condition, expected, actual);
}
public sealed record DemoVerdict(string DemoId, VerdictStatus Status, IReadOnlyList<DemoCheck> Checks, double ElapsedMs, long ChipCycles, IReadOnlyDictionary<string, double> Parameters, string? Error = null, string? ScenarioId = null)
{ public int PassedCount => Checks.Count(static c => c.Passed); public int FailedCount => Checks.Count(static c => !c.Passed); }
public sealed record RegisterView(string Name, int Offset, byte Value, string? Text = null)
{
    /// <summary>Wartość rejestru w postaci szesnastkowej do wyświetlenia w widoku.</summary>
    public string Hex => $"0x{Value:X2}";
}
public sealed record DemoLed(string Name, bool Lit, LedColor Color);
public sealed record DemoEvent(long Cycle, string Source, string Text);
public sealed record WaveformTrace(string Name, TraceKind Kind, double SampleRateHz, float[] Samples);
/// <summary>Ramka demonstracyjna ARGB; <paramref name="PixelAspect"/> = szerokość / wysokość piksela ramki na ekranie 4:3 (1 = kwadratowy), żeby widok nie rozciągał obrazu.</summary>
/// <summary>Ramka ARGB. <paramref name="Resolution"/> = rozdzielczość trybu w pikselach, gdy ramka jest powiększona (np. CGA 320×200 pokazane jako 640×200); null = jak ramka.</summary>
public sealed record DemoFrame(int Width, int Height, uint[] Pixels, long Version, double PixelAspect = 1.0, (int Width, int Height)? Resolution = null)
{
    public string ResolutionUnit { get; init; } = "px";
}
public readonly record struct DemoPad(bool Connected, WpfApp4.Emu.Abstractions.JoystickButtons Buttons, double X, double Y);
public sealed record DemoSnapshot(long Cycle, bool Running, IReadOnlyList<RegisterView> Registers, IReadOnlyList<DemoLed> Leds, IReadOnlyList<DemoEvent> Events, IReadOnlyList<WaveformTrace> Traces, DemoFrame? Frame, string? Text, DemoVerdict? Verdict);

public abstract class ChipDemo
{
    private Dictionary<string, double>? _values;
    private readonly List<DemoEvent> _events = [];
    private readonly Dictionary<string, TraceData> _traces = [];
    private bool _isRunning;
    protected ChipDemo() { }
    public abstract string Id { get; }
    public abstract string Chip { get; }
    public abstract string Group { get; }
    public string Platform => Group;
    public string ChipFamily => Chip;
    public string Function => Family.ToString();
    public abstract string Title { get; }
    public abstract string Description { get; }
    public abstract long ClockHz { get; }
    public abstract DemoCapabilities Capabilities { get; }
    public virtual IReadOnlyList<DemoParameter> Parameters => [];
    /// <summary>Rodzina wynika z <see cref="Capabilities"/>: Frame → Graficzne, Audio → Dźwiękowe, inaczej Scenariuszowe.</summary>
    public virtual DemoFamily Family => Capabilities.HasFlag(DemoCapabilities.Frame) ? DemoFamily.Graphics
        : Capabilities.HasFlag(DemoCapabilities.Audio) ? DemoFamily.Sound : DemoFamily.Scenario;
    public virtual IReadOnlyList<ChipScenario> Scenarios => [];
    private string? _scenarioId;
    /// <summary>Bieżący scenariusz (null, gdy demo nie ma scenariuszy). Domyślnie pierwszy.</summary>
    public string? ScenarioId => _scenarioId ?? (Scenarios.Count > 0 ? Scenarios[0].Id : null);
    public IReadOnlyDictionary<string, double> Values { get { lock (Gate) return new Dictionary<string, double>(EnsureValues()); } }
    public PcmRing? Audio { get; protected set; }
    protected object Gate { get; } = new();
    protected long Cycle { get; private set; }
    protected bool IsRunning => _isRunning;
    /// <summary>Bieżący scenariusz dla OnReset/OnStep w demach.</summary>
    protected ChipScenario? CurrentScenario => Scenarios.FirstOrDefault(scenario => scenario.Id == ScenarioId);
    internal void SetRunning(bool running) { lock (Gate) _isRunning = running; }
    public void SetParameter(string key, double value) { lock (Gate) { var p = Parameters.FirstOrDefault(x => x.Key == key) ?? throw new KeyNotFoundException(key); if (!double.IsFinite(value) || value < p.Min || value > p.Max) throw new ArgumentOutOfRangeException(nameof(value), value, $"Parametr „{key}” musi mieścić się w zakresie {p.Min}–{p.Max}."); if (p.Kind != DemoParameterKind.Action) EnsureValues()[key] = value; OnParameterChanged(key, value); } }
    /// <summary>Pod Gate: zmienia scenariusz, nakłada Preset przez SetParameter, potem Reset().</summary>
    public void SelectScenario(string scenarioId)
    {
        lock (Gate)
        {
            var scenario = Scenarios.FirstOrDefault(item => item.Id == scenarioId) ?? throw new KeyNotFoundException(scenarioId);
            _scenarioId = scenarioId;
            if (scenario.Preset is not null) foreach (var (key, value) in scenario.Preset) SetParameter(key, value);
            Reset();
        }
    }
    /// <summary>Werdykt jednego scenariusza (wartości = Values nadpisane Preset scenariusza); ScenarioId w werdykcie.</summary>
    public DemoVerdict RunScenario(string scenarioId, CancellationToken cancellationToken)
    {
        var scenario = Scenarios.FirstOrDefault(item => item.Id == scenarioId) ?? throw new KeyNotFoundException(scenarioId);
        var started = System.Diagnostics.Stopwatch.StartNew();
        var values = ValuesFor(scenario);
        try { var checks = RunScenarioChecks(scenarioId, values, cancellationToken).ToArray(); return new(Id, checks.All(static c => c.Passed) ? VerdictStatus.Passed : VerdictStatus.Failed, checks, started.Elapsed.TotalMilliseconds, Cycle, values, null, scenarioId); }
        catch (OperationCanceledException) { return new(Id, VerdictStatus.Cancelled, [], started.Elapsed.TotalMilliseconds, Cycle, values, null, scenarioId); }
        catch (Exception ex) { return new(Id, VerdictStatus.Error, [], started.Elapsed.TotalMilliseconds, Cycle, values, ex.Message, scenarioId); }
    }
    protected virtual IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
        => RunChecks(values, cancellationToken);
    protected IEnumerable<DemoCheck> RunAllScenarioChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        foreach (var scenario in Scenarios)
            foreach (var check in RunScenarioChecks(scenario.Id, ValuesFor(scenario, values), cancellationToken)) yield return check;
    }
    private Dictionary<string, double> ValuesFor(ChipScenario scenario, IReadOnlyDictionary<string, double>? values = null)
    {
        var merged = new Dictionary<string, double>(values ?? Values, StringComparer.Ordinal);
        if (scenario.Preset is not null) foreach (var (key, value) in scenario.Preset) merged[key] = value;
        return merged;
    }
    public void SetPad(DemoPad pad) { lock (Gate) OnPad(pad); }
    public void Reset() { lock (Gate) { Cycle = 0; _events.Clear(); _traces.Clear(); OnReset(); } }
    public void Step(long cycles) { ArgumentOutOfRangeException.ThrowIfNegative(cycles); lock (Gate) { OnStep(cycles); Cycle += cycles; } }
    /// <summary>Migawka dla UI. Jeśli krok dema trzyma blokadę dłużej niż <see cref="SnapshotWaitMs"/>, zwracamy poprzednią migawkę zamiast zawiesić wątek UI.</summary>
    public DemoSnapshot Snapshot(int maxEvents = 100)
    {
        if (!Monitor.TryEnter(Gate, SnapshotWaitMs)) return _lastSnapshot ?? new(0, _isRunning, [], [], [], [], null, null, null);
        try
        {
            return _lastSnapshot = new(Cycle, _isRunning, ReadRegisters(), ReadLeds(), _events.TakeLast(maxEvents).ToArray(), ReadTraces(), ReadFrame(), ReadText(), null);
        }
        finally { Monitor.Exit(Gate); }
    }
    private const int SnapshotWaitMs = 25;
    private volatile DemoSnapshot? _lastSnapshot;
    public DemoVerdict RunAuto(CancellationToken cancellationToken) { var started = System.Diagnostics.Stopwatch.StartNew(); var values = Values; try { var checks = RunChecks(values, cancellationToken).ToArray(); return new(Id, checks.All(static c => c.Passed) ? VerdictStatus.Passed : VerdictStatus.Failed, checks, started.Elapsed.TotalMilliseconds, Cycle, values); } catch (OperationCanceledException) { return new(Id, VerdictStatus.Cancelled, [], started.Elapsed.TotalMilliseconds, Cycle, values); } catch (Exception ex) { return new(Id, VerdictStatus.Error, [], started.Elapsed.TotalMilliseconds, Cycle, values, ex.Message); } }
    protected abstract void OnReset();
    protected abstract void OnStep(long cycles);
    protected abstract IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken);
    protected virtual void OnParameterChanged(string key, double value) { }
    protected virtual void OnPad(DemoPad pad) { }
    protected virtual IReadOnlyList<RegisterView> ReadRegisters() => [];
    protected virtual IReadOnlyList<DemoLed> ReadLeds() => [];
    protected virtual DemoFrame? ReadFrame() => null;
    protected virtual string? ReadText() => null;
    protected void Record(string source, string text) { _events.Add(new(Cycle, source, text)); if (_events.Count > 512) _events.RemoveAt(0); }
    // perf-reviewed 2026-12-03: wołane per próbka audio (44,1 kHz). Bez alokacji. perf-todo: słownik po nazwie "audio" przy każdej próbce; upgrade: cache referencji TraceData, gdy pomiar pokaże koszt.
    protected void EmitSample(short sample) { Audio?.Write(sample); Trace("audio", TraceKind.Analog, 44_100, sample / 32768f); }
    protected void Trace(string name, TraceKind kind, double sampleRateHz, float value) { if (!_traces.TryGetValue(name, out var trace)) _traces[name] = trace = new(kind, sampleRateHz); trace.Add(value); }

    /// <summary>Migawka przebiegów: próbki kopiujemy tylko wtedy, gdy przebieg się zmienił (migawka powstaje ~30 razy na sekundę).</summary>
    private WaveformTrace[] ReadTraces()
    {
        var result = new WaveformTrace[_traces.Count];
        var index = 0;
        foreach (var (name, trace) in _traces)
        {
            if (trace.Cached is null || trace.CachedVersion != trace.Version)
            {
                trace.Cached = new WaveformTrace(name, trace.Kind, trace.SampleRateHz, trace.ToArray());
                trace.CachedVersion = trace.Version;
            }

            result[index++] = trace.Cached;
        }

        return result;
    }
    private Dictionary<string, double> EnsureValues() => _values ??= Parameters.ToDictionary(static parameter => parameter.Key, static parameter => parameter.Default, StringComparer.Ordinal);
    private sealed record TraceData(TraceKind Kind, double SampleRateHz)
    {
        // Pierścień 4096 próbek: List.RemoveAt(0) kosztowałoby kopię całej listy przy każdej próbce audio (44,1 kHz).
        private readonly float[] _ring = new float[4096];
        private int _head;
        public void Add(float value)
        {
            if (Version == 0) Array.Fill(_ring, value);
            _ring[_head] = value;
            _head = (_head + 1) % _ring.Length;
            Version++;
        }
        public float[] ToArray()
        {
            var result = new float[_ring.Length];
            for (var i = 0; i < _ring.Length; i++) result[i] = _ring[(_head + i) % _ring.Length];
            return result;
        }
        public long Version { get; private set; }
        public WaveformTrace? Cached { get; set; }
        public long CachedVersion { get; set; } = -1;
    }
}
