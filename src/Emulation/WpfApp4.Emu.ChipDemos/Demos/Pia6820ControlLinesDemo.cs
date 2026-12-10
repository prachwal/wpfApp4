using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje linie sterujące i przerwania PIA 6820.</summary>
public sealed class Pia6820ControlLinesDemo : ChipDemo
{
    private Pia6820 _pia = new();
    public override string Id => "pia6820.control-lines";
    public override string Chip => "PIA 6820";
    public override string Group => "Wspólne 65xx";
    public override string Title => "PIA 6820 — CA1/CA2, CB1/CB2 i IRQ";
    public override string Description => "Sprawdza linie handshake, flagi przerwań i porty układu PIA 6820.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("ca1Edge", "Aktywne zbocze CA1", DemoParameterKind.Choice, 1, 0, 1, Choices: [new(0,"opadające"),new(1,"narastające")]),
        new("ca2Mode", "Tryb CA2", DemoParameterKind.Choice, 2, 0, 5, Choices: [new(0,"wejście ↓ z IRQ"),new(1,"wejście ↑ z IRQ"),new(2,"handshake"),new(3,"impuls"),new(4,"ręczny 0"),new(5,"ręczny 1")]),
        new("pulseCa1", "Zmień CA1", DemoParameterKind.Action, 0),
        new("readPra", "Odczytaj PRA", DemoParameterKind.Action, 0),
        new("writePrb", "Zapisz PRB", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("ddr", "CRA b2 — DDR i port", "CRA b2 wybiera między DDR a portem danych: ten sam adres 0 zwraca DDR (FF) albo port (5A).",
            null, ["readPra", "writePrb"]),
        new("ca1", "CA1 — zbocze i flaga IRQ", "Zbocze narastające CA1 ustawia flagę; IRQA zgłasza się tylko przy włączonym IRQ w CRA.",
            new Dictionary<string, double> { ["ca1Edge"] = 1 }, ["pulseCa1"]),
        new("ca2in", "CA2 — wejście z IRQ", "Opadające zbocze na CA2 ustawia flagę i IRQA; odczyt PRA ją kasuje.",
            new Dictionary<string, double> { ["ca2Mode"] = 0 }, ["readPra"]),
        new("ca2hs", "CA2 — handshake", "Odczyt PRA opuszcza CA2 (sygnał „dane odebrane”); zbocze CA1 podnosi go z powrotem.",
            new Dictionary<string, double> { ["ca2Mode"] = 2 }, ["readPra", "pulseCa1"]),
        new("ca2pulse", "CA2 — impuls", "Odczyt PRA daje na CA2 impuls trwający jeden takt, bez czekania na CA1.",
            new Dictionary<string, double> { ["ca2Mode"] = 3 }, ["readPra"]),
        new("ca2manual", "CA2 — wyjście ręczne", "CA2 jest wyjściem sterowanym bitem CRA b3; bez handshake i bez IRQ.",
            new Dictionary<string, double> { ["ca2Mode"] = 4 }, []),
        new("cb1", "CB1 — zbocze i flaga IRQB", "Aktywne zbocze CB1 (CRB b1) ustawia flagę w CRB b7; IRQB zgłasza się tylko przy włączonym IRQ w CRB b0, a odczyt PRB kasuje flagę.",
            null, []),
        new("cb2", "CB2 — handshake zapisu", "Zapis PRB opuszcza CB2 w niski stan; CB2 pracuje jako handshake zapisu (CRB = 24h).",
            null, ["writePrb"]),
    ];

    protected override void OnReset() => Configure();
    protected override void OnStep(long cycles) => _pia.Advance(cycles);

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "ddr" => DdrChecks(cancellationToken),
        "ca1" => Ca1Checks(cancellationToken),
        "ca2in" => Ca2InputChecks(cancellationToken),
        "ca2hs" => Ca2HandshakeChecks(cancellationToken),
        "ca2pulse" => Ca2PulseChecks(cancellationToken),
        "ca2manual" => Ca2ManualChecks(cancellationToken),
        "cb1" => Cb1Checks(cancellationToken),
        "cb2" => Cb2Checks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> DdrChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(0, 0xFF); pia.Write(1, 0x00);
        var ddrSelect = pia.Read(0) == 0xFF;
        pia.Write(1, 0x04); pia.Write(0, 0x5A);
        yield return DemoCheck.True("CRA b2 wybiera DDR i port", ddrSelect && pia.Read(0) == 0x5A, "DDR=A5, PRA=5A", $"PRA={pia.Read(0):X2}");
    }

    private static IEnumerable<DemoCheck> Ca1Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(1, 0x07); pia.SetCa1(false); pia.SetCa1(true);
        yield return DemoCheck.True("CA1 IRQ na zboczu narastającym", pia.IrqA && (pia.Read(1) & 0x80) != 0, "CRA b7=1, IRQA=1", $"CRA={pia.Read(1):X2}");

        pia = new Pia6820();
        pia.Write(1, 0x06); pia.SetCa1(true);
        yield return DemoCheck.True("CA1 flaga bez IRQ", !pia.IrqA && (pia.Read(1) & 0x80) != 0, "flaga ustawiona, IRQ wyłączone", $"IRQA={pia.IrqA}");
    }

    private static IEnumerable<DemoCheck> Ca2InputChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(1, 0x0C); pia.SetCa2(true); pia.SetCa2(false);
        var ca2Irq = pia.IrqA && (pia.Read(1) & 0x40) != 0;
        pia.Read(0);
        yield return DemoCheck.True("CA2 wejściowe IRQ i kasowanie flagi", ca2Irq && !pia.IrqA, "flaga CA2 kasuje się przy odczycie PRA", $"IRQA={pia.IrqA}");
    }

    private static IEnumerable<DemoCheck> Ca2HandshakeChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(1, 0x26); pia.Read(0);
        var handshakeLow = !pia.Ca2; pia.SetCa1(true);
        yield return DemoCheck.True("CA2 handshake", handshakeLow && pia.Ca2, "CA2↓ po PRA, CA2↑ po CA1", $"CA2={pia.Ca2}");
    }

    private static IEnumerable<DemoCheck> Ca2PulseChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(1, 0x2C); pia.Read(0); var pulseLow = !pia.Ca2; pia.Advance(1);
        yield return DemoCheck.True("CA2 impuls przez jeden takt", pulseLow && pia.Ca2, "CA2 wraca wysoko po 1 takcie", $"CA2={pia.Ca2}");
    }

    private static IEnumerable<DemoCheck> Ca2ManualChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(1, 0x3C); var manualHigh = pia.Ca2; pia.Write(1, 0x34);
        yield return DemoCheck.True("CA2 wyjście ręczne", manualHigh && !pia.Ca2, "CA2 = CRA b3", $"CA2={pia.Ca2}");
    }

    private static IEnumerable<DemoCheck> Cb1Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(3, 0x07); pia.SetCb1(false); pia.SetCb1(true);
        var risingIrq = pia.IrqB && (pia.Read(3) & 0x80) != 0;
        pia.Read(2);
        yield return DemoCheck.True("CB1 IRQB na zboczu narastającym, odczyt PRB kasuje", risingIrq && !pia.IrqB && (pia.Read(3) & 0x80) == 0, "CRB b7=1 i IRQB=1, po odczycie PRB oba 0", $"CRB={pia.Read(3):X2}, IRQB={pia.IrqB}");

        pia = new Pia6820();
        pia.Write(3, 0x07); pia.SetCb1(true); pia.Read(2); pia.SetCb1(false);
        yield return DemoCheck.True("CB1 ignoruje zbocze opadające przy CRB b1=1", !pia.IrqB && (pia.Read(3) & 0x80) == 0, "brak flagi i IRQB", $"CRB={pia.Read(3):X2}");

        pia = new Pia6820();
        pia.Write(3, 0x04); pia.SetCb1(true); pia.SetCb1(false);
        yield return DemoCheck.True("CB1 flaga bez IRQ (CRB b0=0)", !pia.IrqB && (pia.Read(3) & 0x80) != 0, "flaga ustawiona na zboczu opadającym, IRQB wyłączone", $"CRB={pia.Read(3):X2}, IRQB={pia.IrqB}");
    }

    private static IEnumerable<DemoCheck> Cb2Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pia = new Pia6820();
        pia.Write(3, 0x24); pia.Write(2, 0xFF); pia.Write(3, 0x24); pia.Write(2, 0xAA);
        yield return DemoCheck.True("CB2 handshake przy zapisie PRB", !pia.Cb2, "CB2↓ po zapisie PRB", $"CB2={pia.Cb2}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "pulseCa1" && value != 0)
        {
            var activeHigh = Values["ca1Edge"] != 0;
            _pia.SetCa1(activeHigh);
            _pia.SetCa1(!activeHigh);
            Record("CA1", activeHigh ? "zbocze narastające" : "zbocze opadające");
        }
        // Prawdziwy odczyt (nie Peek): kasuje flagi i uruchamia handshake CA2 — to właśnie pokazuje ta akcja.
        else if (key == "readPra" && value != 0) { var valueRead = _pia.Read(0); Record("PRA", $"odczyt {valueRead:X2}"); }
        else if (key == "writePrb" && value != 0) { _pia.Write(2, 0xA5); Record("PRB", "zapis A5"); }
        else if (key is "ca1Edge" or "ca2Mode") Configure();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [new("PRA/DDRA",0,_pia.Peek(0)),new("CRA",1,_pia.Peek(1)),new("PRB/DDRB",2,_pia.Peek(2)),new("CRB",3,_pia.Peek(3))];
    protected override IReadOnlyList<DemoLed> ReadLeds() =>
    [new("CA1",false,LedColor.Amber),new("CA2",_pia.Ca2,LedColor.Green),new("CB1",false,LedColor.Amber),new("CB2",_pia.Cb2,LedColor.Green),new("IRQA",_pia.IrqA,LedColor.Red),new("IRQB",_pia.IrqB,LedColor.Red)];

    private void Configure()
    {
        _pia = new Pia6820();
        var cra = Ca2Control((int)Values["ca2Mode"]) | 0x04 | ((int)Values["ca1Edge"] << 1) | 0x01;
        _pia.Write(1, (byte)cra);
        _pia.Write(3, 0x25);
        _pia.Write(2, 0xFF);
    }

    private static int Ca2Control(int mode) => mode switch
    {
        0 => 0x08, 1 => 0x18, 2 => 0x20, 3 => 0x28, 4 => 0x30, 5 => 0x38,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
