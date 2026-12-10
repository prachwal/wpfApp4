using System.Globalization;
using WpfApp4.Emu.ChipDemos.Picture.Modes;
using WpfApp4.Emu.Machines.AtariSt;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Shifter Atari ST na prawdziwej klasie <see cref="AtariStShifter"/>: trzy rozdzielczości (Low 320×200 / 16 kolorów, Medium 640×200 / 4 kolory, High 640×400 mono),
/// paleta 9-bitowa (3 bity na składową, rejestry 0xFF8240–0xFF825E), wskaźnik ekranu (0xFF8201 i 0xFF8203) oraz przerwania HBL (poziom 2) i VBL (poziom 4).
/// </summary>
public sealed class AtariStShifterDemo : ChipDemo
{
    private const int PageBytes = 0x8000;
    private const int FirstPage = 0x10000;
    private static readonly string[] ModeNames = ["Low 320×200 (16 kolorów)", "Medium 640×200 (4 kolory)", "High 640×400 (mono)"];
    private static readonly int[] PlanesByMode = [4, 2, 1];
    private static readonly int[] WidthByMode = [320, 640, 640];
    private static readonly int[] HeightByMode = [200, 200, 400];

    private AtariStShifter _shifter = new();
    private readonly byte[] _ram = new byte[AtariStProfile.All[0].RamBytes];
    private readonly uint[] _pixels = new uint[AtariStShifter.Width * AtariStShifter.Height];
    private AtariStProfile _profile = AtariStProfile.All[0];
    private long _version;
    private int _frames;

    public override string Id => "atarist.shifter";
    public override string Chip => "Shifter";
    public override string Group => "Atari ST";
    public override string Title => "Atari ST — Shifter: rozdzielczości, paleta 9-bitowa i przerwania";
    public override string Description => "Układ wideo Atari ST czyta planarną pamięć ekranu spod adresu z rejestrów 0xFF8201/03 i rysuje ją w jednej z trzech rozdzielczości: Low 320×200 (16 kolorów z 512), Medium 640×200 (4 kolory) lub High 640×400 (mono). Paleta ma 3 bity na składową; koniec linii zgłasza HBL (poziom 2), koniec ramki VBL (poziom 4).";
    public override long ClockHz => AtariStProfile.All[0].CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Rozdzielczość", DemoParameterKind.Choice, 0, 0, 2, Choices: ModeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("page", "Strona ekranu (baza pamięci)", DemoParameterKind.Choice, 0, 0, 1, Choices: [new DemoChoice(0, "strona 0 (0x010000)"), new DemoChoice(1, "strona 1 (0x018000)")]),
        new("entry", "Wpis palety", DemoParameterKind.Number, 1, 0, 15),
        new("red", "Czerwony (3 bity)", DemoParameterKind.Number, 7, 0, 7),
        new("green", "Zielony (3 bity)", DemoParameterKind.Number, 0, 0, 7),
        new("blue", "Niebieski (3 bity)", DemoParameterKind.Number, 0, 0, 7),
        new("setcolor", "Zapisz wpis palety", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("modes", "Rozdzielczości", "Rejestr 0xFF8260 (bity 1–0) wybiera Low, Medium lub High; liczba płaszczyzn (4, 2, 1) wyznacza liczbę kolorów, a ramka 640×400 powstaje przez podwojenie pikseli.",
            ParameterKeys: ["mode"]),
        new("palette", "Paleta 9-bitowa", "16 wpisów po 3 bity na składową; starszy bajt leży pod adresem parzystym, bity 3, 7 i 11 są nieużywane. W High paleta nie działa (bit 1 = biały).",
            ParameterKeys: ["mode", "entry", "red", "green", "blue", "setcolor"]),
        new("base", "Wskaźnik ekranu", "Rejestry 0xFF8201 i 0xFF8203 to bity 23–16 i 15–8 adresu pamięci ekranu; najmłodszy bajt jest zawsze 0. Zmiana bazy przełącza obraz bez kopiowania pamięci.",
            ParameterKeys: ["mode", "page"]),
        new("interrupts", "HBL i VBL", "Po każdej linii układ zgłasza HBL (poziom 2), po ostatniej linii ramki VBL (poziom 4), który ma pierwszeństwo. Kolorowy ST ma 313 linii po 512 cykli (50 Hz), monochromatyczny 501 po 224 (ok. 71 Hz).",
            ParameterKeys: ["mode"]),
    ];

    protected override void OnReset()
    {
        _shifter = new AtariStShifter();
        Array.Clear(_ram);
        _frames = 0;
        var mode = (int)Values["mode"];
        for (var i = 0; i < 16; i++)
        {
            var (red, green, blue) = DefaultColor(i);
            AtariStPlanar.WritePalette(_shifter, i, red, green, blue);
        }
        ApplyMode(mode);
        ApplyPage((int)Values["page"]);
        RenderNow();
        Record("Shifter", ModeNames[mode]);
    }

    /// <summary>Wpis 0 czarny, reszta rozłożona tak, by wszystkie 16 kolorów różniło się (i 8–15 odwracało czerwień wpisów 0–7).</summary>
    private static (int Red, int Green, int Blue) DefaultColor(int index) => ((index & 7) ^ (index >= 8 ? 7 : 0), (index * 3) & 7, (index * 5) & 7);

    private void ApplyMode(int mode)
    {
        _shifter.Write(0x60, (byte)mode);
        _profile = AtariStProfile.All[mode == 2 ? 2 : 0];
        Array.Clear(_ram);
        for (var page = 0; page < 2; page++) DrawPage(page, mode);
    }

    private void ApplyPage(int page)
    {
        var address = FirstPage + page * PageBytes;
        _shifter.Write(0x01, (byte)(address >> 16));
        _shifter.Write(0x03, (byte)(address >> 8));
    }

    private void DrawPage(int page, int mode)
    {
        var planes = PlanesByMode[mode];
        var width = WidthByMode[mode];
        var height = HeightByMode[mode];
        var half = height / 2;
        var colors = 1 << planes;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var color = mode switch
                {
                    0 => (x / 20 + page * 8 + (y >= half ? 8 : 0)) & 15,
                    1 => (x / 80 + page + (y >= half ? 1 : 0)) & 3,
                    _ => (x / 40 + y / 40 + page) & 1,
                };
                AtariStPlanar.PutPixel(_ram, FirstPage + page * PageBytes, planes, width, x, y, color % colors);
            }
    }

    private void RenderNow()
    {
        _shifter.Render(_ram, _pixels);
        _version++;
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "mode":
                ApplyMode((int)value);
                RenderNow();
                Record("Shifter", ModeNames[(int)value]);
                break;
            case "page":
                ApplyPage((int)value);
                RenderNow();
                Record("0xFF8201/03", $"baza ekranu 0x{_shifter.ScreenBase:X6}");
                break;
            case "setcolor" when value != 0:
                var values = Values;
                var entry = (int)values["entry"];
                AtariStPlanar.WritePalette(_shifter, entry, (int)values["red"], (int)values["green"], (int)values["blue"]);
                RenderNow();
                Record("0xFF8240", $"wpis {entry} = 0x{PaletteWord(entry):X4}");
                break;
        }
    }

    protected override void OnStep(long cycles)
    {
        // Odcinek długości najwyżej jednej ramki przechodzi przez najwyżej jedno VBL, więc długi krok nie gubi przerwań.
        var frameCycles = (long)_profile.CyclesPerLine * _profile.LinesPerFrame;
        while (cycles > 0)
        {
            var chunk = Math.Min(cycles, frameCycles);
            cycles -= chunk;
            _shifter.Advance(chunk, _profile, _ram);
            if (_shifter.InterruptLevel != 4) continue;
            _frames++;
            _shifter.Frame.CopyTo(_pixels);
            _version++;
            _shifter.AcknowledgeInterrupt(4);
            _shifter.AcknowledgeInterrupt(2);
            Record("VBL", $"koniec ramki {_frames.ToString(CultureInfo.InvariantCulture)}: przerwanie poziomu 4");
        }
    }

    private int PaletteWord(int entry) => (_shifter.Read((uint)(0x40 + entry * 2)) << 8) | _shifter.Read((uint)(0x41 + entry * 2));

    protected override DemoFrame? ReadFrame()
    {
        var mode = _shifter.Resolution;
        return new DemoFrame(AtariStShifter.Width, AtariStShifter.Height, (uint[])_pixels.Clone(), _version,
            (4.0 / 3.0) / ((double)AtariStShifter.Width / AtariStShifter.Height), (WidthByMode[Math.Min(mode, 2)], HeightByMode[Math.Min(mode, 2)]));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var registers = new List<RegisterView>(19)
        {
            new("BASE HIGH", 0x01, _shifter.Read(0x01), $"0x{_shifter.Read(0x01):X2}"),
            new("BASE MID", 0x03, _shifter.Read(0x03), $"0x{_shifter.Read(0x03):X2}"),
            new("RES", 0x60, _shifter.Read(0x60), ModeNames[Math.Min(_shifter.Resolution, 2)]),
        };
        for (var i = 0; i < 16; i++)
            registers.Add(new($"PAL{i:D2}", 0x40 + i * 2, _shifter.Read((uint)(0x41 + i * 2)), $"0x{PaletteWord(i):X4}"));
        return registers;
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "modes" => ModeChecks(),
        "palette" => PaletteChecks(),
        "base" => BaseChecks(),
        "interrupts" => InterruptChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static (AtariStShifter Shifter, byte[] Ram, uint[] Frame) Fresh(int mode)
    {
        var shifter = new AtariStShifter();
        shifter.Write(0x60, (byte)mode);
        shifter.Write(0x01, 0x01);
        return (shifter, new byte[AtariStProfile.All[0].RamBytes], new uint[AtariStShifter.Width * AtariStShifter.Height]);
    }

    private static IEnumerable<DemoCheck> ModeChecks()
    {
        // Low: 16 pikseli o numerach kolorów 0..15, każdy podwojony w poziomie i w pionie
        var (low, lowRam, lowFrame) = Fresh(0);
        for (var i = 0; i < 16; i++)
        {
            AtariStPlanar.WritePalette(low, i, i & 7, (i >> 1) & 7, (i * 3) & 7 ^ (i >> 3));
            AtariStPlanar.PutPixel(lowRam, 0x10000, 4, 320, i, 0, i);
        }
        low.Render(lowRam, lowFrame);
        var lowColors = new HashSet<uint>();
        var lowDoubled = true;
        for (var i = 0; i < 16; i++)
        {
            lowColors.Add(lowFrame[i * 2]);
            lowDoubled &= lowFrame[i * 2] == lowFrame[i * 2 + 1] && lowFrame[i * 2] == lowFrame[AtariStShifter.Width + i * 2] && lowFrame[i * 2] == lowFrame[AtariStShifter.Width + i * 2 + 1];
        }
        yield return DemoCheck.True("Low: 4 płaszczyzny dają 16 kolorów, piksel zajmuje 2×2 punkty ramki", lowColors.Count == 16 && lowDoubled, "16 kolorów, podwojenie w obu osiach", $"{lowColors.Count} kolorów, podwojone = {lowDoubled}");

        // Medium: 4 kolory, pojedyncze punkty poziomo, podwojenie w pionie
        var (medium, mediumRam, mediumFrame) = Fresh(1);
        for (var i = 0; i < 4; i++)
        {
            AtariStPlanar.WritePalette(medium, i, i * 2, 7 - i * 2, i);
            AtariStPlanar.PutPixel(mediumRam, 0x10000, 2, 640, i, 0, i);
        }
        medium.Render(mediumRam, mediumFrame);
        var mediumColors = new HashSet<uint> { mediumFrame[0], mediumFrame[1], mediumFrame[2], mediumFrame[3] };
        var mediumDoubled = mediumFrame[0] == mediumFrame[AtariStShifter.Width] && mediumFrame[3] == mediumFrame[AtariStShifter.Width + 3];
        yield return DemoCheck.True("Medium: 2 płaszczyzny dają 4 kolory, 640 punktów w poziomie, podwojenie w pionie", mediumColors.Count == 4 && mediumDoubled, "4 kolory, 1×2", $"{mediumColors.Count} kolorów, podwojone = {mediumDoubled}");

        // High: bit 1 = biały, 400 osobnych linii
        var (high, highRam, highFrame) = Fresh(2);
        AtariStPlanar.PutPixel(highRam, 0x10000, 1, 640, 0, 0, 1);
        high.Render(highRam, highFrame);
        yield return DemoCheck.True("High: jedna płaszczyzna, bit 1 = biały, każda z 400 linii osobno",
            highFrame[0] == 0xFFFFFFFFu && highFrame[1] == 0xFF000000u && highFrame[AtariStShifter.Width] == 0xFF000000u,
            "biały punkt (0,0), czarne sąsiedztwo i linia 1", $"(0,0)=0x{highFrame[0]:X8}, (1,0)=0x{highFrame[1]:X8}, (0,1)=0x{highFrame[AtariStShifter.Width]:X8}");

        var register = new AtariStShifter();
        register.Write(0x60, 0xFE);
        yield return DemoCheck.Equal("Rejestr rozdzielczości: liczą się tylko bity 1–0", 2, (int)register.Read(0x60));
    }

    private static IEnumerable<DemoCheck> PaletteChecks()
    {
        var (shifter, ram, frame) = Fresh(0);
        AtariStPlanar.PutPixel(ram, 0x10000, 4, 320, 0, 0, 1);
        (int R, int G, int B, uint Argb)[] cases = [(7, 7, 7, 0xFFFFFFFFu), (7, 0, 0, 0xFFFF0000u), (0, 7, 0, 0xFF00FF00u), (0, 0, 7, 0xFF0000FFu), (1, 2, 3, 0xFF24486Du)];
        var good = true;
        var actual = "wszystkie wpisy zgodne";
        foreach (var (r, g, b, argb) in cases)
        {
            AtariStPlanar.WritePalette(shifter, 1, r, g, b);
            shifter.Render(ram, frame);
            if (frame[0] != argb) { good = false; actual = $"{r}{g}{b}: 0x{frame[0]:X8} zamiast 0x{argb:X8}"; break; }
        }
        yield return DemoCheck.True("3 bity na składową: 0 → 0, 7 → 255, 1 → 36 (0x24), 2 → 72 (0x48), 3 → 109 (0x6D)", good, "kolory RGB 3-3-3 rozciągnięte na 8 bitów", actual);

        shifter.Write(0x44, 0x0F); shifter.Write(0x45, 0xFF); // wpis 2
        AtariStPlanar.PutPixel(ram, 0x10000, 4, 320, 1, 0, 2);
        shifter.Render(ram, frame);
        yield return DemoCheck.True("Bity 3, 7 i 11 wpisu palety są nieużywane (0x0FFF = biały)", frame[2] == 0xFFFFFFFFu, "0xFFFFFFFF", $"0x{frame[2]:X8}");

        shifter.Write(0x5E, 0x03); shifter.Write(0x5F, 0x21);
        yield return DemoCheck.True("Palette zapisuje się bajtami: starszy pod adresem parzystym, wpis 15 pod 0x5E/0x5F",
            shifter.Read(0x5E) == 0x03 && shifter.Read(0x5F) == 0x21 && shifter.Read(0x5C) == 0x00, "0x03 i 0x21, wpis 14 bez zmian", $"0x{shifter.Read(0x5E):X2} 0x{shifter.Read(0x5F):X2}, wpis 14 = 0x{shifter.Read(0x5C):X2}");

        var (mono, monoRam, monoFrame) = Fresh(2);
        AtariStPlanar.WritePalette(mono, 1, 7, 0, 0);
        AtariStPlanar.PutPixel(monoRam, 0x10000, 1, 640, 0, 0, 1);
        mono.Render(monoRam, monoFrame);
        yield return DemoCheck.Equal("High ignoruje paletę (bit 1 zawsze biały)", 0xFFFFFFFFu, monoFrame[0]);
    }

    private static IEnumerable<DemoCheck> BaseChecks()
    {
        var shifter = new AtariStShifter();
        shifter.Write(0x01, 0x01); shifter.Write(0x03, 0x80);
        yield return DemoCheck.Equal("Baza ekranu = 0xFF8201:0xFF8203 << 8", 0x018000u, shifter.ScreenBase);

        shifter.Write(0x01, 0xFF); shifter.Write(0x03, 0xFF);
        yield return DemoCheck.Equal("Najmłodszy bajt adresu jest zawsze 0 (baza wyrównana do 256 B)", 0xFFFF00u, shifter.ScreenBase);

        var (page, ram, frame) = Fresh(0);
        AtariStPlanar.WritePalette(page, 1, 7, 0, 0);
        AtariStPlanar.PutPixel(ram, 0x10000, 4, 320, 0, 0, 1);
        page.Render(ram, frame);
        var onPageZero = frame[0];
        page.Write(0x03, 0x80); // baza 0x018000, tam jest pusto
        page.Render(ram, frame);
        yield return DemoCheck.True("Zmiana bazy przełącza obraz bez kopiowania pamięci", onPageZero == 0xFFFF0000u && frame[0] == 0xFF000000u, "strona 0 czerwona, strona 1 pusta", $"strona 0 = 0x{onPageZero:X8}, strona 1 = 0x{frame[0]:X8}");
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        var color = AtariStProfile.All[0];
        var shifter = new AtariStShifter();
        var ram = new byte[color.RamBytes];
        shifter.Advance(color.CyclesPerLine - 1, color, ram);
        var before = shifter.InterruptLevel;
        shifter.Advance(1, color, ram);
        var afterLine = shifter.InterruptLevel;
        shifter.AcknowledgeInterrupt(2);
        yield return DemoCheck.True("HBL (poziom 2) po pełnej linii (512 cykli), kasowany potwierdzeniem", before == 0 && afterLine == 2 && shifter.InterruptLevel == 0, "0 → 2 → 0", $"{before} → {afterLine} → {shifter.InterruptLevel}");

        var frameCycles = (long)color.CyclesPerLine * color.LinesPerFrame;
        var remaining = frameCycles - color.CyclesPerLine;
        shifter.Advance(remaining - 1, color, ram);
        var almost = shifter.InterruptLevel;
        shifter.Advance(1, color, ram);
        var vbl = shifter.InterruptLevel;
        shifter.AcknowledgeInterrupt(4);
        var rest = shifter.InterruptLevel;
        yield return DemoCheck.True("VBL (poziom 4) po 313 liniach (160 256 cykli), ma pierwszeństwo przed HBL", almost == 2 && vbl == 4 && rest == 2, "2 → 4 → 2", $"{almost} → {vbl} → {rest}");

        var mono = AtariStProfile.All[2];
        var monoShifter = new AtariStShifter();
        monoShifter.Advance((long)mono.CyclesPerLine * mono.LinesPerFrame, mono, ram);
        var monoHz = (double)mono.CpuClockHz / (mono.CyclesPerLine * mono.LinesPerFrame);
        yield return DemoCheck.True("Monitor monochromatyczny: 501 linii po 224 cykle (ok. 71,5 Hz), VBL po pełnej ramce", monoShifter.InterruptLevel == 4 && Math.Abs(monoHz - 71.47) < 0.05, "poziom 4, ok. 71,47 Hz", $"poziom {monoShifter.InterruptLevel}, {monoHz:F2} Hz");
    }
}
