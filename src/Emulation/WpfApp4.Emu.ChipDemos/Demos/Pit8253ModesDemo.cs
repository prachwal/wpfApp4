using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje tryby pracy i wejście GATE kanału 2 układu PIT 8253. Checki mierzą przebiegi OUT (takty PIT = 4 takty CPU) względem datasheetu Intela.</summary>
public sealed class Pit8253ModesDemo : ChipDemo
{
    private const int Channel = 2;
    private const int CyclesPerTick = Pit8253.InputClockDivider;
    private const long CpuClockHz = 4_772_727;
    private Pit8253 _pit = new();
    private ushort _latchedCount;
    public override string Id => "pit8253.modes";
    public override string Chip => "PIT 8253";
    public override string Group => "IBM PC";
    public override string Title => "PIT 8253 — tryby liczników";
    public override string Description => "Konfiguruje kanał 2, pokazuje wyjście OUT i sprawdza przebiegi trybów 0–5, zatrzask, dostęp lo/hi i tryb BCD.";
    public override long ClockHz => CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("channel", "Kanał", DemoParameterKind.Choice, 2, 0, 2, Choices: [new(0, "0"), new(1, "1"), new(2, "2")]),
        new("mode", "Tryb", DemoParameterKind.Choice, 3, 0, 5, Choices: Enumerable.Range(0, 6).Select(static mode => new DemoChoice(mode, $"{mode}")).ToArray()),
        new("divisor", "Dzielnik", DemoParameterKind.Number, 1193, 2, 65535),
        new("gate", "GATE", DemoParameterKind.Toggle, 1),
        new("trigger", "Wyzwól GATE", DemoParameterKind.Action, 0),
        new("latch", "Zatrzaśnij licznik", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("mode0", "Tryb 0 — przerwanie po N", "Licznik ładuje N, OUT idzie w górę po N taktach. Sprawdza też dostęp lo, hi i tryb BCD.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 0, ["divisor"] = 100 }, ["divisor"]),
        new("mode1", "Tryb 1 — monostabilny (GATE)", "Zbocze narastające GATE uruchamia odliczanie; OUT spada na czas odliczania.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 1, ["divisor"] = 100, ["gate"] = 1 }, ["divisor", "gate", "trigger"]),
        new("mode2", "Tryb 2 — generator impulsów (IRQ0)", "Licznik ładuje N i co N taktów daje jednotaktowy impuls LOW; tak BIOS taktuje zegar 18,2 Hz.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 2, ["divisor"] = 100, ["gate"] = 1 }, ["divisor", "gate"]),
        new("mode3", "Tryb 3 — fala prostokątna (głośniczek)", "OUT jest wysoki przez połowę N taktów, potem niski; nieparzyste N daje wysoki o takt dłuższy.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 3, ["divisor"] = 100 }, ["divisor"]),
        new("mode4", "Tryb 4 — strobe programowy", "Po N taktach od załadowania jeden impuls LOW na 1 takt, bez powtórek.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 4, ["divisor"] = 100 }, ["divisor"]),
        new("mode5", "Tryb 5 — strobe sprzętowy", "Impuls LOW po N taktach od zbocza GATE; bez wyzwolenia brak impulsu.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 5, ["divisor"] = 100, ["gate"] = 0 }, ["divisor", "gate", "trigger"]),
        new("latch", "Zatrzask licznika w biegu", "Licznik 1234h po 16 taktach daje 1224h w zatrzasku; drugi zatrzask przed odczytem jest ignorowany.",
            new Dictionary<string, double> { ["channel"] = Channel, ["mode"] = 0, ["divisor"] = 0x1234 }, ["divisor", "latch"]),
    ];

    protected override void OnReset() => Configure();
    protected override void OnStep(long cycles)
    {
        _pit.Advance(cycles);
        for (var channel = 0; channel < 3; channel++) Trace($"OUT{channel}", TraceKind.Digital, ClockHz / Pit8253.InputClockDivider, _pit.GetOutput(channel) ? 1 : 0);
        Trace("GATE", TraceKind.Digital, ClockHz / Pit8253.InputClockDivider, (float)Values["gate"]);
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "mode0" => Mode0Checks(cancellationToken),
        "mode1" => Mode1Checks(cancellationToken),
        "mode2" => Mode2Checks(cancellationToken),
        "mode3" => Mode3Checks(cancellationToken),
        "mode4" => Mode4Checks(cancellationToken),
        "mode5" => Mode5Checks(cancellationToken),
        "latch" => LatchChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> Mode0Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(0, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 0: OUT przechodzi w górę po N taktach od załadowania (N = 100).
        var h0 = Probed(Program(0, 100));
        RunTicks(h0, 200);
        yield return DemoCheck.Equal("Tryb 0: OUT ↑ po N taktach", 100L, FirstTick(Ticks(h0, true)));

        // Dostęp lo-only: 0x34 − 10 taktów = 0x2A.
        var lo = Program(0, 0x34, access: 1);
        lo.Advance(CyclesPerTick * 10L);
        yield return DemoCheck.Equal("Dostęp lo-only: odczyt 2A po 10 taktach", 0x2A, lo.In(0x40 + Channel));

        // Dostęp hi-only: zapis 0x12 daje licznik 0x1200, odczyt hi = 12.
        var hi = Program(0, 0x1200, access: 2);
        yield return DemoCheck.Equal("Dostęp hi-only: zapis 12 → odczyt 12", 0x12, hi.In(0x40 + Channel));

        // BCD: słowo 0100 (BCD) to 100 taktów.
        var h0Bcd = Probed(Program(0, 0x0100, bcd: true));
        RunTicks(h0Bcd, 120);
        yield return DemoCheck.Equal("BCD: 0100 = 100 taktów", 100L, FirstTick(Ticks(h0Bcd, true)));
    }

    private static IEnumerable<DemoCheck> Mode1Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(1, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 1: GATE wyzwala impuls; OUT spada po wyzwoleniu i rośnie po N taktach.
        var pit1 = Program(1, 100);
        var h1 = Probed(pit1);
        pit1.SetGate(Channel, false); pit1.SetGate(Channel, true);
        RunTicks(h1, 200);
        yield return DemoCheck.Equal("Tryb 1: OUT ↑ po N taktach od wyzwolenia", 100L, FirstTick(Ticks(h1, true)));

        // Tryb 1: ponowne zbocze GATE w 50. takcie restartuje licznik, więc OUT ↑ w 150. takcie.
        var pit1Retrigger = Program(1, 100);
        var h1Retrigger = Probed(pit1Retrigger);
        pit1Retrigger.SetGate(Channel, false); pit1Retrigger.SetGate(Channel, true);
        RunTicks(h1Retrigger, 50);
        pit1Retrigger.SetGate(Channel, false); pit1Retrigger.SetGate(Channel, true);
        RunTicks(h1Retrigger, 200);
        yield return DemoCheck.Equal("Tryb 1: ponowne wyzwolenie restartuje N", 150L, FirstTick(Ticks(h1Retrigger, true)));

        // Tryb 1: GATE w stan niski nie przerywa odliczania (tylko zbocze narastające wyzwala).
        var pit1Gate = Program(1, 100);
        var h1Gate = Probed(pit1Gate);
        pit1Gate.SetGate(Channel, false); pit1Gate.SetGate(Channel, true);
        RunTicks(h1Gate, 50);
        pit1Gate.SetGate(Channel, false);
        RunTicks(h1Gate, 150);
        yield return DemoCheck.Equal("Tryb 1: GATE w 0 nie przerywa odliczania", 100L, FirstTick(Ticks(h1Gate, true)));
    }

    private static IEnumerable<DemoCheck> Mode2Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(2, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 2: OUT spada na 1 takt co N taktów (N = 100, parzyste).
        var h2 = Probed(Program(2, 100));
        RunTicks(h2, 350);
        var falling2 = Ticks(h2, false);
        yield return DemoCheck.Equal("Tryb 2: OUT ↓ po N taktach", 100L, FirstTick(falling2));
        yield return DemoCheck.Equal("Tryb 2: LOW trwa 1 takt", 1L, FirstTick(Ticks(h2, true)) - FirstTick(falling2));
        yield return DemoCheck.Within("Tryb 2: okres N = 100 taktów", 100, PeriodTicks(falling2), 0, "takt");

        // Tryb 2 z N nieparzystym (5): okres nadal N, LOW nadal 1 takt.
        var h2Odd = Probed(Program(2, 5));
        RunTicks(h2Odd, 30);
        yield return DemoCheck.Within("Tryb 2, N=5 (nieparzyste): okres 5 taktów", 5, PeriodTicks(Ticks(h2Odd, false)), 0, "takt");
    }

    private static IEnumerable<DemoCheck> Mode3Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(3, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 3: N parzyste (100) – połowa okresu wysoko i nisko.
        var h3 = Probed(Program(3, 100));
        RunTicks(h3, 300);
        var falling3 = Ticks(h3, false);
        yield return DemoCheck.Equal("Tryb 3, N=100 (parzyste): wysoki 50 taktów", 50L, FirstTick(falling3));
        yield return DemoCheck.Equal("Tryb 3, N=100 (parzyste): niski 50 taktów", 50L, FirstTick(Ticks(h3, true)) - FirstTick(falling3));

        // Tryb 3: N nieparzyste (101) – wysoki (N+1)/2 = 51, niski (N-1)/2 = 50.
        var h3Odd = Probed(Program(3, 101));
        RunTicks(h3Odd, 300);
        var falling3Odd = Ticks(h3Odd, false);
        yield return DemoCheck.Equal("Tryb 3, N=101 (nieparzyste): wysoki 51 taktów", 51L, FirstTick(falling3Odd));
        yield return DemoCheck.Equal("Tryb 3, N=101 (nieparzyste): niski 50 taktów", 50L, FirstTick(Ticks(h3Odd, true)) - FirstTick(falling3Odd));
    }

    private static IEnumerable<DemoCheck> Mode4Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(4, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 4: strobe programowy – jeden impuls LOW (1 takt) po N taktach, bez powtórek.
        var h4 = Probed(Program(4, 100));
        RunTicks(h4, 300);
        var falling4 = Ticks(h4, false);
        yield return DemoCheck.Equal("Tryb 4: strobe po N taktach", 100L, FirstTick(falling4));
        yield return DemoCheck.Equal("Tryb 4: strobe trwa 1 takt", 1L, FirstTick(Ticks(h4, true)) - FirstTick(falling4));
        yield return DemoCheck.Equal("Tryb 4: pojedynczy impuls (bez powtórek)", 1, falling4.Length);
    }

    private static IEnumerable<DemoCheck> Mode5Checks(CancellationToken cancellationToken)
    {
        foreach (var check in ModeWordChecks(5, cancellationToken)) yield return check;

        cancellationToken.ThrowIfCancellationRequested();
        // Tryb 5: strobe sprzętowy – bez GATE brak impulsu, po zboczu narastającym GATE (takt 10) LOW po N taktach.
        var pit5 = Program(5, 100);
        var h5 = Probed(pit5);
        RunTicks(h5, 10);
        yield return DemoCheck.Equal("Tryb 5: bez wyzwolenia brak impulsu", 0, Ticks(h5, false).Length);
        pit5.SetGate(Channel, false); pit5.SetGate(Channel, true);
        RunTicks(h5, 300);
        var falling5 = Ticks(h5, false);
        yield return DemoCheck.Equal("Tryb 5: strobe po N taktach od wyzwolenia", 100L, FirstTick(falling5) - 10);
        yield return DemoCheck.Equal("Tryb 5: strobe trwa 1 takt", 1L, FirstTick(Ticks(h5, true)) - FirstTick(falling5));
    }

    private static IEnumerable<DemoCheck> LatchChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Zatrzask: licznik 0x1234 po 16 taktach = 0x1224; drugi zatrzask przed odczytem jest ignorowany.
        var latch = Program(0, 0x1234);
        latch.Advance(CyclesPerTick * 16L);
        latch.Out(0x43, Channel << 6);
        latch.Advance(CyclesPerTick * 5L);
        latch.Out(0x43, Channel << 6);
        var latchedLow = latch.In(0x40 + Channel);
        var latchedHigh = latch.In(0x40 + Channel);
        yield return DemoCheck.Equal("Zatrzask lo/hi = 1224 (drugi zatrzask ignorowany)", 0x1224, latchedLow | (latchedHigh << 8));

        // Po odczycie zatrzasku odczyt bez zatrzasku daje bieżący stan: 0x1234 − 21 = 0x121F.
        var current = latch.In(0x40 + Channel) | (latch.In(0x40 + Channel) << 8);
        yield return DemoCheck.Equal("Odczyt po zatrzasku: bieżący licznik 121F", 0x121F, current);
    }

    /// <summary>Słowo sterujące trybu: po zapisie OUT jest niski tylko w trybie 0 i odczyt trybu zgadza się z zapisem.</summary>
    private static IEnumerable<DemoCheck> ModeWordChecks(int mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pit = Program(mode, 100);
        // Datasheet: po słowie sterującym OUT jest niski tylko w trybie 0; w trybach 1–5 jest wysoki.
        yield return DemoCheck.Equal($"Tryb {mode}: OUT po zapisie trybu", mode != 0, pit.GetOutput(Channel));
        yield return DemoCheck.Equal($"Tryb {mode}: słowo sterujące", mode, pit.GetMode(Channel));
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var channel = (int)Values["channel"];
        if (key == "trigger" && value != 0) { _pit.SetGate(channel, false); _pit.SetGate(channel, true); Record("GATE", $"zbocze narastające kanału {channel}"); }
        else if (key == "latch" && value != 0)
        {
            _pit.Out(0x43, (byte)(channel << 6));
            var low = _pit.In((ushort)(0x40 + channel));
            var high = _pit.In((ushort)(0x40 + channel));
            _latchedCount = (ushort)(low | (high << 8));
            Record("LATCH", $"licznik kanału {channel} = {_latchedCount:X4}");
        }
        else if (key == "gate") _pit.SetGate(channel, value != 0);
        else if (key is "channel" or "mode" or "divisor") Configure();
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("COUNT", (int)Values["channel"], (byte)_latchedCount, $"{_latchedCount:X4}"), new("MODE", (int)Values["channel"], (byte)_pit.GetMode((int)Values["channel"])), new("OUT", (int)Values["channel"], (byte)(_pit.GetOutput((int)Values["channel"]) ? 1 : 0))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => Enumerable.Range(0, 3).Select(channel => new DemoLed($"OUT{channel}", _pit.GetOutput(channel), LedColor.Green)).ToArray();

    private void Configure()
    {
        _pit = new Pit8253();
        _latchedCount = 0;
        var channel = (int)Values["channel"];
        var mode = (int)Values["mode"];
        _pit.Out(0x43, (byte)((channel << 6) | 0x30 | (mode << 1)));
        var divisor = (ushort)Values["divisor"];
        var port = (ushort)(0x40 + channel);
        _pit.Out(port, (byte)divisor); _pit.Out(port, (byte)(divisor >> 8));
        _pit.SetGate(channel, Values["gate"] != 0);
    }

    /// <summary>Programuje kanał 2 (access: 1 = lo, 2 = hi, 3 = lo/hi) i ładuje licznik.</summary>
    private static Pit8253 Program(int mode, int count, int access = 3, bool bcd = false)
    {
        var pit = new Pit8253();
        pit.Out(0x43, (byte)((Channel << 6) | (access << 4) | (mode << 1) | (bcd ? 1 : 0)));
        if (access is 1 or 3) pit.Out((ushort)(0x40 + Channel), (byte)count);
        if (access is 2 or 3) pit.Out((ushort)(0x40 + Channel), (byte)(count >> 8));
        return pit;
    }

    private static ChipHarness Probed(Pit8253 pit)
    {
        var harness = new ChipHarness(pit, CpuClockHz);
        harness.Probe("OUT", () => pit.GetOutput(Channel));
        return harness;
    }

    private static void RunTicks(ChipHarness harness, int ticks) => harness.Run(ticks * (long)CyclesPerTick, CyclesPerTick);

    /// <summary>Momenty zboczy OUT wyrażone w taktach PIT (zbocza harness-a są w taktach CPU).</summary>
    private static long[] Ticks(ChipHarness harness, bool rising) => harness.Edges("OUT", rising).Select(static cycle => cycle / CyclesPerTick).ToArray();

    private static long FirstTick(long[] ticks) => ticks.Length > 0 ? ticks[0] : -1;

    private static double PeriodTicks(long[] ticks) => ticks.Length < 2 ? 0 : (ticks[^1] - ticks[0]) / (double)(ticks.Length - 1);
}
