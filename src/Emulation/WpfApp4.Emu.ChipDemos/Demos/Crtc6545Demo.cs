using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Sprawdza rejestry R0–R17, kursor, adres startu, wymiary obrazu, HSYNC/VSYNC i odświeżanie układu CRTC 6545 (datasheet Rockwell R6545-1).</summary>
public sealed class Crtc6545Demo : ChipDemo
{
    // Tryb tekstowy CGA 80×25: (R0+1) × ((R4+1)×(R9+1)+R5) = 114 × (32×8+6) znaków na ramkę.
    private const int FrameClocks = 114 * (32 * 8 + 6);
    private const int LinesPerFrame = 32 * 8 + 6;
    private static readonly (int Reg, byte Value)[] Cga80x25 = [(0, 113), (1, 80), (2, 90), (3, 0x0A), (4, 31), (5, 6), (6, 25), (7, 28), (8, 0), (9, 7), (10, 6), (11, 7), (12, 0), (13, 0), (14, 0), (15, 0)];

    private Crtc6545 _crtc = new();
    private bool _lastVSync;

    public override string Id => "crtc6545.timing";
    public override string Chip => "CRTC 6545";
    public override string Group => "IBM PC";
    public override string Title => "CRTC 6545 — synchronizacja i kursor";
    public override string Description => "Pokazuje rejestry R0–R17, kursor, adres startu, wymiary obrazu, HSYNC/VSYNC i częstotliwość odświeżania układu CRTC.";
    public override long ClockHz => 1_789_773;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("hdisp", "Znaki w wierszu (R1)", DemoParameterKind.Number, 80, 1, 80),
        new("vdisp", "Wiersze obrazu (R6)", DemoParameterKind.Number, 25, 1, 25),
        new("cursorStart", "Linia startu kursora (R10)", DemoParameterKind.Number, 6, 0, 31),
        new("cursorEnd", "Linia końca kursora (R11)", DemoParameterKind.Number, 7, 0, 31),
        new("cursorBlink", "Tryb migania kursora (R10 b5–6)", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "stały"), new(1, "wyłączony"), new(2, "1/16 pola"), new(3, "1/32 pola")]),
        new("startAddress", "Adres startu (R12/R13)", DemoParameterKind.Number, 0, 0, 16383),
        new("cursorAddress", "Adres kursora (R14/R15)", DemoParameterKind.Number, 410, 0, 16383),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("frame", "Ramka 80×25 — synchronizacja", "Obszar obrazu, szerokość HSYNC/VSYNC, długość ramki i odświeżanie wynikają z R0–R9.",
            null, ["hdisp", "vdisp"]),
        new("cursor", "Kursor — linie, miganie, adres", "Kursor rysuje linie R10–R11, miganie i wyłączenie wybiera R10 b5–6, a adres daje R14/R15.",
            null, ["cursorStart", "cursorEnd", "cursorBlink", "cursorAddress"]),
        new("start", "Adres startu — przewijanie", "R12/R13 wybiera pierwszy znak obrazu; zmiana adresu przewija ekran sprzętowo.",
            null, ["startAddress"]),
        new("regs", "Rejestry — adres i maski", "Rejestr adresowy ma 5 bitów, R14/R15 mają maski zapisu, a R16/R17 są tylko do odczytu.",
            null, []),
    ];

    protected override void OnReset() => Configure();
    protected override void OnParameterChanged(string key, double value) => Configure();

    protected override void OnStep(long cycles)
    {
        for (var i = 0L; i < cycles; i++)
        {
            _crtc.Advance(1);
            var vsync = _crtc.VSync;
            if (vsync && !_lastVSync) Record("VSYNC", $"ramka {_crtc.FrameCount}");
            _lastVSync = vsync;
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "frame" => FrameChecks(cancellationToken),
        "cursor" => CursorChecks(cancellationToken),
        "start" => StartChecks(cancellationToken),
        "regs" => RegisterChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> RegisterChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var address = Program();
        address.Write(0, 0xE5);
        yield return DemoCheck.Equal("Rejestr adresowy: 5 bitów (0xE5 wybiera R5)", (byte)5, address.SelectedRegister);

        cancellationToken.ThrowIfCancellationRequested();
        var mask = Program((14, 0xFF), (15, 0xFF));
        mask.Write(0, 14); var r14 = mask.Read(1);
        mask.Write(0, 15); var r15 = mask.Read(1);
        yield return DemoCheck.True("Maska zapisu: R14 = 6 bitów, R15 = 8 bitów", r14 == 0x3F && r15 == 0xFF, "3F / FF", $"{r14:X2} / {r15:X2}");

        cancellationToken.ThrowIfCancellationRequested();
        var readOnly = Program();
        readOnly.Write(0, 16); readOnly.Write(1, 0x55); readOnly.Write(0, 17); readOnly.Write(1, 0x66);
        readOnly.Write(0, 16); var lp16 = readOnly.Read(1);
        readOnly.Write(0, 17); var lp17 = readOnly.Read(1);
        yield return DemoCheck.True("R16/R17 tylko do odczytu (zapis ignorowany)", lp16 == 0 && lp17 == 0, "00 / 00 (brak strobe lightpen)", $"{lp16:X2} / {lp17:X2}");
    }

    private static IEnumerable<DemoCheck> CursorChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cursor = Program((14, 0x01), (15, 0x9A)); // 0x019A = 410 = wiersz 5, kolumna 10
        var visible = CountFrame(cursor, static c => c.CursorVisible);
        yield return DemoCheck.Equal("Kursor: liczba linii R10..R11 w ramce (6..7)", 2, visible);

        cancellationToken.ThrowIfCancellationRequested();
        var blankCursor = Program((10, 6 | 0x20), (14, 0x01), (15, 0x9A));
        yield return DemoCheck.Equal("R10 b5–6 = 01 wyłącza kursor", 0, CountFrame(blankCursor, static c => c.CursorVisible));
    }

    private static IEnumerable<DemoCheck> StartChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = Program((12, 0x12), (13, 0x34));
        yield return DemoCheck.True("Adres startu R12/R13 = pierwszy znak obrazu", start.StartAddress == 0x1234 && start.DisplayAddress == 0x1234, "1234", $"{start.DisplayAddress:X4}");
    }

    private IEnumerable<DemoCheck> FrameChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var size = Program();
        yield return DemoCheck.Equal("Obszar obrazu: R1 × R6 × (R9+1) = 80 × 25 × 8 znaków-linii", 80 * 25 * 8, CountFrame(size, static c => c.DisplayEnable));

        cancellationToken.ThrowIfCancellationRequested();
        var sync = Program((3, 0x3A)); // VSYNC: 3 linie (b4–7), HSYNC: 10 znaków (b0–3)
        int vsyncClocks = 0, hsyncClocks = 0;
        for (var i = 0; i < FrameClocks; i++)
        {
            sync.Advance(1);
            if (sync.VSync) vsyncClocks++;
            if (sync.HSync) hsyncClocks++;
        }
        yield return DemoCheck.True("Szerokość VSYNC (3 linie) i HSYNC (10 znaków) z R3", vsyncClocks == 3 * 114 && hsyncClocks == 10 * LinesPerFrame, $"{3 * 114} / {10 * LinesPerFrame} taktów", $"{vsyncClocks} / {hsyncClocks}");

        cancellationToken.ThrowIfCancellationRequested();
        var length = Program();
        length.Advance(FrameClocks - 1);
        var beforeLast = length.FrameCount;
        length.Advance(1);
        yield return DemoCheck.True("Długość ramki = (R0+1)×((R4+1)×(R9+1)+R5) znaków", beforeLast == 0 && length.FrameCount == 1, "0 po N−1, 1 po N taktach", $"{beforeLast} / {length.FrameCount}");

        cancellationToken.ThrowIfCancellationRequested();
        var refresh = Program();
        refresh.Advance((long)ClockHz);
        var expectedHz = ClockHz / (double)FrameClocks;
        yield return DemoCheck.Within("Odświeżanie: ClockHz / długość ramki (±1 ramka/s)", expectedHz, refresh.FrameCount, 1, "Hz");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("AR", 0, _crtc.SelectedRegister),
        new("START", 12, (byte)(_crtc.StartAddress >> 8), $"{_crtc.StartAddress:X4}"),
        new("CUR", 14, (byte)(_crtc.CursorAddress >> 8), $"{_crtc.CursorAddress:X4}"),
    ];

    protected override IReadOnlyList<DemoLed> ReadLeds() =>
    [
        new("DE", _crtc.DisplayEnable, LedColor.Green),
        new("KURSOR", _crtc.CursorVisible, LedColor.Amber),
        new("HSYNC", _crtc.HSync, LedColor.Green),
        new("VSYNC", _crtc.VSync, LedColor.Red),
    ];

    protected override string? ReadText() => $"MA={_crtc.DisplayAddress:X4}, ramka {_crtc.FrameCount}";

    private void Configure()
    {
        var values = Values;
        _crtc = Program(
            (1, B(values["hdisp"])),
            (6, B(values["vdisp"])),
            (10, B((int)values["cursorStart"] | ((int)values["cursorBlink"] << 5))),
            (11, B(values["cursorEnd"])),
            (12, B((int)values["startAddress"] >> 8)),
            (13, B(values["startAddress"])),
            (14, B((int)values["cursorAddress"] >> 8)),
            (15, B(values["cursorAddress"])));
        _lastVSync = false;
        Record("CRTC", "konfiguracja zastosowana");
    }

    /// <summary>Nowy układ z konfiguracją CGA 80×25 i opcjonalnymi nadpisaniami (rejestr, wartość).</summary>
    private static Crtc6545 Program(params (int Reg, byte Value)[] overrides)
    {
        var crtc = new Crtc6545();
        foreach (var (reg, value) in Cga80x25.Concat(overrides))
        {
            crtc.Write(0, (byte)reg);
            crtc.Write(1, value);
        }
        return crtc;
    }

    /// <summary>Liczy takty znakowe (po jednym kroku), w których warunek jest prawdziwy, na pełnej ramce od początku.</summary>
    private static int CountFrame(Crtc6545 crtc, Func<Crtc6545, bool> predicate)
    {
        var count = 0;
        for (var i = 0; i < FrameClocks; i++)
        {
            crtc.Advance(1);
            if (predicate(crtc)) count++;
        }
        return count;
    }

    private static byte B(double value) => (byte)(int)value;
}
