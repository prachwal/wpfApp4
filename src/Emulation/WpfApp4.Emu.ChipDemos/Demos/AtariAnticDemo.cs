using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Prezentuje tryby ANTIC przez jego rzeczywistą listę wyświetlania i DMA.</summary>
public sealed class AtariAnticDemo : ChipDemo
{
    private const ushort DisplayList = 0x2000;
    private const ushort Screen = 0x3000;
    private const ushort Font = 0x4000;
    private static readonly DemoParameter ModeParameter = new("mode", "Tryb ANTIC", DemoParameterKind.Choice, 2, 2, 15, Choices:
        Enumerable.Range(2, 14).Select(mode => new DemoChoice(mode, $"ANTIC ${mode:X} — {(mode < 8 ? "tekst" : "grafika")}")).ToArray());
    private static readonly DemoParameter StandardParameter = new("standard", "Standard obrazu", DemoParameterKind.Choice, 0, 0, 1, Choices:
        [new DemoChoice(0, "NTSC"), new DemoChoice(1, "PAL")]);
    private static readonly DemoParameter WidthParameter = new("width", "Szerokość playfieldu", DemoParameterKind.Choice, 2, 1, 3, Choices:
        [new DemoChoice(1, "Wąski"), new DemoChoice(2, "Normalny"), new DemoChoice(3, "Szeroki")]);
    private static readonly DemoParameter HScrolParameter = new("hscrol", "HSCROL (przewijanie poziome)", DemoParameterKind.Number, 0, 0, 15);
    private static readonly DemoParameter VScrolParameter = new("vscrol", "VSCROL (przewijanie pionowe)", DemoParameterKind.Number, 0, 0, 15);
    private static readonly DemoParameter ChactlParameter = new("chactl", "CHACTL (znaki z bitem 7)", DemoParameterKind.Choice, 0, 0, 7, Choices:
        [new DemoChoice(0, "zwykłe"), new DemoChoice(1, "puste"), new DemoChoice(2, "odwrócone"), new DemoChoice(4, "odbicie pionowe")]);
    private static readonly DemoParameter DliParameter = new("dli", "DLI w połowie ekranu (zmiana tła)", DemoParameterKind.Toggle, 0, 0, 1);
    private readonly byte[] _memory = new byte[65536];
    private AtariGtia _gtia = new();
    private AtariAntic _antic;
    private long _version;

    public AtariAnticDemo() => _antic = new AtariAntic(address => _memory[address], _gtia);
    public override string Id => "atari.antic";
    public override string Chip => "ANTIC";
    public override string Group => "Atari 800";
    public override string Title => "Atari 800 — ANTIC: tryby obrazu";
    public override string Description => "Pokazuje 14 trybów listy wyświetlania ANTIC w standardzie PAL lub NTSC; ramka powstaje przez DMA znaków lub bitmapy.";
    public override long ClockHz => IsPal ? AtariPokey.PalClockHz : AtariPokey.NtscClockHz;
    public override IReadOnlyList<DemoParameter> Parameters => [ModeParameter, StandardParameter, WidthParameter, HScrolParameter, VScrolParameter, ChactlParameter, DliParameter];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("modes", "Tryby, standard i szerokość", "Raster, długość linii i liczba linii NTSC/PAL oraz wykrywanie standardu przez GTIA.", null, ["mode", "standard", "width"]),
        new("hscrol", "Przewijanie poziome HSCROL", "Bit $10 w liście wyświetlania włącza HSCROL: obraz przesuwa się w prawo o 2 piksele na takt koloru, a ANTIC pobiera szerszy wiersz.",
            new Dictionary<string, double> { ["hscrol"] = 2 }, ["hscrol"]),
        new("vscrol", "Przewijanie pionowe VSCROL", "Bit $20 włącza VSCROL: pierwsza linia przewijanego obszaru zaczyna się od wiersza VSCROL, a ostatnia kończy po tym wierszu.",
            new Dictionary<string, double> { ["vscrol"] = 3 }, ["vscrol"]),
        new("chactl", "CHACTL — inwersja i odbicie znaków", "Bit 0 blankuje znaki z bitem 7, bit 1 je odwraca, bit 2 odbija obraz znaku w pionie.",
            new Dictionary<string, double> { ["mode"] = 2, ["chactl"] = 2 }, ["mode", "chactl"]),
        new("dli", "Przerwanie DLI i WSYNC", "Bit $80 w liście wyświetlania ustawia NMIST b7, a przy NMIEN b7 aktywuje NMI; WSYNC wstrzymuje procesor do końca linii.",
            new Dictionary<string, double> { ["dli"] = 1 }, ["dli"]),
    ];
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Frame;

    protected override void OnReset() => ConfigureFrame();
    protected override void OnParameterChanged(string key, double value) { if (key is "mode" or "standard" or "width" or "hscrol" or "vscrol" or "chactl" or "dli") ConfigureFrame(); }
    protected override void OnStep(long cycles) => _antic.Advance(cycles);
    protected override DemoFrame? ReadFrame()
    {
        var mode = (int)Values["mode"];
        var resolution = mode switch
        {
            2 => (40, 24), 3 => (40, 19), 4 => (40, 24), 5 => (40, 12), 6 => (20, 24), 7 => (20, 12),
            8 => (40, 24), 9 or 10 => (80, 48), 11 or 13 => (160, 96), 12 or 14 => (160, 192), _ => (320, 192)
        };
        var widthScale = (int)Values["width"] switch { 1 => 0.8, 3 => 1.2, _ => 1.0 };
        resolution = ((int)(resolution.Item1 * widthScale), resolution.Item2);
        return new(AtariGtia.Width, AtariGtia.Height, _gtia.Frame.ToArray(), _version, IsPal ? 1.04 : 0.857, resolution)
        { ResolutionUnit = mode < 8 ? "znaków" : "px" };
    }
    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return scenarioId switch
        {
            "modes" => ModeChecks(values),
            "hscrol" => AtariAnticScenes.HScrollChecks(),
            "vscrol" => AtariAnticScenes.VScrollChecks(),
            "chactl" => AtariAnticScenes.CharacterControlChecks(),
            "dli" => AtariAnticScenes.DliChecks(),
            _ => throw new KeyNotFoundException(scenarioId),
        };
    }

    private static IEnumerable<DemoCheck> ModeChecks(IReadOnlyDictionary<string, double> values)
    {
        var pal = values["standard"] != 0;
        var gtia = new AtariGtia(pal);
        var antic = new AtariAntic(static _ => 0, gtia, pal);
        antic.Advance(AtariAntic.CyclesPerLine);
        yield return DemoCheck.Equal("Raster ANTIC po jednej linii", 1, antic.RasterLine);
        yield return DemoCheck.Equal("Licznik cykli linii po przepełnieniu", 0, antic.RasterCycle);
        yield return DemoCheck.Equal($"Liczba linii rastra {(pal ? "PAL" : "NTSC")}", pal ? 312 : 262, antic.TotalLines);
        yield return DemoCheck.Equal("Wykrywanie standardu GTIA", pal ? 0x01 : 0x0F, gtia.Read(0x14));
    }
    protected override IReadOnlyList<RegisterView> ReadRegisters() => [new("VCOUNT", 0x0B, _antic.Read(0x0B)), new("NMIST", 0x0F, _antic.Read(0x0F))];

    private void ConfigureFrame()
    {
        var mode = (int)Values["mode"];
        var width = (int)Values["width"];
        var hscrol = (int)Values["hscrol"];
        var vscrol = (int)Values["vscrol"];
        var chactl = (int)Values["chactl"];
        var dli = Values["dli"] != 0;
        // Przy HSCROL ANTIC pobiera wiersz o jeden stopień szerszy, więc ekran w pamięci musi mieć taki skok.
        var fetchWidth = hscrol > 0 ? Math.Min(3, width + 1) : width;
        _gtia = new AtariGtia(IsPal);
        _antic = new AtariAntic(address => _memory[address], _gtia, IsPal);
        Array.Clear(_memory);
        Array.Fill(_memory, (byte)0x70, DisplayList, 3);
        _antic.Reset();
        var rows = mode switch { 3 => 19, 5 or 7 => 12, 9 or 10 => 48, 11 or 13 => 96, 12 or 14 or 15 => 192, _ => 24 };
        var entry = DisplayList + 3;
        for (var row = 0; row < rows; row++)
        {
            _memory[entry++] = (byte)(mode | (row == 0 ? 0x40 : 0) | (hscrol > 0 ? 0x10 : 0) | (vscrol > 0 ? 0x20 : 0) | (dli && row == rows / 2 ? 0x80 : 0));
            if (row == 0) { _memory[entry++] = (byte)(Screen & 0xFF); _memory[entry++] = (byte)(Screen >> 8); }
        }
        if (mode == 3) _memory[entry++] = 0x10;
        _memory[entry++] = 0x41; _memory[entry++] = (byte)(DisplayList & 0xFF); _memory[entry] = (byte)(DisplayList >> 8);
        if (mode < 8) BuildText(mode, rows, fetchWidth, chactl != 0);
        else BuildBitmap(mode, rows, fetchWidth);
        var hires = mode is 2 or 3 or 15;
        _gtia.Write(0x16, 0x2A); _gtia.Write(0x17, hires ? (byte)0x0E : (byte)0x66);
        _gtia.Write(0x18, hires ? (byte)0x00 : (byte)0xA0); _gtia.Write(0x19, 0xCA);
        _gtia.Write(0x1A, 0x00);
        _antic.Write(2, (byte)(DisplayList & 0xFF)); _antic.Write(3, (byte)(DisplayList >> 8)); _antic.Write(0, (byte)(0x20 | width));
        _antic.Write(9, (byte)(Font >> 8));
        _antic.Write(1, (byte)chactl);
        _antic.Write(4, (byte)hscrol);
        _antic.Write(5, (byte)vscrol);
        if (dli) _antic.Write(0x0E, 0x80);
        for (var cycle = 0L; cycle < 224L * AtariAntic.CyclesPerLine; cycle++)
        {
            _antic.Advance(1);
            if (!dli || !_antic.NmiAsserted) continue;
            // Procedura DLI: potwierdza NMI (NMIRES) i zmienia kolor tła od następnej linii.
            _antic.Write(0x0F, 0);
            _gtia.Write(0x1A, 0x46);
            Record("DLI", $"linia rastra {_antic.RasterLine}: tło zmienione na $46");
        }
        _version++;
    }

    private bool IsPal => Values["standard"] != 0;

    private void BuildText(int mode, int rows, int width, bool inverseOdd)
    {
        var sample = mode == 3 ? "ATARI ANTIC g  " : "ATARI ANTIC  ";
        var columns = (mode is 6 or 7 ? 20 : 40) * (width switch { 1 => 4, 3 => 6, _ => 5 }) / 5;
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                if ((row & 1) != 0)
                {
                    _memory[Screen + row * columns + column] = 0;
                    continue;
                }
                var ch = sample[column % sample.Length];
                var code = (byte)(mode is 6 or 7 ? ch & 0x3F : ch);
                if ((mode is 4 or 5 || (inverseOdd && mode is 2 or 3)) && (column & 1) != 0) code |= 0x80;
                if (mode is 6 or 7) code |= (byte)(((row + column) % 4) << 6);
                _memory[Screen + row * columns + column] = code;
            }
        foreach (var ch in "ATRI NCg")
        {
            var glyph = mode is 4 or 5 ? ColorGlyph(ch) : Glyph(ch);
            var glyphCode = mode is 6 or 7 ? ch & 0x3F : ch;
            for (var y = 0; y < 8; y++) _memory[Font + (mode is 6 or 7 ? glyphCode : ch) * 8 + y] = glyph[y];
        }
    }

    private void BuildBitmap(int mode, int rows, int width)
    {
        var bytesPerLine = (mode switch { 8 or 9 => 10, 10 or 11 or 12 => 20, 13 or 14 => 40, _ => 40 }) * (width switch { 1 => 4, 3 => 6, _ => 5 }) / 5;
        for (var row = 0; row < rows; row++)
        {
            if ((row & 1) != 0) continue;
            for (var column = 0; column < bytesPerLine; column++)
                _memory[Screen + row * bytesPerLine + column] = (byte)(mode is 9 or 11 or 12 or 15
                    ? ((column + row) % 2 == 0 ? 0xAA : 0x55)
                    : ((column / 2 + row / 3) % 4) switch { 0 => 0x1B, 1 => 0xE4, 2 => 0x72, _ => 0x8D });
        }
    }

    private static byte[] ColorGlyph(char ch)
    {
        var rows = ch switch
        {
            'A' => new byte[] { 7, 5, 7, 5, 5 }, 'T' => new byte[] { 7, 2, 2, 2, 2 },
            'R' => new byte[] { 6, 5, 6, 5, 5 }, 'I' => new byte[] { 7, 2, 2, 2, 7 },
            'N' => new byte[] { 5, 7, 7, 7, 5 }, 'C' => new byte[] { 7, 4, 4, 4, 7 },
            _ => new byte[5]
        };
        var glyph = new byte[8];
        for (var row = 0; row < rows.Length; row++)
            for (var column = 0; column < 3; column++)
                if ((rows[row] & (4 >> column)) != 0) glyph[row + 1] |= (byte)(3 << (6 - column * 2));
        return glyph;
    }

    private static byte[] Glyph(char ch) => ch switch
    {
        'A' => [0x18, 0x24, 0x42, 0x7E, 0x42, 0x42, 0x42, 0], 'T' => [0x7E, 0x18, 0x18, 0x18, 0x18, 0x18, 0x18, 0],
        'R' => [0x7C, 0x42, 0x42, 0x7C, 0x48, 0x44, 0x42, 0], 'I' => [0x3C, 0x18, 0x18, 0x18, 0x18, 0x18, 0x3C, 0],
        'N' => [0x42, 0x62, 0x52, 0x4A, 0x46, 0x42, 0x42, 0], 'C' => [0x3C, 0x42, 0x40, 0x40, 0x40, 0x42, 0x3C, 0],
        'g' => [0x3C, 0, 0, 0, 0x3C, 0x42, 0x3E, 0x02], _ => new byte[8]
    };
}
