using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Port szeregowy Pauli (OCS): SERPER wyznacza czas znaku, SERDAT jest podwójnie buforowany (TBE/TSRE), SERDATR zawiera RBF, OVRUN i dziewiąty bit,
/// UARTBRK z ADKCON trzyma linię TxD w stanie niskim. Linie modemowe (DTR/RTS z CIA-B, CTS/DSR/DCD/RI z drugiej strony kabla) są stanem kabla, nie Pauli.
/// Znak trwa (SERPER+1)·2·10 cykli CPU (11 bitów w trybie 9-bitowym) — tak liczy <see cref="AmigaPaulaSerial"/>.
/// </summary>
public sealed class AmigaPaulaSerialDemo : ChipDemo
{
    private const long CpuHz = 7_093_790;
    private Rig _rig = new();

    public override string Id => "amiga.paula.serial";
    public override string Chip => "Paula UART";
    public override string Group => "Amiga";
    public override string Title => "Paula — port szeregowy (SERPER/SERDAT/SERDATR)";
    public override string Description => "Nadawanie i odbiór przez prawdziwy AmigaPaulaSerial: czas znaku z SERPER, podwójne buforowanie SERDAT, flagi TBE/TSRE/RBF/OVRN w SERDATR, ramka 9-bitowa, przerwanie linii (UARTBRK) i linie modemowe kabla.";
    public override long ClockHz => CpuHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("period", "SERPER (okres bitu − 1)", DemoParameterKind.Number, 368, 0, 0x7FFF, Unit: "kolorowe zegary"),
        new("nine", "Ramka 9-bitowa (SERPER bit 15)", DemoParameterKind.Toggle, 0),
        new("loopback", "Pętla zwrotna (WirePlug)", DemoParameterKind.Toggle, 1),
        new("break", "UARTBRK (ADKCON bit 11)", DemoParameterKind.Toggle, 0),
        new("data", "Dane SERDAT", DemoParameterKind.Number, 0x5A, 0, 0x1FF),
        new("send", "Zapisz SERDAT", DemoParameterKind.Action, 0),
        new("ack", "Potwierdź RBF (INTREQ bit 11)", DemoParameterKind.Action, 0),
        new("dtr", "DTR komputera", DemoParameterKind.Toggle, 0),
        new("rts", "RTS komputera", DemoParameterKind.Toggle, 0),
        new("cts", "CTS z kabla", DemoParameterKind.Toggle, 0),
        new("dsr", "DSR z kabla", DemoParameterKind.Toggle, 0),
        new("dcd", "DCD z kabla", DemoParameterKind.Toggle, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("loopback", "Pętla zwrotna 8-bitowa i czas znaku", "Znak z SERDAT wychodzi po (SERPER+1)·20 cyklach CPU, wraca przez WirePlug i po kolejnym czasie znaku ustawia RBF z tym samym bajtem.",
            ParameterKeys: ["period", "loopback", "data", "send", "ack"]),
        new("nine-bit", "Ramka 9-bitowa", "Z bitem 15 w SERPER znak ma 11 bitów, a SERDATR bit 8 niesie dziewiąty bit danych (zarówno 0, jak i 1).",
            ParameterKeys: ["period", "nine", "loopback", "data", "send", "ack"]),
        new("overrun", "Przepełnienie OVRUN", "Drugi znak przy zajętym RBF ustawia OVRUN i nie nadpisuje starego bajtu; potwierdzenie RBF (INTREQ) czyści oba i gasi przerwanie.",
            ParameterKeys: ["period", "data", "ack"]),
        new("break-lines", "Przerwanie linii i linie modemowe", "UARTBRK trzyma TxD nisko i tłumi nadawanie; DTR/RTS komputera oraz CTS/DSR/DCD z kabla są widoczne dla programu.",
            ParameterKeys: ["period", "break", "send", "dtr", "rts", "cts", "dsr", "dcd"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        Hook(_rig);
        Apply();
    }

    protected override void OnStep(long cycles) => _rig.Serial.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "period" or "nine" or "loopback" or "break" or "dtr" or "rts" or "cts" or "dsr" or "dcd":
                Apply();
                break;
            case "send" when value != 0:
                _rig.Serial.WriteData((ushort)(int)Values["data"]);
                Record("SERDAT", $"zapis {(int)Values["data"]:X3}");
                break;
            case "ack" when value != 0:
                _rig.Serial.AcknowledgeReceive();
                Record("SERDATR", "potwierdzenie RBF");
                break;
        }
    }

    private void Apply()
    {
        var values = Values;
        _rig.Serial.WritePeriod((ushort)((int)values["period"] | ((int)values["nine"] != 0 ? 0x8000 : 0)));
        _rig.Serial.WirePlug = values["loopback"] != 0;
        _rig.Serial.SetBreakEnabled(values["break"] != 0);
        _rig.Serial.SetControlLines(values["dtr"] != 0, values["rts"] != 0);
        _rig.Serial.SetDeviceLines(new SerialDeviceLines(values["cts"] != 0, values["dsr"] != 0, values["dcd"] != 0, false));
    }

    private void Hook(Rig rig)
    {
        rig.Serial.AttachInterrupt((bit, active) => { if (active) Record("INTREQ", bit == 0 ? "TBE" : "RBF"); });
        rig.Serial.FrameTransmitted += frame => Record("TxD", $"znak {frame:X3} wysłany");
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "loopback" => LoopbackChecks(cancellationToken),
        "nine-bit" => NineBitChecks(cancellationToken),
        "overrun" => OverrunChecks(cancellationToken),
        "break-lines" => BreakChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> LoopbackChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Serial.WirePlug = true;
        rig.Serial.WritePeriod(9);
        rig.Serial.WriteData(0x5A);
        var busy = rig.Serial.ReadDataRegister() & 0x3000;
        yield return DemoCheck.True("Po zapisie SERDAT: TBE = 1 (bufor wolny), TSRE = 0 (rejestr przesuwny zajęty)", busy == 0x2000, "2000", $"{busy:X4}");
        yield return DemoCheck.True("Przerwanie TBE zgłoszone, gdy bajt przeszedł do rejestru przesuwnego", rig.Interrupts.Contains((0, true)), "(0, true)", string.Join(",", rig.Interrupts));

        cancellationToken.ThrowIfCancellationRequested();
        var characterCycles = (9 + 1) * 2 * 10;
        rig.Serial.Advance(characterCycles - 1);
        var early = rig.Frames.Count;
        rig.Serial.Advance(1);
        yield return DemoCheck.True($"Czas znaku = (SERPER+1)·2·10 = {characterCycles} cykli CPU: ramka wychodzi dokładnie wtedy", early == 0 && rig.Frames.SequenceEqual([(ushort)0x5A]), "0 ramek, potem 5A", $"{early} ramek, potem {string.Join(",", rig.Frames.Select(static f => $"{f:X2}"))}");
        yield return DemoCheck.True("Po nadaniu TSRE = 1 (rejestr przesuwny pusty)", (rig.Serial.ReadDataRegister() & 0x1000) != 0, "TSRE 1", $"{rig.Serial.ReadDataRegister():X4}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.Advance(characterCycles);
        var serdatr = rig.Serial.ReadDataRegister();
        yield return DemoCheck.True("Pętla zwrotna: SERDATR = RBF + stop + dane 5A (maska C7FF = 415A)", (serdatr & 0xC7FF) == 0x415A, "415A", $"{serdatr & 0xC7FF:X4}");
        yield return DemoCheck.True("Przerwanie RBF (INTREQ bit 11) zgłoszone", rig.Interrupts.Contains((11, true)), "(11, true)", string.Join(",", rig.Interrupts));

        cancellationToken.ThrowIfCancellationRequested();
        var second = new Rig();
        second.Serial.WritePeriod(9);
        second.Serial.WriteData(0x11);
        second.Serial.WriteData(0x22);
        var holdingFull = (second.Serial.ReadDataRegister() & 0x2000) == 0;
        second.Serial.WriteData(0x33); // bufor zajęty: zapis jest ignorowany
        second.Serial.Advance(characterCycles * 3);
        yield return DemoCheck.True("Podwójne buforowanie: dwa znaki w locie (TBE = 0), trzeci zapis ignorowany", holdingFull && second.Frames.SequenceEqual([(ushort)0x11, (ushort)0x22]), "TBE 0; 11, 22", $"TBE {(holdingFull ? 0 : 1)}; {string.Join(",", second.Frames.Select(static f => $"{f:X2}"))}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.Reset();
        yield return DemoCheck.True("Reset: TBE i TSRE ustawione, bez RBF i OVRN", (rig.Serial.ReadDataRegister() & 0xF000) == 0x3000, "3000", $"{rig.Serial.ReadDataRegister() & 0xF000:X4}");
    }

    private static IEnumerable<DemoCheck> NineBitChecks(CancellationToken cancellationToken)
    {
        foreach (var (word, expected) in new (ushort, ushort)[] { (0x1A5, 0x43A5), (0x0A5, 0x42A5) })
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rig = new Rig();
            rig.Serial.WirePlug = true;
            rig.Serial.WritePeriod(0x8000 | 4);
            rig.Serial.WriteData(word);
            var characterCycles = (4 + 1) * 2 * 11;
            rig.Serial.Advance(characterCycles - 1);
            var early = rig.Frames.Count;
            rig.Serial.Advance(1);
            yield return DemoCheck.True($"Ramka 9-bitowa {word:X3}: wysłana po {characterCycles} cyklach (11 bitów), dziewiąty bit zachowany", early == 0 && rig.Frames.SequenceEqual([word]), $"{word:X3}", $"{string.Join(",", rig.Frames.Select(static f => $"{f:X3}"))}");
            rig.Serial.Advance(characterCycles);
            var serdatr = rig.Serial.ReadDataRegister() & 0xC7FF;
            yield return DemoCheck.True($"Odbiór {word:X3}: SERDATR bit 8 = {(word >> 8) & 1}", serdatr == expected, $"{expected:X4}", $"{serdatr:X4}");
        }
    }

    private static IEnumerable<DemoCheck> OverrunChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Serial.WritePeriod(0);
        rig.Serial.TrySendToComputer(0x41);
        rig.Serial.Advance(20);
        var first = rig.Serial.ReadDataRegister();
        yield return DemoCheck.True("Pierwszy znak: RBF = 1, OVRN = 0, stop = 1, dane 41", (first & 0xC7FF) == 0x4141, "4141", $"{first & 0xC7FF:X4}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.TrySendToComputer(0x42);
        rig.Serial.Advance(20);
        var overrun = rig.Serial.ReadDataRegister();
        yield return DemoCheck.True("Drugi znak przy zajętym RBF: OVRN (bit 15) = 1, stary bajt 41 zachowany", (overrun & 0x8000) != 0 && (overrun & 0x00FF) == 0x41, "OVRN, 41", $"{overrun:X4}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.AcknowledgeReceive();
        var cleared = rig.Serial.ReadDataRegister();
        yield return DemoCheck.True("Potwierdzenie RBF czyści RBF i OVRN oraz gasi przerwanie 11", (cleared & 0xC000) == 0 && rig.Interrupts.Contains((11, false)), "RBF 0, OVRN 0, (11, false)", $"{cleared & 0xC000:X4}");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.TrySendToComputer(0x43);
        rig.Serial.Advance(20);
        yield return DemoCheck.True("Po potwierdzeniu odbiór działa dalej: nowy znak 43", (rig.Serial.ReadDataRegister() & 0xC7FF) == 0x4143, "4143", $"{rig.Serial.ReadDataRegister() & 0xC7FF:X4}");
    }

    private static IEnumerable<DemoCheck> BreakChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rig = new Rig();
        rig.Serial.WritePeriod(0);
        rig.Serial.SetBreakEnabled(true);
        rig.Serial.WriteData(0x55);
        rig.Serial.Advance(40);
        yield return DemoCheck.True("UARTBRK: TxD nisko (TransmitLineLow), ramka nie opuszcza portu", rig.Serial.TransmitLineLow && rig.Frames.Count == 0 && rig.FarBytes.Count == 0, "linia niska, 0 ramek", $"niska={rig.Serial.TransmitLineLow}, {rig.Frames.Count} ramek");

        cancellationToken.ThrowIfCancellationRequested();
        rig.Serial.SetBreakEnabled(false);
        rig.Serial.WriteData(0x66);
        rig.Serial.Advance(20);
        yield return DemoCheck.True("Po zdjęciu UARTBRK nadawanie wraca", !rig.Serial.TransmitLineLow && rig.FarBytes.SequenceEqual([(byte)0x66]), "66", string.Join(",", rig.FarBytes.Select(static b => $"{b:X2}")));

        cancellationToken.ThrowIfCancellationRequested();
        var changed = 0;
        rig.Serial.DeviceLinesChanged = () => changed++;
        rig.Serial.SetControlLines(dtr: true, rts: false);
        rig.Serial.SetDeviceLines(new SerialDeviceLines(Cts: true, Dsr: false, Dcd: true, Ri: false));
        yield return DemoCheck.True("DTR/RTS komputera widoczne w kablu", rig.Serial.ComputerLines == new SerialControlLines(true, false), "DTR=1, RTS=0", rig.Serial.ComputerLines.ToString());
        yield return DemoCheck.True("CTS/DSR/DCD z kabla widoczne, zmiana zgłoszona", rig.Serial.DeviceLines == new SerialDeviceLines(true, false, true, false) && changed == 1, "CTS=1, DSR=0, DCD=1, 1 zdarzenie", $"{rig.Serial.DeviceLines}, {changed} zdarzeń");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var word = _rig.Serial.ReadDataRegister();
        var state = _rig.Serial.Capture();
        var bits = (state.Period & 0x8000) != 0 ? 9 : 8;
        var dataMask = (state.Period & 0x8000) != 0 ? 0x01FF : 0x00FF;
        return
        [
            new("SERDATR dane", 0, (byte)word, $"{word & dataMask:X3}"),
            new("SERDATR flagi", 1, (byte)(word >> 8), $"OVRN={(word >> 15) & 1} RBF={(word >> 14) & 1} TBE={(word >> 13) & 1} TSRE={(word >> 12) & 1}"),
            new("SERPER", 2, (byte)state.Period, $"{state.Period:X4} ({bits} bitów, okres {(state.Period & 0x7FFF) + 1})"),
            new("SERDAT (przesuwny)", 3, (byte)state.TransmitShift, $"{state.TransmitShift:X3}"),
            new("DTR/RTS", 4, (byte)((_rig.Serial.ComputerLines.Dtr ? 1 : 0) | (_rig.Serial.ComputerLines.Rts ? 2 : 0))),
            new("CTS/DSR/DCD", 5, (byte)((_rig.Serial.DeviceLines is { Cts: true } ? 1 : 0) | (_rig.Serial.DeviceLines is { Dsr: true } ? 2 : 0) | (_rig.Serial.DeviceLines is { Dcd: true } ? 4 : 0))),
        ];
    }

    protected override string? ReadText()
    {
        var baud = 3_546_895.0 / ((_rig.Serial.Capture().Period & 0x7FFF) + 1);
        return $"≈ {baud:0} bodów, TxD {(_rig.Serial.TransmitLineLow ? "niskie (break)" : "swobodne")}";
    }

    private sealed class Rig
    {
        public Rig()
        {
            Serial.AttachInterrupt((bit, active) => Interrupts.Add((bit, active)));
            Serial.FrameTransmitted += frame => Frames.Add(frame);
            Serial.FarReceived += value => FarBytes.Add(value.Value);
        }

        public AmigaPaulaSerial Serial { get; } = new();
        public List<(int Bit, bool Active)> Interrupts { get; } = [];
        public List<ushort> Frames { get; } = [];
        public List<byte> FarBytes { get; } = [];
    }
}
