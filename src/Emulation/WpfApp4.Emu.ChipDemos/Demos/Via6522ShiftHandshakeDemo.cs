using System.Text;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Pokazuje rejestr przesuwny CB1/CB2 i handshake CA2 układu VIA 6522.</summary>
public sealed class Via6522ShiftHandshakeDemo : ChipDemo
{
    private static readonly int[] Modes = [1, 2, 3, 4, 5, 6, 7];
    // Jeden bit = dwa półkroki (CB1 w dół + przesunięcie wyjścia, CB1 w górę + próbkowanie wejścia). W trybach T2 półkrok następuje po
    // każdym przepełnieniu młodszego bajtu T2, czyli co N+2 taktów (N = 1 z Configure): bit = 2·(N+2) = 6 taktów; pierwszy półkrok
    // przypada 5 taktów po zapisie T2C-H, drugi (próbkowanie) po 8. W trybach φ2 półkrok to jeden takt: bit = 2 takty, a pierwszy
    // półkrok następuje w drugim takcie po dostępie do SR (VICE viacore.c do_shiftregister, via_sr).
    private const int T2BitCycles = 2 * (1 + 2);
    private const int T2FirstSampleCycles = 8;
    private const int Phi2BitCycles = 2;
    private const int Phi2FirstSampleCycles = 3;
    private Via6522 _via = new();
    private bool _cb1;
    private int _externalBit;

    public override string Id => "via6522.shift-handshake";
    public override string Chip => "VIA 6522";
    public override string Group => "Wspólne 65xx";
    public override string Title => "VIA 6522 — rejestr przesuwny i handshake";
    public override string Description => "Przesuwa bity przez CB1/CB2, sprawdza handshake CA1/CA2 i zatrzaski portów (ACR) układu VIA.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Waveform | DemoCapabilities.Leds;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("srMode", "Tryb SR", DemoParameterKind.Choice, 6, 1, 7, Choices: Modes.Select(static mode => new DemoChoice(mode, $"{mode}: {ModeName(mode)}")).ToArray()),
        new("srValue", "Wartość SR", DemoParameterKind.Number, 0xA5, 0, 255),
        new("ca2Mode", "Tryb CA2", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0,"handshake"),new(1,"impuls")]),
        new("clock", "Przesuń bit (CB2 z SR, zegar wg trybu)", DemoParameterKind.Action, 0),
        new("readOra", "Odczyt ORA (CA2)", DemoParameterKind.Action, 0),
        new("ca1", "Zbocze CA1", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("srT2", "SR — zegar T2", "Rejestr przesuwa się zegarem T2: wejście z T2 (tryb 1) oraz wyjście free-run i jednorazowe (tryby 4 i 5).",
            new Dictionary<string, double> { ["srMode"] = 5 }, ["srValue"]),
        new("srPhi2", "SR — zegar φ2", "Rejestr przesuwa się zegarem φ2: wejście z φ2 (tryb 2) i wyjście z φ2 (tryb 6).",
            new Dictionary<string, double> { ["srMode"] = 6 }, ["srValue"]),
        new("srExt", "SR — zegar CB1", "Rejestr przesuwa się zegarem z CB1: wejście z CB1 (tryb 3) i wyjście z CB1 (tryb 7); zbocze opadające CB1 ustawia flagę.",
            new Dictionary<string, double> { ["srMode"] = 7 }, ["srValue", "clock"]),
        new("ca2hs", "CA2 — handshake i CA1", "Odczyt ORA opuszcza CA2; zbocze CA1 podnosi go z powrotem. PCR b0=0 wybiera zbocze opadające CA1.",
            new Dictionary<string, double> { ["ca2Mode"] = 0 }, ["readOra", "ca1"]),
        new("ca2pulse", "CA2 — impuls", "Odczyt ORA daje na CA2 impuls trwający jeden takt.",
            new Dictionary<string, double> { ["ca2Mode"] = 1 }, ["readOra"]),
        new("latch", "Zatrzaski PA i PB (ACR)", "ACR b0 i b1 zatrzymują PA i PB na aktywnym zboczu CA1/CB1 aż do następnego zbocza.",
            null, ["ca1"]),
    ];

    protected override void OnReset() => Configure();
    protected override void OnStep(long cycles)
    {
        _via.Advance(cycles);
        Trace("CB1", TraceKind.Digital, ClockHz, _cb1 ? 1 : 0);
        Trace("CB2", TraceKind.Digital, ClockHz, _via.Cb2 ? 1 : 0);
        Trace("CA2", TraceKind.Digital, ClockHz, _via.Ca2 ? 1 : 0);
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "srT2" => ModeChecks([1, 4, 5], cancellationToken),
        "srPhi2" => ModeChecks([2, 6], cancellationToken),
        "srExt" => ModeChecks([3, 7], cancellationToken).Concat(Cb1EdgeChecks(cancellationToken)),
        "ca2hs" => Ca2HandshakeChecks(cancellationToken),
        "ca2pulse" => Ca2PulseChecks(cancellationToken),
        "latch" => LatchChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> ModeChecks(int[] modes, CancellationToken cancellationToken)
    {
        foreach (var mode in modes)
            foreach (var check in mode <= 3 ? InputChecks(mode, cancellationToken) : OutputChecks(mode, cancellationToken)) yield return check;
    }

    private static IEnumerable<DemoCheck> OutputChecks(int mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        var acr = (byte)(mode << 2);
        via.Write(11, acr);
        via.Write(8, 1); via.Write(9, 0);
        via.Write(14, 0x84);
        via.Write(10, 0xA5);
        var output = new StringBuilder(8);
        if (mode == 7)
        {
            for (var bit = 0; bit < 8; bit++) { output.Append((via.Read(10) & 0x80) != 0 ? '1' : '0'); via.SetCb1(true); via.SetCb1(false); }
        }
        else
        {
            for (var bit = 0; bit < 8; bit++)
            {
                output.Append((via.Read(10) & 0x80) != 0 ? '1' : '0');
                via.Advance(mode is 4 or 5 ? T2BitCycles : Phi2BitCycles);
            }
            via.Advance(mode is 4 or 5 ? T2BitCycles : Phi2BitCycles); // the last half-step ends the byte and sets the flag
        }
        var expected = "10100101";
        yield return DemoCheck.Equal($"Tryb {mode}: bity MSB-first", expected, output.ToString());
        var ifr = (via.Read(13) & 0x04) != 0;
        yield return DemoCheck.True($"Tryb {mode}: IFR2 po bajcie", mode == 4 || ifr, mode == 4 ? "free-run bez IFR2" : "IFR2=1", $"IFR2={ifr}");
    }

    private static IEnumerable<DemoCheck> InputChecks(int mode, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var via = new Via6522();
        var cb2Writes = 0;
        via.Cb2OutputChanged += _ => cb2Writes++;
        via.Write(11, (byte)(mode << 2)); via.Write(8, 1); via.Write(9, 0); via.Write(10, 0);
        for (var bit = 7; bit >= 0; bit--)
        {
            via.SetCb2(((0xA5 >> bit) & 1) != 0);
            if (mode == 3) { via.SetCb1(true); via.SetCb1(false); }
            else via.Advance(bit == 7 ? (mode == 1 ? T2FirstSampleCycles : Phi2FirstSampleCycles) : (mode == 1 ? T2BitCycles : Phi2BitCycles));
        }
        yield return DemoCheck.Equal($"Tryb {mode}: bity wejściowe", (byte)0xA5, via.Read(10));
        // Datasheet: w trybach wejściowych CB2 jest wejściem (pin z zewnątrz), układ nie wystawia na nim poziomu.
        yield return DemoCheck.True($"Tryb {mode}: CB2 nie jest sterowane", !via.Cb2OutputEnabled && cb2Writes == 0, "brak zmian wyjścia CB2", $"Cb2OutputEnabled={via.Cb2OutputEnabled}, zapisy={cb2Writes}");
    }

    private static IEnumerable<DemoCheck> Ca2HandshakeChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var handshake = new Via6522();
        handshake.Write(12, 0x08); handshake.Read(1);
        var low = !handshake.Ca2; handshake.SetCa1(true); handshake.SetCa1(false);
        yield return DemoCheck.True("CA2 handshake", low && handshake.Ca2, "CA2 niskie po ORA, wysokie po CA1", $"CA2={handshake.Ca2}");

        var ca1Edge = new Via6522();
        ca1Edge.Write(12, 0x00); ca1Edge.SetCa1(true); var risingFlag = (ca1Edge.Read(13) & 0x02) != 0;
        ca1Edge.SetCa1(false); var fallingFlag = (ca1Edge.Read(13) & 0x02) != 0;
        yield return DemoCheck.True("CA1 zbocze opadające (PCR b0=0)", !risingFlag && fallingFlag, "IFR1 tylko po opadającym", $"narastające={risingFlag}, opadające={fallingFlag}");
    }

    private static IEnumerable<DemoCheck> Ca2PulseChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pulse = new Via6522();
        pulse.Write(12, 0x0A); pulse.Read(1); var pulseLow = !pulse.Ca2; pulse.Advance(1);
        yield return DemoCheck.True("CA2 impuls", pulseLow && pulse.Ca2, "powrót po 1 takcie", $"CA2={pulse.Ca2}");
    }

    private static IEnumerable<DemoCheck> LatchChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // ACR b0: PA zatrzaskuje się na aktywnym zboczu CA1 (PCR b0=1 = narastające) i trzyma wartość do następnego zbocza.
        var latchA = new Via6522();
        latchA.Write(12, 0x01); latchA.Write(11, 0x01); latchA.PortAInput = 0x12; latchA.SetCa1(true); latchA.PortAInput = 0x34;
        var heldA = latchA.Peek(1);
        latchA.SetCa1(false); latchA.SetCa1(true);
        var refreshedA = latchA.Peek(1);
        yield return DemoCheck.True("ACR b0: zatrzask PA na zboczu CA1", heldA == 0x12 && refreshedA == 0x34, "0x12 do kolejnego zbocza, potem 0x34", $"{heldA:X2}/{refreshedA:X2}");

        // ACR b1: PB zatrzaskuje się na aktywnym zboczu CB1 (PCR b4=1 = narastające).
        var latchB = new Via6522();
        latchB.Write(12, 0x10); latchB.Write(11, 0x02); latchB.PortBInput = 0x56; latchB.SetCb1(true); latchB.PortBInput = 0x78;
        yield return DemoCheck.Equal("ACR b1: zatrzask PB na zboczu CB1", (byte)0x56, latchB.Peek(0));
    }

    private static IEnumerable<DemoCheck> Cb1EdgeChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cb1Edge = new Via6522();
        cb1Edge.Write(12, 0x00); cb1Edge.SetCb1(true); var cb1Rising = (cb1Edge.Read(13) & 0x10) != 0;
        cb1Edge.SetCb1(false); var cb1Falling = (cb1Edge.Read(13) & 0x10) != 0;
        yield return DemoCheck.True("CB1 zbocze opadające (PCR b4=0)", !cb1Rising && cb1Falling, "IFR4 tylko po opadającym", $"narastające={cb1Rising}, opadające={cb1Falling}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "clock" && value != 0)
        {
            var mode = (int)Values["srMode"];
            var bit = (((int)Values["srValue"] >> (7 - _externalBit)) & 1) != 0;
            // Tryby wejściowe: CB2 niesie bit z SR (źródło zewnętrzne). Zegar: T2 (tryb 1), φ2 (tryb 2) albo CB1 (tryb 3).
            if (mode is 1 or 2 or 3) _via.SetCb2(bit);
            if (mode is 1 or 2) _via.Advance(_externalBit == 0 ? (mode == 1 ? T2FirstSampleCycles : Phi2FirstSampleCycles) : (mode == 1 ? T2BitCycles : Phi2BitCycles));
            else
            {
                _cb1 = true; _via.SetCb1(true); Record("CB1", "↑");
                _cb1 = false; _via.SetCb1(false); Record("CB1", "↓");
            }
            _externalBit = (_externalBit + 1) & 7;
        }
        else if (key == "readOra" && value != 0) { _via.Read(1); Record("CA2", _via.Ca2 ? "↑ (impuls)" : "↓ (handshake)"); }
        else if (key == "ca1" && value != 0) { _via.SetCa1(true); _via.SetCa1(false); Record("CA1", "↑↓ → CA2 " + (_via.Ca2 ? "↑" : "↓")); }
        else if (key is "srMode" or "srValue" or "ca2Mode") Configure();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("SR",10,_via.Peek(10)),new("ACR",11,_via.Peek(11)),new("IFR",13,_via.Peek(13)),new("PCR",12,_via.Peek(12))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("CB1",_cb1,LedColor.Amber),new("CB2",_via.Cb2,LedColor.Green),new("CA2",_via.Ca2,LedColor.Green),new("IFR2",(_via.Peek(13)&4)!=0,LedColor.Red)];

    private void Configure()
    {
        _via = new Via6522(); _externalBit = 0; _cb1 = false;
        _via.Write(11, (byte)((int)Values["srMode"] << 2));
        _via.Write(12, Values["ca2Mode"] == 0 ? (byte)0x08 : (byte)0x0A);
        _via.Write(8, 1); _via.Write(9, 0); _via.Write(14, 0x84); _via.Write(10, (byte)Values["srValue"]);
    }

    private static string ModeName(int mode) => mode switch { 1 => "wejście T2",2 => "wejście φ2",3 => "wejście CB1",4 => "wyjście free-run T2",5 => "wyjście T2",6 => "wyjście φ2",7 => "wyjście CB1",_ => "" };
}
