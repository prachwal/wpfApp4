using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje liczniki T1/T2, sygnał PB7 i zliczanie impulsów PB6 układu VIA 6522.</summary>
public sealed class Via6522TimersDemo : ChipDemo
{
    private Via6522 _via = new();
    private byte _lastIfr;
    private bool _lastPb7;
    private bool _pb6 = true;
    public override string Id => "via6522.timers";
    public override string Chip => "VIA 6522";
    public override string Group => "Wspólne 65xx";
    public override string Title => "VIA 6522 — T1, T2 i PB7";
    public override string Description => "Sprawdza liczniki T1/T2, PB7 i wejście impulsów PB6 układu VIA 6522.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("t1Mode", "Tryb T1", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0,"one-shot"),new(1,"free-run"),new(2,"one-shot + PB7"),new(3,"free-run + PB7")]),
        new("t1Latch", "T1 latch", DemoParameterKind.Number, 1000, 2, 65535),
        new("t2Mode", "Tryb T2", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0,"one-shot"),new(1,"zliczanie PB6")]),
        new("t2Latch", "T2 latch", DemoParameterKind.Number, 1000, 1, 65535),
        new("pb6Pulse", "Impuls PB6", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("t1once", "T1 — jednorazowo (one-shot)", "T1 zgłasza przerwanie raz po N+2 taktach i zatrzymuje się.",
            new Dictionary<string, double> { ["t1Mode"] = 0, ["t1Latch"] = 100 }, ["t1Latch"]),
        new("t1free", "T1 — ciągły (free-run)", "T1 przeładowuje się z zatrzasku i zgłasza przerwanie co N+2 takty.",
            new Dictionary<string, double> { ["t1Mode"] = 1, ["t1Latch"] = 100 }, ["t1Latch"]),
        new("t1pb7", "T1 — free-run z PB7", "Każdy timeout T1 odwraca PB7, więc sygnał na PB7 jest prostokątny o okresie 2×(N+2).",
            new Dictionary<string, double> { ["t1Mode"] = 3, ["t1Latch"] = 100 }, ["t1Latch"]),
        new("t1pb7once", "T1 — one-shot z PB7", "W trybie jednorazowym PB7 spada do zera przy zapisie T1C-H i wraca do jedynki po timeoucie T1.",
            new Dictionary<string, double> { ["t1Mode"] = 2, ["t1Latch"] = 100 }, ["t1Latch"]),
        new("t2once", "T2 — jednorazowo (one-shot)", "T2 zgłasza przerwanie raz po N+2 taktach.",
            new Dictionary<string, double> { ["t2Mode"] = 0, ["t2Latch"] = 100 }, ["t2Latch"]),
        new("t2pb6", "T2 — zliczanie impulsów PB6", "T2 liczy opadające zbocza na PB6; po N impulsach zgłasza przerwanie.",
            new Dictionary<string, double> { ["t2Mode"] = 1, ["t2Latch"] = 2 }, ["t2Latch", "pb6Pulse"]),
        new("sr", "SR — przesuwanie pod T2", "Rejestr przesuwny w trybie wyjścia pod T2 (ACR b4–b2 = 101) wysyła bity MSB-first na CB2 co 2×(T2L+2) taktów, a po ośmiu zgłasza IFR2.",
            null, []),
        new("ca1cb1", "CA1 i CB1 — zbocza i flagi", "PCR b0 i b4 wybierają aktywne zbocze CA1 i CB1; zbocze ustawia IFR1/IFR4, a odczyt ORA/ORB je kasuje.",
            null, []),
        new("irq", "Przerwania: IER i IFR", "IER odmaskowuje źródła przerwań; IFR b7 pokazuje IRQ tylko dla flag odmaskowanych w IER.",
            new Dictionary<string, double> { ["t1Mode"] = 0, ["t1Latch"] = 2 }, ["t1Latch"]),
        new("ddr", "Porty A i B: DDR", "DDRA/DDRB wybierają wyjścia (z ORA/ORB) i wejścia (z pinów).",
            null, []),
    ];

    protected override void OnReset() => Configure();

    protected override void OnStep(long cycles)
    {
        _via.Advance(cycles);
        var ifr = _via.Peek(13);
        if ((ifr & 0x40) != 0 && (_lastIfr & 0x40) == 0) Record("IFR6", "T1 timeout");
        if ((ifr & 0x20) != 0 && (_lastIfr & 0x20) == 0) Record("IFR5", "T2 timeout");
        _lastIfr = ifr;
        var pb7 = (_via.PortBOutput & 0x80) != 0;
        Trace("PB7", TraceKind.Digital, ClockHz, pb7 ? 1 : 0);
        Trace("IRQ", TraceKind.Digital, ClockHz, _via.Irq ? 1 : 0);
        Trace("PB6", TraceKind.Digital, ClockHz, _pb6 ? 1 : 0);
        if (pb7 != _lastPb7) Record("PB7", pb7 ? "↑" : "↓");
        _lastPb7 = pb7;
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "t1once" => T1OnceChecks(cancellationToken),
        "t1free" => T1FreeRunChecks(cancellationToken),
        "t1pb7" => T1Pb7Checks(cancellationToken),
        "t1pb7once" => T1Pb7OnceChecks(cancellationToken),
        "t2once" => T2OnceChecks(cancellationToken),
        "t2pb6" => T2PulseCountChecks(cancellationToken),
        "sr" => ShiftRegisterChecks(cancellationToken),
        "ca1cb1" => Ca1Cb1Checks(cancellationToken),
        "irq" => InterruptChecks(cancellationToken),
        "ddr" => PortDirectionChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> T1OnceChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(14, 0xC0); via.Write(6, 100); via.Write(7, 0); via.Write(5, 0);
        via.Advance(101); var early = (via.Read(13) & 0x40) == 0;
        via.Advance(1);
        yield return DemoCheck.True("T1 one-shot po N+2", early && (via.Read(13) & 0x40) != 0, "IFR6 po 102 taktach", $"IFR={via.Read(13):X2}");
    }

    private static IEnumerable<DemoCheck> T1FreeRunChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(11, 0x40); via.Write(14, 0xC0); via.Write(6, 100); via.Write(7, 0); via.Write(5, 0);
        var periodCount = 0;
        for (var period = 0; period < 10; period++)
        {
            via.Advance(102);
            if ((via.Read(13) & 0x40) != 0) periodCount++;
            via.Write(13, 0x40);
        }
        yield return DemoCheck.Equal("T1 free-run: 10 timeoutów", 10, periodCount);
    }

    private static IEnumerable<DemoCheck> T1Pb7Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(2, 0x80); via.Write(11, 0xC0); via.Write(6, 100); via.Write(7, 0); via.Write(5, 0);
        var pb7Start = (via.PortBOutput & 0x80) != 0;
        via.Advance(102); var pb7Half = (via.PortBOutput & 0x80) != 0;
        via.Advance(102); var pb7Full = (via.PortBOutput & 0x80) != 0;
        yield return DemoCheck.True("T1 free-run PB7", !pb7Start && pb7Half && !pb7Full, "PB7 zmienia stan co 102 takty", $"{pb7Start}/{pb7Half}/{pb7Full}");
    }

    private static IEnumerable<DemoCheck> T2OnceChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(14, 0xA0); via.Write(8, 100); via.Write(9, 0);
        via.Advance(101); var t2Early = (via.Read(13) & 0x20) == 0;
        via.Advance(1);
        yield return DemoCheck.True("T2 one-shot po N+2", t2Early && (via.Read(13) & 0x20) != 0, "IFR5 po 102 taktach", $"IFR={via.Read(13):X2}");
    }

    private static IEnumerable<DemoCheck> T1Pb7OnceChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(11, 0x80); via.Write(2, 0x80); via.Write(6, 100); via.Write(7, 0); via.Write(5, 0);
        var low = (via.PortBOutput & 0x80) == 0;
        via.Advance(101); var stillLow = (via.PortBOutput & 0x80) == 0;
        via.Advance(1); var high = (via.PortBOutput & 0x80) != 0;
        via.Advance(300); var stays = (via.PortBOutput & 0x80) != 0;
        yield return DemoCheck.True("T1 one-shot: PB7 niski do timeoutu, potem wysoki", low && stillLow && high && stays, "PB7: 0 po zapisie, 0 po N+1, 1 po N+2 i bez dalszych zmian", $"{low}/{stillLow}/{high}/{stays}");
    }

    private static IEnumerable<DemoCheck> ShiftRegisterChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Cb2OutputChanged += static _ => { }; // z podpiętym zdarzeniem układ przesuwa bit po bicie, a nie hurtowo
        via.Write(11, 0x14); via.Write(8, 2); via.Write(10, 0xA5);
        var early = (via.Read(13) & 0x04) != 0;
        var samples = new List<bool>();
        for (var bit = 0; bit < 8; bit++) { via.Advance(8); samples.Add(via.Cb2); }
        var done = (via.Read(13) & 0x04) != 0;
        yield return DemoCheck.True("SR pod T2: IFR2 dopiero po ośmiu bitach", !early && done, "IFR2 = 0 po zapisie SR, 1 po 8 okresach", $"{early}/{done}");
        var sent = 0; for (var bit = 0; bit < 8; bit++) sent = (sent << 1) | (samples[bit] ? 1 : 0);
        yield return DemoCheck.Equal("SR pod T2: bity 0xA5 MSB-first na CB2", 0xA5, sent);
    }

    private static IEnumerable<DemoCheck> Ca1Cb1Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(12, 0x00); via.Write(14, 0x82);
        via.SetCa1(true); var risingIgnored = (via.Read(13) & 0x02) == 0;
        via.SetCa1(false); var fallingSets = (via.Read(13) & 0x02) != 0 && via.Irq;
        via.Read(1); var clearedByOra = (via.Read(13) & 0x02) == 0 && !via.Irq;
        yield return DemoCheck.True("CA1: PCR b0=0 reaguje na zbocze opadające, ORA kasuje", risingIgnored && fallingSets && clearedByOra, "IFR1: 0 po ↑, 1 po ↓ z IRQ, 0 po odczycie ORA", $"{risingIgnored}/{fallingSets}/{clearedByOra}");

        via = new Via6522();
        via.Write(12, 0x10); via.Write(14, 0x90);
        via.SetCb1(true); var risingSets = (via.Read(13) & 0x10) != 0 && via.Irq;
        via.Read(0); var clearedByOrb = (via.Read(13) & 0x10) == 0 && !via.Irq;
        yield return DemoCheck.True("CB1: PCR b4=1 reaguje na zbocze narastające, ORB kasuje", risingSets && clearedByOrb, "IFR4: 1 po ↑ z IRQ, 0 po odczycie ORB", $"{risingSets}/{clearedByOrb}");
    }

    private static IEnumerable<DemoCheck> T2PulseCountChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(11, 0x20); via.Write(2, 0); via.Write(8, 2); via.Write(9, 0);
        via.PortBInput = 0x40;
        for (var pulse = 0; pulse < 3; pulse++) { via.PortBInput = 0x40; via.PortBInput = 0; }
        yield return DemoCheck.True("T2 PB6 zlicza zbocza opadające", (via.Read(13) & 0x20) != 0, "IFR5 po 3 zboczach dla latch=2", $"IFR={via.Read(13):X2}");
    }

    private static IEnumerable<DemoCheck> InterruptChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        via.Write(14, 0xC0); via.Write(6, 2); via.Write(7, 0); via.Write(5, 0); via.Advance(4);
        yield return DemoCheck.True("IER steruje linią IRQ", (via.Read(13) & 0x40) != 0 && via.Irq, "IFR6=1 i IER6=1 daje IRQ", $"IFR={via.Read(13):X2}, IRQ={via.Irq}");

        cancellationToken.ThrowIfCancellationRequested();
        yield return DemoCheck.Equal("Zapis maski IER", (byte)0xC0, via.Read(14));

        // IER: zapis z b7=0 kasuje wskazane bity; IFR b7 pokazuje IRQ tylko dla flag odmaskowanych w IER.
        via = new Via6522();
        via.Write(14, 0xC0); via.Write(14, 0x40);
        yield return DemoCheck.Equal("Zapis z b7=0 kasuje bit IER", (byte)0x80, via.Read(14));

        via = new Via6522();
        via.Write(14, 0x40); via.Write(6, 2); via.Write(5, 0); via.Advance(4);
        var maskedIfr = via.Read(13);
        via.Write(14, 0xC0);
        var enabledIfr = via.Read(13);
        yield return DemoCheck.True("IFR b7 = IRQ (IFR & IER)", (maskedIfr & 0xC0) == 0x40 && (enabledIfr & 0xC0) == 0xC0, "bez maski IFR6=1, b7=0; z maską b7=1", $"{maskedIfr:X2} / {enabledIfr:X2}");
    }

    private static IEnumerable<DemoCheck> PortDirectionChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Porty: DDR wybiera wyjścia (z ORA/ORB) i wejścia (z pinów).
        var via = new Via6522();
        via.Write(3, 0x0F); via.Write(1, 0x0A); via.PortAInput = 0xF0;
        yield return DemoCheck.Equal("DDRA: wyjścia z ORA, wejścia z pinów", (byte)0xFA, via.Peek(1));

        via = new Via6522();
        via.Write(2, 0x0F); via.Write(0, 0x05); via.PortBInput = 0xF0;
        yield return DemoCheck.Equal("DDRB: wyjścia z ORB, wejścia z pinów", (byte)0xF5, via.Peek(0));
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "pb6Pulse" && value != 0)
        {
            _pb6 = false; _via.PortBInput = 0; Record("PB6", "zbocze opadające");
            _pb6 = true; _via.PortBInput = 0x40;
        }
        else if (key is "t1Mode" or "t1Latch" or "t2Mode" or "t2Latch") Configure();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [new("T1C-L",4,_via.Peek(4)),new("T1C-H",5,_via.Peek(5)),new("T1L-L",6,_via.Peek(6)),new("T1L-H",7,_via.Peek(7)),new("T2C-L",8,_via.Peek(8)),new("T2C-H",9,_via.Peek(9)),new("ACR",11,_via.Peek(11)),new("IFR",13,_via.Peek(13)),new("IER",14,_via.Peek(14))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("PB7",(_via.PortBOutput&0x80)!=0,LedColor.Green),new("IRQ",_via.Irq,LedColor.Red),new("IFR6",(_via.Peek(13)&0x40)!=0,LedColor.Amber),new("IFR5",(_via.Peek(13)&0x20)!=0,LedColor.Amber)];

    private void Configure()
    {
        _via = new Via6522();
        var mode = (int)Values["t1Mode"];
        var acr = (byte)((mode & 1) != 0 ? 0x40 : 0);
        if ((mode & 2) != 0) acr |= 0x80;
        if (Values["t2Mode"] != 0) acr |= 0x20;
        _via.Write(11, acr);
        _via.Write(2, (byte)((mode & 2) != 0 ? 0x80 : 0));
        _via.Write(14, 0xC0);
        var t1 = (ushort)Values["t1Latch"];
        _via.Write(6, (byte)t1); _via.Write(7, (byte)(t1 >> 8)); _via.Write(5, (byte)(t1 >> 8));
        var t2 = (ushort)Values["t2Latch"];
        _via.Write(8, (byte)t2); _via.Write(9, (byte)(t2 >> 8));
        _via.PortBInput = 0x40;
        _lastIfr = 0; _lastPb7 = (_via.PortBOutput & 0x80) != 0; _pb6 = true;
    }
}
