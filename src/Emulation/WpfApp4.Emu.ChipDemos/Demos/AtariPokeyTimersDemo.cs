using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Timery POKEY: dzielniki 64 kHz / 15 kHz / 1,79 MHz, łączenie kanałów w licznik 16-bitowy (AUDCTL), filtr górnoprzepustowy,
/// generator RANDOM (17- i 9-bitowy) oraz przerwania IRQEN/IRQST. Źródło: Atari Hardware Manual (CO14887), rozdz. 6 „POKEY".
/// </summary>
public sealed class AtariPokeyTimersDemo : ChipDemo
{
    // Okres timera w cyklach maszyny: 64 kHz = 28 cykli na impuls, 15 kHz = 114, 1,79 MHz = 1 (z poprawką +4 dla 8 bitów, +7 dla 16).
    private const int Divider64k = 28, Divider15k = 114;
    private readonly AtariPokey _pokey = new();
    private long _lastIrqCycle = -1;

    public override string Id => "atari.pokey.timers";
    public override string Chip => "POKEY";
    public override string Group => "Atari 800";
    public override string Title => "Atari POKEY — timery, przerwania i RANDOM";
    public override string Description => "Timer 1 odlicza AUDF1 + 1 impulsów wybranego zegara, a po zakończeniu zgłasza IRQ (IRQST bit 0 = 0). Demo ponownie uzbraja IRQ i zapisuje okres.";
    public override long ClockHz => AtariPokey.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("base", "Zegar bazowy (AUDCTL b0, b6)", DemoParameterKind.Choice, 0, 0, 2, Choices: [new(0, "64 kHz (÷28)"), new(1, "15 kHz (÷114)"), new(2, "1,79 MHz (+4)")]),
        new("audf", "AUDF1", DemoParameterKind.Number, 9, 0, 255),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("timers", "Timery 64 kHz, 15 kHz i 1,79 MHz", "Okres przerwania timera 1 wynosi (AUDF1 + 1) × 28 cykli (64 kHz), × 114 (15 kHz) albo AUDF1 + 4 (1,79 MHz).", null, ["base", "audf"]),
        new("link16", "Licznik 16-bitowy", "AUDCTL b4 łączy kanały 1 i 2: okres = (AUDF2 × 256 + AUDF1 + 1) impulsów (z zegarem 1,79 MHz AUDCTL b6: + 7 cykli).", null, []),
        new("highpass", "Filtr górnoprzepustowy", "AUDCTL b2 (kanał 1 taktowany kanałem 3) zmienia przebieg wyjściowy względem czystego kanału 1.", null, []),
        new("random", "Generator RANDOM", "RANDOM pokazuje 8 bitów rejestru wielomianowego 17-bitowego albo 9-bitowego (AUDCTL b7); w trybie INIT daje $FF.", null, []),
        new("irq", "IRQEN i IRQST", "Timery 1, 2 i 4 zerują bity 0, 1 i 2 IRQST (aktywne niskim), ale tylko dla bitów włączonych w IRQEN; zapis IRQEN kasuje zatrzask.", null, []),
    ];

    protected override void OnReset()
    {
        _pokey.Reset();
        _lastIrqCycle = -1;
        Arm();
    }

    protected override void OnParameterChanged(string key, double value) => OnReset();

    private void Arm()
    {
        var baseMode = (int)Values["base"];
        _pokey.Write(0x0F, 3);
        _pokey.Write(8, baseMode switch { 1 => 1, 2 => 0x40, _ => 0 });
        _pokey.Write(0, (byte)Values["audf"]);
        _pokey.Write(0x0E, 0x01);
        _pokey.Write(9, 0);
    }

    protected override void OnStep(long cycles)
    {
        var start = Cycle;
        for (var i = 0L; i < cycles; i++)
        {
            _pokey.Advance(1);
            if (!_pokey.Irq) continue;
            var now = start + i + 1;
            var period = _lastIrqCycle < 0 ? 0 : now - _lastIrqCycle;
            Record("IRQ", _lastIrqCycle < 0 ? "pierwsze przerwanie timera 1" : $"okres {period} cykli");
            _lastIrqCycle = now;
            _pokey.Write(0x0E, 0);
            _pokey.Write(0x0E, 0x01);
        }
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("AUDF1", 0x00, _pokey.ReadAudioRegister(0)), new("AUDF2", 0x02, _pokey.ReadAudioRegister(2)),
        new("AUDCTL", 0x08, _pokey.ReadAudioRegister(8)), new("IRQEN", 0x0E, _pokey.ReadAudioRegister(0x0E)),
        new("IRQST", 0x0E, _pokey.Read(0x0E)), new("SKCTL", 0x0F, _pokey.ReadAudioRegister(0x0F)),
    ];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "timers" => TimerChecks(),
            "link16" => LinkChecks(),
            "highpass" => HighPassChecks(),
            "random" => RandomChecks(),
            "irq" => IrqChecks(),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    private static AtariPokey Started(byte audctl, byte f1, byte f2 = 0, byte f3 = 0, byte f4 = 0, byte irqen = 1)
    {
        var pokey = new AtariPokey();
        pokey.Write(0x0F, 3);
        pokey.Write(8, audctl);
        pokey.Write(0, f1);
        pokey.Write(2, f2);
        pokey.Write(4, f3);
        pokey.Write(6, f4);
        pokey.Write(0x0E, irqen);
        pokey.Write(9, 0);
        return pokey;
    }

    /// <summary>Okres między dwoma kolejnymi przerwaniami w cyklach maszyny (pierwsze zawiera opóźnienie startu).</summary>
    private static int Period(AtariPokey pokey, byte irqen)
    {
        var first = -1;
        for (var cycle = 1; cycle < 3_000_000; cycle++)
        {
            pokey.Advance(1);
            if (!pokey.Irq) continue;
            if (first < 0)
            {
                first = cycle;
                pokey.Write(0x0E, 0);
                pokey.Write(0x0E, irqen);
            }
            else return cycle - first;
        }
        return -1;
    }

    private static IEnumerable<DemoCheck> TimerChecks()
    {
        yield return DemoCheck.Equal("64 kHz, AUDF1 = 9: (9 + 1) × 28 cykli", 10 * Divider64k, Period(Started(0, 9), 1));
        yield return DemoCheck.Equal("64 kHz, AUDF1 = 0: najkrótszy okres 28 cykli", Divider64k, Period(Started(0, 0), 1));
        yield return DemoCheck.Equal("15 kHz (AUDCTL b0), AUDF1 = 9: (9 + 1) × 114 cykli", 10 * Divider15k, Period(Started(1, 9), 1));
        yield return DemoCheck.Equal("1,79 MHz (AUDCTL b6), AUDF1 = 9: 9 + 4 cykli", 13, Period(Started(0x40, 9), 1));
        yield return DemoCheck.Equal("1,79 MHz, AUDF1 = 20: 20 + 4 cykli", 24, Period(Started(0x40, 20), 1));
        yield return DemoCheck.Equal("Kanał 2 (IRQEN b1), AUDF2 = 4, 64 kHz: 5 × 28 cykli", 5 * Divider64k, Period(Started(0, 0, 4, irqen: 2), 2));
        yield return DemoCheck.Equal("Kanał 4 (IRQEN b2), AUDF4 = 4, 64 kHz: 5 × 28 cykli", 5 * Divider64k, Period(Started(0, 0, 0, 0, 4, 4), 4));
    }

    private static IEnumerable<DemoCheck> LinkChecks()
    {
        yield return DemoCheck.Equal("Kanały 1+2 (AUDCTL b4), AUDF2:AUDF1 = 0103, 64 kHz: (259 + 1) × 28", 260 * Divider64k, Period(Started(0x10, 3, 1, irqen: 2), 2));
        yield return DemoCheck.Equal("Kanały 1+2 z zegarem 1,79 MHz (b4 + b6): 259 + 7 cykli", 266, Period(Started(0x50, 3, 1, irqen: 2), 2));
    }

    private static IEnumerable<DemoCheck> HighPassChecks()
    {
        var plain = Pcm(0);
        var filtered = Pcm(0x04);
        yield return DemoCheck.True("Filtr (AUDCTL b2) zmienia przebieg kanału 1", !plain.AsSpan().SequenceEqual(filtered), "inne próbki", plain.AsSpan().SequenceEqual(filtered) ? "te same próbki" : "inne próbki");
        yield return DemoCheck.True("Kanał 1 bez filtra gra (próbki niezerowe)", plain.Any(static sample => sample != 0), "próbki niezerowe", "cisza");
    }

    private static short[] Pcm(byte audctl)
    {
        var pokey = new AtariPokey();
        pokey.Write(0x0F, 3);
        pokey.Write(8, audctl);
        pokey.Write(0, 20);
        pokey.Write(1, 0xA8);
        pokey.Write(4, 80);
        pokey.Write(5, 0xA0);
        pokey.Write(9, 0);
        pokey.Advance(AtariPokey.ClockHz / 20);
        var pcm = new short[2205];
        pokey.ReadSamples(pcm);
        return pcm;
    }

    private static IEnumerable<DemoCheck> RandomChecks()
    {
        var init = new AtariPokey();
        init.Write(0x0F, 0);
        init.Advance(500);
        yield return DemoCheck.Equal("RANDOM w trybie INIT (SKCTL = 0) = $FF", 0xFF, init.Read(0x0A));

        var poly17 = RandomSequence(0x00);
        var poly9 = RandomSequence(0x80);
        yield return DemoCheck.True("Wielomian 17-bitowy daje zmienne wartości", poly17.Distinct().Count() > 8, "ponad 8 różnych bajtów", $"{poly17.Distinct().Count()} różnych");
        yield return DemoCheck.True("AUDCTL b7 (9 bitów) zmienia ciąg RANDOM", !poly17.SequenceEqual(poly9), "inny ciąg", "inny ciąg");

        // Rejestr 9-bitowy ma okres 511 taktów 1,79 MHz: odczyt po 511 cyklach daje tę samą wartość.
        var a = new AtariPokey();
        a.Write(0x0F, 3);
        a.Write(8, 0x80);
        a.Advance(1000);
        var before = a.Read(0x0A);
        a.Advance(511);
        var after = a.Read(0x0A);
        yield return DemoCheck.Equal("Wielomian 9-bitowy: okres 511 taktów", before, after);
    }

    private static byte[] RandomSequence(byte audctl)
    {
        var pokey = new AtariPokey();
        pokey.Write(0x0F, 3);
        pokey.Write(8, audctl);
        pokey.Advance(2000);
        var values = new byte[32];
        for (var i = 0; i < values.Length; i++)
        {
            pokey.Advance(37);
            values[i] = pokey.Read(0x0A);
        }
        return values;
    }

    private static IEnumerable<DemoCheck> IrqChecks()
    {
        var pokey = new AtariPokey();
        pokey.Write(0x0F, 3);
        yield return DemoCheck.Equal("IRQST po resecie: wszystkie bity nieaktywne ($F7)", 0xF7, pokey.Read(0x0E));

        pokey.Write(0x0E, 0x01);
        pokey.Write(0, 9);
        pokey.Write(9, 0);
        pokey.Advance(400);
        yield return DemoCheck.Equal("Timer 1 zerował bit 0 IRQST ($F6)", 0xF6, pokey.Read(0x0E));
        yield return DemoCheck.True("Linia IRQ aktywna po timerze 1", pokey.Irq, "IRQ = 1", pokey.Irq ? "IRQ = 1" : "IRQ = 0");

        pokey.Write(0x0E, 0);
        pokey.Write(0x0E, 0x01);
        yield return DemoCheck.Equal("Zapis IRQEN kasuje zatrzask IRQST ($F7)", 0xF7, pokey.Read(0x0E));
        yield return DemoCheck.True("Linia IRQ opadła po skasowaniu", !pokey.Irq, "IRQ = 0", pokey.Irq ? "IRQ = 1" : "IRQ = 0");

        // Wyłączony bit w IRQEN: timer biegnie, ale nie zgłasza przerwania.
        var masked = new AtariPokey();
        masked.Write(0x0F, 3);
        masked.Write(0x0E, 0);
        masked.Write(0, 9);
        masked.Write(9, 0);
        masked.Advance(400);
        yield return DemoCheck.True("Timer 1 przy IRQEN = 0 nie zgłasza przerwania", !masked.Irq && (masked.Read(0x0E) & 0x01) != 0, "IRQ = 0, bit 0 = 1", $"IRQ = {(masked.Irq ? 1 : 0)}, IRQST = {masked.Read(0x0E):X2}");

        // Kanał 2 i 4 ustawiają bity 1 i 2.
        var t24 = Started(0, 0, 4, 0, 4, 0x06);
        t24.Advance(400);
        yield return DemoCheck.Equal("Timery 2 i 4 zerują bity 1 i 2 ($F1)", 0xF1, t24.Read(0x0E));
    }
}
