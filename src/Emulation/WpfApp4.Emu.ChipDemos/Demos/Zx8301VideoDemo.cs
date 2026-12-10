using WpfApp4.Emu.ChipDemos.Picture.Modes;
using WpfApp4.Emu.Machines.SinclairQl;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// ZX8301 z Sinclair QL na prawdziwej klasie <see cref="Zx8301Video"/> (QL Technical Guide, rejestr MC_STAT pod 0x18063): mode 4 (512×256, 4 kolory),
/// mode 8 (256×256, 8 kolorów, piksele podwójne, bit FLASH odwracający barwę co 25 ramek), wygaszanie ekranu (bit 1) i wybór ekranu 0 albo 1 (bit 7;
/// 0x20000 i 0x28000). Rejestr MC_STAT piszemy przez <see cref="Zx8302Peripheral"/>, który go trzyma, a ramki liczy jego licznik 150 000 cykli.
/// Model jest uproszczony i demo to mówi: ekran jest próbkowany z pamięci przy renderze ramki (bez rozjaśnienia, kontencji ani wąskiego gardła pamięci),
/// a bity MC_STAT inne niż 1, 3 i 7 są ignorowane.
/// </summary>
public sealed class Zx8301VideoDemo : ChipDemo
{
    private static readonly int[] Sequence = [0, 1, 2, 3, 3, 2, 1, 0];
    private static readonly string[] PatternNames = ["pasy kolorów", "szachownica", "pasy z migotaniem (FLASH)"];

    private Rig _rig = new();
    private uint[] _pixels = new uint[Zx8301Video.Width * Zx8301Video.Height];
    private long _version = 1;
    private bool _dirty = true;
    private bool _lastFlash;

    public override string Id => "ql.zx8301";
    public override string Chip => "ZX8301";
    public override string Group => "Sinclair QL";
    public override string Title => "ZX8301 — mode 4 i mode 8, FLASH, wygaszanie i dwa ekrany";
    public override string Description => "Układ graficzny Sinclair QL czyta ekran z pamięci: mode 4 to 512×256 w 4 kolorach, mode 8 to 256×256 w 8 kolorach z bitem FLASH. Rejestr MC_STAT wybiera tryb, wygasza ekran i przełącza ekran 0/1. Ramkę renderuje prawdziwa klasa układu.";
    public override long ClockHz => SinclairQlProfile.CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Tryb", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "Mode 4: 512×256, 4 kolory"), new(1, "Mode 8: 256×256, 8 kolorów + FLASH")]),
        new("blank", "Wygaszenie ekranu (MC_STAT bit 1)", DemoParameterKind.Toggle, 0),
        new("screen", "Ekran (MC_STAT bit 7)", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "ekran 0 (0x20000)"), new(1, "ekran 1 (0x28000)")]),
        new("pattern", "Wzór w pamięci", DemoParameterKind.Choice, 0, 0, 2, Choices: PatternNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("frames", "Ramki do przesunięcia", DemoParameterKind.Number, 25, 1, 100, 1, "ramek"),
        new("run", "Przesuń ramki", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("mode4", "Mode 4", "Para bajtów opisuje 8 pikseli: parzysty to zielony, nieparzysty czerwony, razem cztery kolory; wiersz ma 128 bajtów, 512 pikseli.",
            ParameterKeys: ["mode", "pattern", "screen"]),
        new("mode8", "Mode 8", "Para bajtów opisuje 4 piksele (zielony/FLASH w parzystym, czerwony/niebieski w nieparzystym), osiem kolorów, każdy piksel rysowany podwójnie.",
            ParameterKeys: ["mode", "pattern", "screen"]),
        new("flash", "FLASH", "Bit FLASH odwraca barwę piksela w mode 8 co 25 ramek (1 Hz); w mode 4 go nie ma, a reset zeruje fazę.",
            ParameterKeys: ["mode", "pattern", "frames", "run"]),
        new("control", "MC_STAT: wygaszanie i ekrany", "Zapis 0x18063: bit 1 wygasza, bit 3 wybiera mode 8, bit 7 przełącza na ekran 1; inne bity są ignorowane, a bufor ramki musi mieć 512×256 pikseli.",
            ParameterKeys: ["mode", "blank", "screen", "pattern"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _lastFlash = false;
        Draw();
        WriteStatus();
    }

    protected override void OnStep(long cycles)
    {
        _rig.P.Advance(cycles);
        if (_rig.V.FlashPhase == _lastFlash) return;
        _lastFlash = _rig.V.FlashPhase;
        _dirty = true;
        Record("FLASH", _lastFlash ? "faza odwrócona" : "faza normalna");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "mode" or "pattern":
                Draw();
                WriteStatus();
                break;
            case "blank" or "screen":
                WriteStatus();
                break;
            case "run" when value != 0:
                var frames = (int)Values["frames"];
                for (var i = 0; i < frames; i++) OnStep(Zx8302Peripheral.CyclesPerFrame);
                Record("czas", $"przesunięto o {frames} ramek");
                break;
        }
    }

    private void WriteStatus()
    {
        var mode = Values["mode"] != 0 ? 0x08 : 0;
        var blank = Values["blank"] != 0 ? 0x02 : 0;
        var screen = (int)Values["screen"] != 0 ? 0x80 : 0;
        var value = (byte)(mode | blank | screen);
        _rig.P.Write(Zx8302Peripheral.BaseAddress + 0x63, value);
        _dirty = true;
        Record("MC_STAT", $"{value:X2}: {Describe(value)}");
    }

    private void Draw()
    {
        var eight = Values["mode"] != 0;
        Fill(_rig.Ram, eight, (int)Values["pattern"]);
        _dirty = true;
    }

    private static string Describe(byte status) =>
        $"mode {((status & 0x08) != 0 ? 8 : 4)}, ekran {((status & 0x80) != 0 ? 1 : 0)}{((status & 0x02) != 0 ? ", wygaszony" : string.Empty)}";

    /// <summary>Wzór na ekranie 0; ekran 1 dostaje ten sam wzór z odwróconą kolejnością barw, żeby przełączenie było widać.</summary>
    private static void Fill(byte[] ram, bool eight, int pattern)
    {
        var width = eight ? 256 : 512;
        var colors = eight ? 8 : 4;
        for (var screen = 0; screen < 2; screen++)
        {
            var screenBase = screen == 0 ? QlScreen.Screen0 : QlScreen.Screen1;
            for (var y = 0; y < Zx8301Video.Height; y++)
            for (var x = 0; x < width; x++)
            {
                var index = pattern == 1 ? ((x / 16) + (y / 16)) & 1 : x * colors / width;
                var color = pattern == 1 ? (eight ? (index == 0 ? 4 : 3) : (index == 0 ? 1 : 2)) : index;
                if (screen == 1) color = colors - 1 - color;
                var flash = pattern == 2 && eight && x >= width / 2;
                QlScreen.SetPixel(ram, screenBase, eight, x, y, color, flash);
            }
        }
    }

    protected override DemoFrame? ReadFrame()
    {
        if (_dirty)
        {
            _rig.V.Render(_rig.Ram, _rig.P.VideoMode, _pixels);
            _version++;
            _dirty = false;
        }

        var eight = (_rig.P.VideoMode & 0x08) != 0;
        return new DemoFrame(Zx8301Video.Width, Zx8301Video.Height, (uint[])_pixels.Clone(), _version, 2.0 / 3.0, (eight ? 256 : 512, 256));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var status = _rig.P.VideoMode;
        return
        [
            new("MC_STAT", 0x63, status, Describe(status)),
            new("FLASH", 0x00, (byte)(_rig.V.FlashPhase ? 1 : 0), _rig.V.FlashPhase ? "barwy odwrócone" : "barwy normalne"),
            new("EKRAN", 0x00, (byte)((status & 0x80) != 0 ? 1 : 0), (status & 0x80) != 0 ? "0x28000" : "0x20000"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "mode4" => Mode4Checks(),
        "mode8" => Mode8Checks(),
        "flash" => FlashChecks(),
        "control" => ControlChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> Mode4Checks()
    {
        var rig = new Rig();
        rig.Ram[QlScreen.Screen0] = 0x80;
        rig.Render(0x00);
        yield return DemoCheck.Equal("Bit 7 bajtu parzystego (zielona płaszczyzna) zapala piksel 0 na zielono", 0xFF00FF00u, rig.Pixel(0, 0));
        rig.Ram[QlScreen.Screen0] = 0;
        rig.Ram[QlScreen.Screen0 + 1] = 0x80;
        rig.Render(0x00);
        yield return DemoCheck.Equal("Bit 7 bajtu nieparzystego (czerwona płaszczyzna) zapala piksel 0 na czerwono", 0xFFFF0000u, rig.Pixel(0, 0));
        rig.Ram[QlScreen.Screen0] = 0x80;
        rig.Render(0x00);
        yield return DemoCheck.Equal("Oba bity razem dają biały", 0xFFFFFFFFu, rig.Pixel(0, 0));

        rig = new Rig();
        for (var x = 0; x < 8; x++) QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, false, x, 0, Sequence[x]);
        rig.Render(0x00);
        yield return DemoCheck.Equal("Osiem pikseli 0 1 2 3 3 2 1 0 daje: czarny, czerwony, zielony, biały, biały, zielony, czerwony, czarny",
            string.Join(' ', Sequence.Select(static c => $"{QlScreen.Palette4[c]:X8}")), string.Join(' ', Enumerable.Range(0, 8).Select(x => $"{rig.Pixel(x, 0):X8}")));

        rig = new Rig();
        QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, false, 511, 255, 3);
        rig.Render(0x00);
        yield return DemoCheck.True("Wiersz ma 128 bajtów: piksel (511, 255) jest ostatnim pikselem ekranu", rig.Pixel(511, 255) == 0xFFFFFFFF && rig.Pixel(510, 255) == 0xFF000000 && rig.Pixel(0, 255) == 0xFF000000, "tylko (511,255) biały", $"{rig.Pixel(511, 255):X8}");

        rig = new Rig();
        for (var x = 0; x < 512; x++) QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, false, x, 0, x * 4 / 512);
        rig.Render(0x00);
        yield return DemoCheck.Equal("Pasy w mode 4 mają dokładnie 4 różne kolory", 4, Enumerable.Range(0, 512).Select(x => rig.Pixel(x, 0)).Distinct().Count());

        rig = new Rig();
        rig.Ram[QlScreen.Screen0] = 0x40;
        rig.Render(0x00);
        yield return DemoCheck.Equal("Mode 4 nie zna bitu FLASH: bit 6 bajtu parzystego to po prostu piksel 1 (zielony)", 0xFF00FF00u, rig.Pixel(1, 0));
    }

    private static IEnumerable<DemoCheck> Mode8Checks()
    {
        var rig = new Rig();
        for (var color = 0; color < 8; color++) QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, true, color, 0, color);
        rig.Render(0x08);
        yield return DemoCheck.Equal("Osiem kolorów mode 8 (G, R, B): czarny, zielony, czerwony, żółty, niebieski, błękitny, fioletowy, biały",
            string.Join(' ', QlScreen.Palette8.Select(static c => $"{c:X8}")), string.Join(' ', Enumerable.Range(0, 8).Select(i => $"{rig.Pixel(i * 2, 0):X8}")));

        var doubled = true;
        for (var x = 0; x < 256; x++) doubled &= rig.Pixel(x * 2, 0) == rig.Pixel(x * 2 + 1, 0);
        yield return DemoCheck.True("Każdy piksel mode 8 jest rysowany podwójnie (256 → 512 punktów)", doubled, "pary równe", "rozbieżność");

        rig = new Rig();
        rig.Ram[QlScreen.Screen0] = 0x80;
        rig.Render(0x08);
        yield return DemoCheck.Equal("Bit 7 bajtu parzystego to zielony pierwszego piksela", 0xFF00FF00u, rig.Pixel(0, 0));
        rig.Ram[QlScreen.Screen0] = 0x40;
        rig.Render(0x08);
        yield return DemoCheck.Equal("Sam bit FLASH (bit 6) bez koloru jest czarny", 0xFF000000u, rig.Pixel(0, 0));
        rig.Ram[QlScreen.Screen0] = 0;
        rig.Ram[QlScreen.Screen0 + 1] = 0x40;
        rig.Render(0x08);
        yield return DemoCheck.Equal("Bit 6 bajtu nieparzystego to niebieski", 0xFF0000FFu, rig.Pixel(0, 0));

        rig = new Rig();
        QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, true, 3, 0, 7);
        QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, true, 4, 0, 2);
        rig.Render(0x08);
        yield return DemoCheck.True("Para bajtów obejmuje 4 piksele: piksel 3 kończy pierwszą parę, piksel 4 zaczyna następną", rig.Pixel(6, 0) == 0xFFFFFFFF && rig.Pixel(8, 0) == 0xFFFF0000 && rig.Pixel(4, 0) == 0xFF000000, "biały, czerwony", $"{rig.Pixel(6, 0):X8}, {rig.Pixel(8, 0):X8}");
    }

    private static IEnumerable<DemoCheck> FlashChecks()
    {
        const long frame = Zx8302Peripheral.CyclesPerFrame;
        var rig = new Rig();
        QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, true, 0, 0, 1, flash: true);
        QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, true, 1, 0, 1);
        rig.Render(0x08);
        yield return DemoCheck.True("Faza początkowa: piksel z FLASH i bez FLASH są zielone", rig.Pixel(0, 0) == 0xFF00FF00 && rig.Pixel(2, 0) == 0xFF00FF00, "zielony, zielony", $"{rig.Pixel(0, 0):X8}, {rig.Pixel(2, 0):X8}");

        rig.P.Advance(24 * frame);
        yield return DemoCheck.True("Po 24 ramkach faza się nie zmienia", !rig.V.FlashPhase, "faza normalna", "odwrócona");
        rig.P.Advance(frame);
        rig.Render(0x08);
        yield return DemoCheck.True("Po 25 ramkach faza się odwraca: piksel z FLASH zmienia barwę, zwykły zostaje", rig.V.FlashPhase && rig.Pixel(0, 0) == 0xFFFF00FF && rig.Pixel(2, 0) == 0xFF00FF00, "FF00FF (fiolet), 00FF00", $"{rig.Pixel(0, 0):X8}, {rig.Pixel(2, 0):X8}");

        rig.P.Advance(25 * frame);
        rig.Render(0x08);
        yield return DemoCheck.True("Po kolejnych 25 ramkach barwa wraca (okres 50 ramek = 1 Hz przy 50 Hz)", !rig.V.FlashPhase && rig.Pixel(0, 0) == 0xFF00FF00, "zielony", $"{rig.Pixel(0, 0):X8}");

        rig.P.Advance(25 * frame);
        rig.P.Reset();
        yield return DemoCheck.True("Reset (ResetFlashPhase) zeruje fazę migotania", !rig.V.FlashPhase, "faza normalna", "odwrócona");

        var black = new Rig();
        QlScreen.SetPixel(black.Ram, QlScreen.Screen0, true, 0, 0, 0, flash: true);
        black.P.Advance(25 * frame);
        black.Render(0x08);
        yield return DemoCheck.Equal("FLASH odwraca też czerń: czarny piksel z FLASH staje się białym", 0xFFFFFFFFu, black.Pixel(0, 0));

        var mode4 = new Rig();
        mode4.Ram[QlScreen.Screen0] = 0x40;
        mode4.P.Advance(25 * frame);
        mode4.Render(0x00);
        yield return DemoCheck.Equal("W mode 4 faza FLASH nie zmienia obrazu", 0xFF00FF00u, mode4.Pixel(1, 0));
    }

    private static IEnumerable<DemoCheck> ControlChecks()
    {
        var rig = new Rig();
        rig.P.Write(Zx8302Peripheral.BaseAddress + 0x63, 0x8A);
        yield return DemoCheck.Equal("MC_STAT zapisany pod 0x18063 wraca w VideoMode", (byte)0x8A, rig.P.VideoMode);
        rig.P.Reset();
        yield return DemoCheck.Equal("Reset zeruje MC_STAT (mode 4, ekran 0, bez wygaszenia)", (byte)0, rig.P.VideoMode);

        rig = new Rig();
        for (var x = 0; x < 16; x++) QlScreen.SetPixel(rig.Ram, QlScreen.Screen0, false, x, 0, 3);
        rig.Render(0x02);
        yield return DemoCheck.Equal("Bit 1 wygasza ekran: wszystko czarne mimo zawartości pamięci (mode 4)", 1, Enumerable.Range(0, Zx8301Video.Width * Zx8301Video.Height).Select(i => rig.Frame[i]).Distinct().Count());
        rig.Render(0x0A);
        yield return DemoCheck.Equal("Wygaszenie działa też w mode 8", 0xFF000000u, rig.Pixel(0, 0));

        QlScreen.SetPixel(rig.Ram, QlScreen.Screen1, false, 0, 0, 1);
        rig.Render(0x00);
        var screen0 = rig.Pixel(0, 0);
        rig.Render(0x80);
        var screen1 = rig.Pixel(0, 0);
        yield return DemoCheck.True("Bit 7 przełącza na ekran 1 (0x28000): inny obraz niż ekran 0", screen0 == 0xFFFFFFFF && screen1 == 0xFFFF0000, "biały / czerwony", $"{screen0:X8} / {screen1:X8}");

        rig.Render(0x04);
        yield return DemoCheck.Equal("Bity MC_STAT poza 1, 3 i 7 są ignorowane (0x04 = nadal mode 4)", 0xFFFFFFFFu, rig.Pixel(0, 0));

        var tooSmall = new Rig();
        var thrown = false;
        try { tooSmall.V.Render(tooSmall.Ram, 0, new uint[100]); }
        catch (ArgumentException) { thrown = true; }
        yield return DemoCheck.True("Bufor ramki inny niż 512×256 jest odrzucany wyjątkiem", thrown, "ArgumentException", "brak wyjątku");
    }

    private sealed class Rig
    {
        public Zx8301Video V { get; } = new();
        public Zx8302Peripheral P { get; }
        public byte[] Ram { get; } = new byte[QlScreen.RamSize];
        public uint[] Frame { get; } = new uint[Zx8301Video.Width * Zx8301Video.Height];

        public Rig() => P = new Zx8302Peripheral(V, static _ => { });

        public void Render(byte mode) => V.Render(Ram, mode, Frame);

        public uint Pixel(int x, int y) => Frame[y * Zx8301Video.Width + x];
    }
}
