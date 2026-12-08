using System.Globalization;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.ChipDemos.Tools;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Sprawdza tryb 0, kierunki portów, bit set/reset układu PPI 8255 oraz handshake trybów 1–2 (STB/IBF/INTR, OBF/ACK).</summary>
public sealed class Ppi8255PortsDemo : ChipDemo
{
    /// <summary>Konfiguracja PC XT: A wejście (przełączniki), B wyjście (głośnik/klawiatura), C wejście.</summary>
    private const byte XtControl = 0x99;

    private Ppi8255 _ppi = new();
    public override string Id => "ppi8255.ports";
    public override string Chip => "PPI 8255";
    public override string Group => "IBM PC";
    public override string Title => "PPI 8255 — tryb 0 i BSR";
    public override string Description => "Sprawdza kierunki portów trybu 0, wejścia zewnętrzne i ustawianie bitów portu C oraz handshake trybów 1 i 2 (strobe/ACK, IBF/OBF).";
    public override long ClockHz => 4_772_727;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Leds | DemoCapabilities.Events;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("control", "Słowo sterujące", DemoParameterKind.Choice, 0x80, 0x80, 0xC0, Choices: ControlChoices.Select(static value => new DemoChoice(value, $"{value:X2}")).ToArray()),
        new("inputA", "Wejście A", DemoParameterKind.Number, 0x55, 0, 255),
        new("inputB", "Wejście B", DemoParameterKind.Number, 0xAA, 0, 255),
        new("inputC", "Wejście C", DemoParameterKind.Number, 0xFF, 0, 255),
        new("bit", "Bit C", DemoParameterKind.Choice, 0, 0, 7, Choices: Enumerable.Range(0, 8).Select(static bit => new DemoChoice(bit, bit.ToString(CultureInfo.InvariantCulture))).ToArray()),
        new("set", "Ustaw bit", DemoParameterKind.Toggle, 1),
        new("bsr", "Zapisz BSR", DemoParameterKind.Action, 0)
    ];

    /// <summary>Słowa trybu 0 (wszystkie porty w trybie 0): bit 4 = A wejście, bit 3 = C górne, bit 1 = B wejście, bit 0 = C dolne.</summary>
    private static byte[] ControlWords { get; } = [0x80,0x81,0x82,0x83,0x88,0x89,0x8A,0x8B,0x90,0x91,0x92,0x93,0x98,0x99,0x9A,0x9B];

    /// <summary>Wszystkie słowa, które układ przyjmuje z parametru „Słowo sterujące”: tryb 0, tryb 1 (A wyjście 0xA0, A wejście 0xB0) i tryb 2 (0xC0).</summary>
    private static byte[] ControlChoices { get; } = [.. ControlWords, 0xA0, 0xB0, 0xC0];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("mode0", "Tryb 0 — porty A/B/C", "Każde słowo trybu 0 zeruje wyjścia, zostawia wejścia i daje odczyt zgodny z kierunkami portów.",
            new Dictionary<string, double> { ["control"] = 0x80 }, ["control", "inputA", "inputB", "inputC"]),
        new("xt", "Konfiguracja XT 99h (klawiatura/głośniczek)", "Port A wejście (przełączniki), B wyjście (głośnik i klawiatura), C wejście. Tak BIOS PC XT ustawia PPI.",
            new Dictionary<string, double> { ["control"] = XtControl }, ["inputA", "inputB", "inputC"]),
        new("bsr", "BSR — bity portu C", "Ustawianie i kasowanie pojedynczego bitu portu C słowem BSR bez zmiany słowa sterującego.",
            new Dictionary<string, double> { ["control"] = 0x80 }, ["bit", "set", "bsr"]),
        new("mode1in", "Tryb 1 — wejście STB/IBF", "Grupa A w trybie 1 jako wejście: STB (PC4) ustawia IBF, odczyt portu A go zeruje.",
            new Dictionary<string, double> { ["control"] = 0xB0 }, ["inputA", "inputC"]),
        new("mode1out", "Tryb 1 — wyjście OBF/ACK", "Grupa A w trybie 1 jako wyjście: zapis CPU opuszcza OBF, potwierdzenie ACK (PC6) podnosi go.",
            new Dictionary<string, double> { ["control"] = 0xA0 }, ["inputC"]),
        new("mode2", "Tryb 2 — port dwukierunkowy", "Grupa A w trybie 2: wyjście z OBF/ACK i wejście z IBF/STB na tym samym porcie A.",
            new Dictionary<string, double> { ["control"] = 0xC0 }, ["inputC"]),
    ];

    protected override void OnReset() => Configure();
    protected override void OnStep(long cycles) => _ppi.Advance(cycles);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "mode0" => Mode0Checks(cancellationToken),
        "xt" => ControlWordChecks(XtControl, cancellationToken),
        "bsr" => BsrChecks(),
        "mode1in" => Mode1InChecks(),
        "mode1out" => Mode1OutChecks(),
        "mode2" => Mode2Checks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> Mode0Checks(CancellationToken cancellationToken)
    {
        foreach (var control in ControlWords.Where(static control => control != XtControl))
            foreach (var check in ControlWordChecks(control, cancellationToken)) yield return check;
    }

    private static IEnumerable<DemoCheck> ControlWordChecks(byte control, CancellationToken cancellationToken)
    {
        const byte outputValue = 0xA5;
        const byte inputA = 0x5A;
        const byte inputB = 0x3C;
        const byte inputC = 0xD2;
        cancellationToken.ThrowIfCancellationRequested();
        var ppi = new Ppi8255 { PortAInput = inputA, PortBInput = inputB };
        for (var bit = 0; bit < 8; bit++) ppi.SetPortCInput(bit, (inputC & (1 << bit)) != 0);
        ppi.Out(3, 0x80);
        ppi.Out(0, outputValue); ppi.Out(1, outputValue); ppi.Out(2, outputValue);
        ppi.Out(3, control);
        var portCMask = (byte)(((control & 0x08) != 0 ? 0xF0 : 0) | ((control & 0x01) != 0 ? 0x0F : 0));
        var resetPorts = ppi.In(0) == ((control & 0x10) != 0 ? inputA : (byte)0)
            && ppi.In(1) == ((control & 0x02) != 0 ? inputB : (byte)0)
            && ppi.In(2) == (byte)(inputC & portCMask);
        yield return DemoCheck.True($"{control:X2} zerowanie wyjść", resetPorts, "wyjścia wyzerowane, wejścia zachowane", resetPorts ? "zgodnie" : "różnica");
        ppi.Out(0, outputValue); ppi.Out(1, outputValue); ppi.Out(2, outputValue);
        yield return DemoCheck.Equal($"{control:X2} port A", (control & 0x10) != 0 ? inputA : outputValue, ppi.In(0));
        yield return DemoCheck.Equal($"{control:X2} port B", (control & 0x02) != 0 ? inputB : outputValue, ppi.In(1));
        yield return DemoCheck.Equal($"{control:X2} port C", (byte)((outputValue & ~portCMask) | (inputC & portCMask)), ppi.In(2));
        yield return DemoCheck.Equal($"{control:X2} słowo sterujące", control, ppi.In(3));
    }

    private static IEnumerable<DemoCheck> BsrChecks()
    {
        var bsr = new Ppi8255();
        bsr.Out(3, 0x80);
        bsr.Out(3, 0x01); // ustawia PC0
        var set = bsr.In(2) == 1 && bsr.In(3) == 0x80;
        bsr.Out(3, 0x00); // kasuje PC0
        var reset = bsr.In(2) == 0 && bsr.In(3) == 0x80;
        yield return DemoCheck.True("BSR ustawia i kasuje PC0", set && reset, "PC0: 0→1→0; control bez zmian", $"set={set}, reset={reset}");
    }

    // Tryb 1 i 2 (handshake, datasheet 8255): STB↓ ustawia IBF, odczyt portu A zeruje IBF;
    // zapis do portu A w trybie wyjściowym ustawia OBF↓, a ACK↓↑ ustawia OBF↑.
    private static IEnumerable<DemoCheck> Mode1InChecks()
    {
        var input1 = new Ppi8255 { PortAInput = 0x5A };
        input1.SetPortCInput(4, true);
        input1.Out(3, 0xB0); // grupa A: tryb 1, port A wejście
        input1.SetPortCInput(4, false); // STB↓
        var ibfAfterStb = Bit(input1.In(2), 5);
        input1.In(0);
        var ibfAfterRead = Bit(input1.In(2), 5);
        yield return DemoCheck.True("Tryb 1 wejście A: IBF po STB, 0 po odczycie", ibfAfterStb == 1 && ibfAfterRead == 0, "IBF 1 po STB, 0 po odczycie", $"IBF po STB={ibfAfterStb}, po odczycie={ibfAfterRead}");
    }

    private static IEnumerable<DemoCheck> Mode1OutChecks()
    {
        var output1 = new Ppi8255();
        output1.SetPortCInput(6, true);
        output1.Out(3, 0xA0); // grupa A: tryb 1, port A wyjście
        output1.Out(0, 0xA5); // zapis CPU → OBF↓
        var obfAfterWrite = Bit(output1.In(2), 7);
        output1.SetPortCInput(6, false); output1.SetPortCInput(6, true); // ACK↓↑
        var obfAfterAck = Bit(output1.In(2), 7);
        yield return DemoCheck.True("Tryb 1 wyjście A: OBF po zapisie i ACK", obfAfterWrite == 0 && obfAfterAck == 1, "OBF 0 po zapisie, 1 po ACK", $"OBF po zapisie={obfAfterWrite}, po ACK={obfAfterAck}");
    }

    private static IEnumerable<DemoCheck> Mode2Checks()
    {
        var bidir = new Ppi8255();
        bidir.SetPortCInput(4, true); bidir.SetPortCInput(6, true);
        bidir.Out(3, 0xC0); // grupa A: tryb 2
        bidir.Out(0, 0xA5);
        var obfWrite2 = Bit(bidir.In(2), 7);
        bidir.SetPortCInput(6, false); bidir.SetPortCInput(6, true);
        var obfAck2 = Bit(bidir.In(2), 7);
        bidir.SetPortCInput(4, false); bidir.SetPortCInput(4, true); // STB↓↑
        var ibfStb2 = Bit(bidir.In(2), 5);
        yield return DemoCheck.True("Tryb 2 port A: OBF/ACK i IBF/STB", obfWrite2 == 0 && obfAck2 == 1 && ibfStb2 == 1, "OBF 0 po zapisie, 1 po ACK; IBF 1 po STB", $"OBF po zapisie={obfWrite2}, po ACK={obfAck2}, IBF po STB={ibfStb2}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "bsr" && value != 0)
        {
            var word = (byte)(((int)Values["bit"] << 1) | (Values["set"] == 0 ? 0 : 1));
            _ppi.Out(3, word);
            Record("BSR", $"PC{Values["bit"]:0} {(Values["set"] == 0 ? "wyzerowany" : "ustawiony")}");
        }
        else if (key is "control" or "inputA" or "inputB" or "inputC") Configure();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [new("A",0,_ppi.In(0)),new("B",1,_ppi.In(1)),new("C",2,_ppi.In(2)),new("CTRL",3,_ppi.In(3), DecodeControl(_ppi.In(3)))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => Enumerable.Range(0, 8).Select(bit => new DemoLed($"PC{bit}", (_ppi.In(2) & (1 << bit)) != 0, LedColor.Green)).ToArray();

    private void Configure()
    {
        _ppi = new Ppi8255 { PortAInput = (byte)Values["inputA"], PortBInput = (byte)Values["inputB"] };
        var inputC = (byte)Values["inputC"];
        for (var bit = 0; bit < 8; bit++) _ppi.SetPortCInput(bit, (inputC & (1 << bit)) != 0);
        _ppi.Out(3, (byte)Values["control"]);
    }

    private static int Bit(byte value, int bit) => (value >> bit) & 1;

    private static string DecodeControl(byte control) => $"A:{((control & 0x10) != 0 ? "IN" : "OUT")} B:{((control & 2) != 0 ? "IN" : "OUT")} C:{((control & 8) != 0 ? "IN" : "OUT")}/{((control & 1) != 0 ? "IN" : "OUT")}";
}
