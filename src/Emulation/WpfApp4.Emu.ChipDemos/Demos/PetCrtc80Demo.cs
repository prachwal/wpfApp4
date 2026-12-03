using System.Globalization;
using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// CRTC 6545 w CBM 8032/8096: rejestry zaprogramowane tak, jak robi to KERNAL 80-kolumnowego EDIT ROM-u
/// (R0=63, R1=40, R2=50, R4=32, R5=16, R6=25, R9=8), więc ramka trwa 20032 takty CPU, czyli 50 Hz przy 1 MHz.
/// R6 daje liczbę wierszy tekstu, R9+1 wysokość znaku, a R12/R13 adres startowy pamięci ekranu (sprzętowe przewijanie).
/// </summary>
public sealed class PetCrtc80Demo : ChipDemo
{
    private static readonly (int Register, byte Value)[] Cbm8032 =
    [
        (0, 63), (1, 40), (2, 50), (3, 0x0A), (4, 32), (5, 16), (6, 25), (7, 28), (8, 0), (9, 8),
        (10, 6), (11, 7), (12, 0x04), (13, 0x00), (14, 0x05), (15, 0x28),
    ];

    private Crtc6545 _crtc = new();
    private long _cycles;
    private long _lastFrame;
    private bool _lastVSync;

    public override string Id => "pet.crtc80";
    public override string Chip => "CRTC 6545 (CBM 8032)";
    public override string Group => "Commodore PET";
    public override string Title => "PET 8032 — CRTC 6545: 80 kolumn, 25 wierszy, przewijanie";
    public override string Description => "Programuje CRTC jak KERNAL 8032 (R0–R15), pokazuje ramki 50 Hz, wiersze z R6, wysokość znaku z R9 i adres startowy ekranu z R12/R13.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Leds | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("rows", "Wiersze tekstu (R6)", DemoParameterKind.Number, 25, 1, 32),
        new("startAddress", "Adres startowy ekranu (R12/R13)", DemoParameterKind.Number, 0x0400, 0x0000, 0x3FFF),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("cols80", "8032 — wiersze, znak i ramka 50 Hz", "KERNAL 8032 ustawia R6 (wiersze) i R9 (wysokość znaku); ramka trwa 20032 takty, czyli 50 Hz.",
            null, ["rows"]),
        new("kernal40", "KERNAL — kolumny z R1", "KERNAL 8032 zostawia R1 = 40 kolumn; ten scenariusz pokazuje, skąd bierze się szerokość tekstu.",
            null, []),
        new("scroll", "Adres startowy — przewijanie", "R12/R13 wskazują pierwszy znak ekranu; zmiana adresu przewija obraz sprzętowo.",
            null, ["startAddress"]),
        new("cursor", "Kursor — R14/R15", "Adres kursora pochodzi z R14/R15 i wskazuje komórkę pamięci ekranu.",
            null, []),
    ];

    protected override void OnReset()
    {
        _crtc = new Crtc6545();
        _cycles = 0;
        _lastFrame = 0;
        _lastVSync = false;
        Program();
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is "rows" or "startAddress") Reset();
    }

    protected override void OnStep(long cycles)
    {
        _crtc.Advance(cycles);
        _cycles += cycles;
        var vsync = _crtc.VSync;
        if (vsync && !_lastVSync) Record("VSYNC", $"ramka {_crtc.FrameCount}, takt {_cycles}");
        _lastVSync = vsync;
        if (_crtc.FrameCount != _lastFrame) _lastFrame = _crtc.FrameCount;
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "cols80" => Cols80Checks(values, cancellationToken),
        "kernal40" => Kernal40Checks(values, cancellationToken),
        "scroll" => ScrollChecks(values, cancellationToken),
        "cursor" => CursorChecks(values, cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> Cols80Checks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var crtc = new Crtc6545();
        ProgramTo(crtc, (int)values["rows"], (int)values["startAddress"]);
        yield return DemoCheck.Equal("Wiersze tekstu z R6", (int)values["rows"], crtc.DisplayedRows);
        yield return DemoCheck.Equal("Wysokość znaku z R9 (9 linii rastra)", 9, crtc.RasterLinesPerRow);

        cancellationToken.ThrowIfCancellationRequested();
        var words = new Crtc6545();
        ProgramTo(words, (int)values["rows"], (int)values["startAddress"]);
        words.Advance(1_000_000);
        var expectedFrames = 1_000_000 / FrameCycles();
        yield return DemoCheck.True("Ramka 50 Hz: liczba odświeżeń w sekundzie", Math.Abs(words.FrameCount - expectedFrames) <= 1, expectedFrames.ToString(CultureInfo.InvariantCulture), words.FrameCount.ToString(CultureInfo.InvariantCulture));
    }

    private static IEnumerable<DemoCheck> Kernal40Checks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var crtc = new Crtc6545();
        ProgramTo(crtc, (int)values["rows"], (int)values["startAddress"]);
        yield return DemoCheck.Equal("Kolumny z R1 (KERNAL 8032 zostawia 40)", 40, crtc.DisplayedColumns);
    }

    private static IEnumerable<DemoCheck> ScrollChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var crtc = new Crtc6545();
        ProgramTo(crtc, (int)values["rows"], (int)values["startAddress"]);
        yield return DemoCheck.Equal("Adres startowy ekranu z R12/R13", (ushort)((int)values["startAddress"] & 0x3FFF), crtc.StartAddress);

        cancellationToken.ThrowIfCancellationRequested();
        var address = new Crtc6545();
        ProgramTo(address, (int)values["rows"], 0x0400);
        var start = (ushort)((int)values["startAddress"] & 0x3FFF);
        yield return DemoCheck.Equal("Adres znaku w pierwszym wierszu to adres startowy (R12/R13)", start, address.DisplayAddress);
    }

    private static IEnumerable<DemoCheck> CursorChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var crtc = new Crtc6545();
        ProgramTo(crtc, (int)values["rows"], (int)values["startAddress"]);
        yield return DemoCheck.Equal("Adres kursora z R14/R15", (ushort)0x0528, crtc.CursorAddress);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("R6", 6, Cbm8032[6].Value, $"{_crtc.DisplayedRows} wierszy"),
        new("R9", 9, Cbm8032[9].Value, $"{_crtc.RasterLinesPerRow} linii rastra"),
        new("R12", 12, (byte)(_crtc.StartAddress >> 8), $"start {_crtc.StartAddress:X4}"),
        new("R13", 13, (byte)(_crtc.StartAddress & 0xFF), $"ramki {_crtc.FrameCount}"),
    ];

    protected override IReadOnlyList<DemoLed> ReadLeds() =>
    [
        new("VSYNC", _crtc.VSync, LedColor.Green),
        new("HSYNC", _crtc.HSync, LedColor.Amber),
    ];

    protected override string? ReadText() =>
        $"ramka {_crtc.FrameCount}, wiersz {_crtc.CharRow}, kolumna {_crtc.CharColumn}, adres {_crtc.DisplayAddress:X4}, start {_crtc.StartAddress:X4}";

    private void Program()
    {
        foreach (var (register, value) in Cbm8032) Write(_crtc, register, value);
        Write(_crtc, 6, (byte)Values["rows"]);
        var start = (int)Values["startAddress"] & 0x3FFF;
        Write(_crtc, 12, (byte)(start >> 8));
        Write(_crtc, 13, (byte)(start & 0xFF));
    }

    private static void ProgramTo(Crtc6545 crtc, int rows, int startAddress)
    {
        foreach (var (register, value) in Cbm8032) Write(crtc, register, value);
        Write(crtc, 6, (byte)rows);
        Write(crtc, 12, (byte)(startAddress >> 8));
        Write(crtc, 13, (byte)(startAddress & 0xFF));
    }

    private static void Write(Crtc6545 crtc, int register, byte value)
    {
        crtc.Write(0, (byte)register);
        crtc.Write(1, value);
    }

    /// <summary>Takty CPU na ramkę: (R0+1) × ((R4+1)×(R9+1) + R5).</summary>
    private static long FrameCycles()
    {
        var r4 = Cbm8032[4].Value;
        var r5 = Cbm8032[5].Value;
        var r9 = Cbm8032[9].Value;
        return (Cbm8032[0].Value + 1) * (((r4 + 1) * (r9 + 1)) + r5);
    }
}
