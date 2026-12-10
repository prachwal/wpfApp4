using System.Globalization;
using WpfApp4.Emu.Machines.MegaDrive;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// VDP Mega Drive (tryb 5) na prawdziwej klasie <see cref="MegaDriveVdp"/>, sterowany tak jak przez 68000: słowami przez porty danych (0xC00000) i kontrolny (0xC00004).
/// Plany A i B z tabel nazw w VRAM, kafelki 8×8 po 4 bity, paleta CRAM (4 linie po 16 kolorów, 9 bitów), sprite'y z listą powiązaną,
/// przewijanie z HScroll (VRAM) i VSRAM, trzy rodzaje DMA oraz przerwania V (poziom 6) i H (poziom 4).
/// </summary>
public sealed class MegaDriveVdpDemo : ChipDemo
{
    private const int PlaneA = 0xC000;
    private const int PlaneB = 0xE000;
    private const int SpriteTable = 0xBC00;
    private const int HScrollTable = 0xB800;
    private const int TilesA = 4;

    private VdpRig _rig = new(0);
    private readonly uint[] _pixels = new uint[MegaDriveVdp.Width * MegaDriveVdp.Height];
    private readonly int[] _cram = new int[64];
    private long _version;
    private int _frames;
    private int _phase;

    public override string Id => "megadrive.vdp";
    public override string Chip => "VDP";
    public override string Group => "Mega Drive";
    public override string Title => "Mega Drive — VDP: plany, kafelki, paleta, sprite'y, DMA i przerwania";
    public override string Description => "VDP rysuje obraz z pamięci wideo (VRAM, 64 KB): dwa przewijane plany (A nad B) złożone z kafelków 8×8 po 4 bity, do 80 sprite'ów z listą powiązaną i paletę CRAM (4 linie po 16 kolorów, 3 bity na składową). 68000 steruje nim słowami przez port kontrolny i danych; FIFO ma 4 miejsca, a DMA (z pamięci 68000, wypełnienie, kopia VRAM) liczy sloty magistrali VDP.";
    public override long ClockHz => MegaDriveProfile.All[0].MasterClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("region", "System telewizyjny", DemoParameterKind.Choice, 0, 0, 1, Choices: [new DemoChoice(0, "NTSC (224 linie, 60 Hz)"), new DemoChoice(1, "PAL (240 linii, 50 Hz)")]),
        new("ascrollx", "Plan A: przewijanie poziome", DemoParameterKind.Number, 0, -255, 255, Unit: "px"),
        new("ascrolly", "Plan A: przewijanie pionowe", DemoParameterKind.Number, 0, 0, 255, Unit: "px"),
        new("bscrollx", "Plan B: przewijanie poziome", DemoParameterKind.Number, 0, -255, 255, Unit: "px"),
        new("bscrolly", "Plan B: przewijanie pionowe", DemoParameterKind.Number, 0, 0, 255, Unit: "px"),
        new("spritex", "Sprite: pozycja X", DemoParameterKind.Number, 40, 0, 290, Unit: "px"),
        new("spritey", "Sprite: pozycja Y", DemoParameterKind.Number, 150, 0, 200, Unit: "px"),
        new("animate", "Ruch (przewijanie planu B i sprite)", DemoParameterKind.Toggle, 1),
        new("entry", "Wpis CRAM", DemoParameterKind.Number, 1, 0, 63),
        new("red", "Czerwony (3 bity)", DemoParameterKind.Number, 7, 0, 7),
        new("green", "Zielony (3 bity)", DemoParameterKind.Number, 0, 0, 7),
        new("blue", "Niebieski (3 bity)", DemoParameterKind.Number, 0, 0, 7),
        new("setcolor", "Zapisz wpis CRAM", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("ports", "Porty, FIFO i odczyt", "Rejestr ustawia słowo 0x8Rvv, adres i kod komendy składają się z dwóch słów portu kontrolnego. Zapisy danych idą do FIFO (4 słowa) i trafiają do pamięci w slotach VDP, adres rośnie o rejestr 15; odczyt zwraca kolejne słowa.",
            ParameterKeys: []),
        new("cram", "Paleta CRAM", "64 słowa po 9 bitów (bity 0EEE → BGR po 3 bity), cztery linie po 16 kolorów; kolor 0 każdej linii jest przezroczysty, a tłem jest wpis 0. Wartość 7 daje 255, 1 daje 36.",
            ParameterKeys: ["entry", "red", "green", "blue", "setcolor"]),
        new("planes", "Plany A i B oraz priorytety", "Plan A leży nad B; kolor 0 kafelka jest przezroczysty. Bit priorytetu kafelka wynosi go ponad plan o niższym priorytecie, bity 12 i 11 odbijają kafelek w pionie i w poziomie, bity 14–13 wybierają linię palety.",
            ParameterKeys: []),
        new("scroll", "Przewijanie", "Tablica HScroll w VRAM: słowo 0 przewija plan A, słowo 1 plan B (dodatnia wartość przesuwa obraz w prawo). VSRAM: wpis 0 to plan A, wpis 1 plan B (dodatnia wartość przesuwa w górę). Plan 64×32 kafelki zawija się po 512 × 256 punktach.",
            ParameterKeys: ["ascrollx", "ascrolly", "bscrollx", "bscrolly", "animate"]),
        new("sprites", "Sprite'y", "Tablica sprite'ów (8 bajtów na wpis): pozycja Y i X z przesunięciem 128, rozmiar do 4×4 kafelków, powiązanie z następnym wpisem (0 kończy listę), odbicia i priorytet. W H40 na linii mieści się 20 sprite'ów, w H32 16; nadmiar ustawia flagę w statusie, nakładanie się dwóch drugą.",
            ParameterKeys: ["spritex", "spritey", "animate"]),
        new("dma", "DMA", "Trzy rodzaje: z pamięci 68000 do VRAM, wypełnienie (zaczyna się zapisem danych) i kopia w obrębie VRAM. Słowo przechodzi co ok. 112 taktów głównych w obrazie i co ok. 40 w wygaszaniu; to przybliżenie przepustowości magistrali VDP.",
            ParameterKeys: []),
        new("interrupts", "Przerwania V i H", "Przerwanie V (poziom 6) po ostatniej widocznej linii (224 w NTSC, 240 w PAL), jeśli rejestr 1 bit 5 jest włączony. Przerwanie H (poziom 4) co (rejestr 10 + 1) linii, jeśli rejestr 0 bit 4 jest włączony. Odczyt statusu kasuje oczekujące przerwanie.",
            ParameterKeys: ["region"]),
    ];

    protected override void OnReset() => Build();

    private void Build()
    {
        _rig = new VdpRig((int)Values["region"]);
        _frames = 0;
        _phase = 0;
        _rig.Setup();
        LoadScene();
        var values = Values;
        for (var i = 0; i < 64; i++) _cram[i] = DefaultCram(i);
        _rig.WriteCram(0, _cram);
        WriteScroll(values);
        WriteSprites(values);
        RenderNow();
        Record("VDP", _rig.Profile.IsPal ? "PAL, 313 linii" : "NTSC, 262 linie");
    }

    /// <summary>Kolory linii 0 to tęcza, linie 1 i 2 przesuwają jej składowe, linia 3 to skala szarości; wpis 0 linii 0 to ciemnoniebieskie tło.</summary>
    private static int DefaultCram(int index)
    {
        var line = index >> 4;
        var n = index & 15;
        if (index == 0) return Rgb(0, 0, 2);
        if (n == 0) return 0;
        if (line == 3) return Rgb(n >> 1, n >> 1, n >> 1);
        var (r, g, b) = Hue(n);
        return line switch { 0 => Rgb(r, g, b), 1 => Rgb(g, b, r), _ => Rgb(b, r, g) };
    }

    private static (int R, int G, int B) Hue(int n) => n switch
    {
        1 => (7, 0, 0), 2 => (0, 7, 0), 3 => (0, 0, 7), 4 => (7, 7, 0), 5 => (0, 7, 7), 6 => (7, 0, 7), 7 => (7, 7, 7),
        8 => (4, 0, 0), 9 => (0, 4, 0), 10 => (0, 0, 4), 11 => (4, 4, 0), 12 => (0, 4, 4), 13 => (4, 0, 4), 14 => (4, 4, 4), _ => (7, 4, 0),
    };

    private static int Rgb(int r, int g, int b) => (b << 9) | (g << 5) | (r << 1);

    private void LoadScene()
    {
        for (var tile = 1; tile <= 15; tile++) _rig.WriteTile(tile, VdpRig.SolidTile(tile));
        _rig.WriteTile(16, VdpRig.Stripes());
        _rig.WriteTile(17, VdpRig.Glyph());
        for (var row = 0; row < 32; row++)
        {
            _rig.Command(PlaneB + row * 128, 1);
            for (var col = 0; col < 64; col++) _rig.Word((3 << 13) | 16);
        }
        // Prostokąt z glifów (naprzemiennie odbitych) na planie A: przez kolor 0 glifu prześwituje plan B.
        for (var row = 6; row < 18; row++)
        {
            _rig.Command(PlaneA + (row * 64 + 8) * 2, 1);
            for (var col = 8; col < 32; col++)
            {
                var flip = ((col + row) & 1) != 0 ? 0x0800 : (row & 1) != 0 ? 0x1000 : 0;
                _rig.Word((1 << 13) | flip | 17);
            }
        }
    }

    private void WriteScroll(IReadOnlyDictionary<string, double> values)
    {
        var phase = values["animate"] != 0 ? _phase : 0;
        _rig.Command(HScrollTable, 1);
        _rig.Word((int)values["ascrollx"] & 0x3FF);
        _rig.Word(((int)values["bscrollx"] - phase) & 0x3FF);
        _rig.Command(0, 5);
        _rig.Word((int)values["ascrolly"]);
        _rig.Word((int)values["bscrolly"]);
    }

    private void WriteSprites(IReadOnlyDictionary<string, double> values)
    {
        var x = (int)values["spritex"];
        if (values["animate"] != 0) x = (x + _phase) % 290;
        var y = (int)values["spritey"];
        _rig.WriteSprite(0, x, y, 2, 2, 1, TilesA);
        _rig.WriteSprite(1, x + 24, y, 1, 1, 2, (2 << 13) | 0x0800 | 17);
        _rig.WriteSprite(2, x, y + 20, 4, 1, 0, 8);
    }

    private void RenderNow()
    {
        _rig.Frame();
        Align();
        _rig.Vdp.Frame.Span.CopyTo(_pixels);
        _version++;
    }

    /// <summary>Doprowadza VDP do początku ramki (linia 0, faza 0) i kasuje oczekujące przerwania, żeby krok o całą liczbę ramek liczył VBL dokładnie.</summary>
    private void Align()
    {
        var vdp = _rig.Vdp;
        var profile = _rig.Profile;
        if (vdp.Line != 0 || vdp.LinePhase != 0)
            vdp.Advance((long)(profile.LinesPerFrame - vdp.Line) * MegaDriveVdp.MasterCyclesPerLine - vdp.LinePhase, profile);
        vdp.ReadWord(4);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var values = Values;
        switch (key)
        {
            case "region":
                Build();
                break;
            case "ascrollx" or "ascrolly" or "bscrollx" or "bscrolly":
                WriteScroll(values);
                RenderNow();
                Record("HScroll/VSRAM", $"A: {values["ascrollx"].ToString("0", CultureInfo.InvariantCulture)}, {values["ascrolly"].ToString("0", CultureInfo.InvariantCulture)}; B: {values["bscrollx"].ToString("0", CultureInfo.InvariantCulture)}, {values["bscrolly"].ToString("0", CultureInfo.InvariantCulture)}");
                break;
            case "spritex" or "spritey":
                WriteSprites(values);
                RenderNow();
                Record("Sprite", $"pozycja {values["spritex"].ToString("0", CultureInfo.InvariantCulture)}, {values["spritey"].ToString("0", CultureInfo.InvariantCulture)}");
                break;
            case "setcolor" when value != 0:
                var entry = (int)values["entry"];
                _cram[entry] = Rgb((int)values["red"], (int)values["green"], (int)values["blue"]);
                _rig.WriteCram(entry, [_cram[entry]]);
                RenderNow();
                Record("CRAM", $"wpis {entry} = 0x{_cram[entry]:X4}");
                break;
        }
    }

    protected override void OnStep(long cycles)
    {
        var vdp = _rig.Vdp;
        var profile = _rig.Profile;
        while (cycles > 0)
        {
            var chunk = Math.Min(cycles, MegaDriveVdp.MasterCyclesPerLine - vdp.LinePhase);
            vdp.Advance(chunk, profile);
            cycles -= chunk;
            if (!vdp.VerticalInterruptPending) continue;
            _frames++;
            vdp.Frame.Span.CopyTo(_pixels);
            _version++;
            vdp.ReadWord(4);
            Record("VBL", $"koniec ramki {_frames.ToString(CultureInfo.InvariantCulture)}: przerwanie V (poziom 6)");
            var values = Values;
            if (values["animate"] == 0) continue;
            _phase++;
            _rig.Spent = 0;
            WriteScroll(values);
            WriteSprites(values);
            cycles -= _rig.Spent;
        }
    }

    protected override DemoFrame? ReadFrame() =>
        new(MegaDriveVdp.Width, MegaDriveVdp.Height, (uint[])_pixels.Clone(), _version, 1.0, (MegaDriveVdp.Width, _rig.Profile.VisibleLines));

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var vdp = _rig.Vdp;
        var registers = new List<RegisterView>(28);
        for (var i = 0; i < 24; i++) registers.Add(new($"R{i:D2}", i, _rig.Regs[i], RegisterText(i)));
        registers.Add(new("LINIA", 0x20, (byte)vdp.Line, vdp.Line.ToString(CultureInfo.InvariantCulture)));
        registers.Add(new("FIFO", 0x21, (byte)vdp.FifoCount, $"{vdp.FifoCount}/4"));
        registers.Add(new("DMA", 0x22, vdp.DmaActive ? (byte)1 : (byte)0, vdp.DmaActive ? "trwa" : "bezczynne"));
        return registers;
    }

    private string RegisterText(int register)
    {
        var v = _rig.Regs[register];
        return register switch
        {
            0 => (v & 0x10) != 0 ? "przerwanie H włączone" : "przerwanie H wyłączone",
            1 => $"obraz {((v & 0x40) != 0 ? "włączony" : "wyłączony")}, V {((v & 0x20) != 0 ? "włączone" : "wyłączone")}, DMA {((v & 0x10) != 0 ? "włączone" : "wyłączone")}",
            2 => $"plan A @0x{(v << 10) & 0xE000:X4}",
            4 => $"plan B @0x{(v << 13) & 0xE000:X4}",
            5 => $"sprite'y @0x{(v & 0x7E) << 9:X4}",
            12 => (v & 1) != 0 ? "H40 (320 punktów)" : "H32 (256 punktów)",
            13 => $"HScroll @0x{(v & 0x3F) << 10:X4}",
            15 => $"przyrost adresu {v}",
            16 => $"plan {32 << (v & 3)}×{32 << ((v >> 4) & 3)} kafelków",
            _ => $"0x{v:X2}",
        };
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "ports" => PortChecks(),
        "cram" => CramChecks(),
        "planes" => PlaneChecks(),
        "scroll" => ScrollChecks(),
        "sprites" => SpriteChecks(),
        "dma" => DmaChecks(),
        "interrupts" => InterruptChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private const uint Red = 0xFFFF0000u, Green = 0xFF00FF00u, Blue = 0xFF0000FFu, White = 0xFFFFFFFFu, Black = 0xFF000000u, Yellow = 0xFFFFFF00u;

    /// <summary>Rig z kolorami 1 = czerwony, 2 = zielony, 3 = niebieski w liniach 0 i 1 (linia 1: 1 = biały) i solidnymi kafelkami 1..15.</summary>
    private static VdpRig Fresh(int profile = 0, bool h40 = true)
    {
        var rig = new VdpRig(profile);
        rig.Setup();
        rig.Reg(12, h40 ? 0x81 : 0x00);
        for (var tile = 1; tile <= 15; tile++) rig.WriteTile(tile, VdpRig.SolidTile(tile));
        rig.WriteCram(0, [0, Rgb(7, 0, 0), Rgb(0, 7, 0), Rgb(0, 0, 7), Rgb(7, 7, 0)]);
        rig.WriteCram(16, [0, Rgb(7, 7, 7)]);
        return rig;
    }

    private static IEnumerable<DemoCheck> PortChecks()
    {
        var vdp = new MegaDriveVdp();
        vdp.WriteWord(4, 0x8F04);
        yield return DemoCheck.Equal("Słowo 0x8F04 w porcie kontrolnym ustawia rejestr 15 (przyrost adresu) na 4", (byte)4, vdp.Capture().Registers[15]);

        var rig = new VdpRig(0);
        rig.Reg(15, 2);
        rig.Command(0x5678, 1);
        var state = rig.Vdp.Capture();
        yield return DemoCheck.True("Dwa słowa komendy składają adres (bity 15–14 z drugiego słowa) i kod (1 = zapis VRAM)", state.Address == 0x5678 && state.Code == 1, "adres 0x5678, kod 1", $"adres 0x{state.Address:X}, kod {state.Code}");

        rig.Command(0x0100, 1);
        for (var i = 1; i <= 4; i++) rig.Vdp.WriteWord(0, (ushort)(i * 0x1111));
        var full = rig.Vdp.FifoCount;
        rig.Vdp.Advance(112, rig.Profile);
        var afterOne = rig.Vdp.FifoCount;
        rig.Vdp.Advance(112 * 3, rig.Profile);
        var bytes = rig.Vdp.Capture().Vram;
        var written = bytes[0x100] == 0x11 && bytes[0x101] == 0x11 && bytes[0x102] == 0x22 && bytes[0x104] == 0x33 && bytes[0x106] == 0x44 && bytes[0x107] == 0x44;
        yield return DemoCheck.True("FIFO przyjmuje 4 słowa, jedno opuszcza go co slot VDP (112 taktów), a dane lądują pod adresami rosnącymi o rejestr 15",
            full == 4 && afterOne == 3 && rig.Vdp.FifoCount == 0 && written, "4 → 3 → 0, słowa pod 0x100, 0x102, 0x104, 0x106", $"{full} → {afterOne} → {rig.Vdp.FifoCount}, zapisano = {written}");

        rig.Command(0x0100, 0);
        var first = rig.Vdp.ReadWord(0);
        var second = rig.Vdp.ReadWord(0);
        var third = rig.Vdp.ReadWord(0);
        yield return DemoCheck.True("Komenda odczytu ładuje bufor, a kolejne odczyty portu danych dają kolejne słowa", first == 0x1111 && second == 0x2222 && third == 0x3333, "0x1111, 0x2222, 0x3333", $"0x{first:X4}, 0x{second:X4}, 0x{third:X4}");

        rig.Command(0x0004, 3);
        rig.Word(0x0FFF);
        rig.Command(0x0006, 5);
        rig.Word(0x03FF);
        var memory = rig.Vdp.Capture();
        yield return DemoCheck.True("Kody 3 i 5 zapisują CRAM (maska 0x0EEE) i VSRAM (pełne słowo) pod adresem podzielonym przez 2", memory.Cram[2] == 0x0EEE && memory.Vsram[3] == 0x03FF, "CRAM[2] = 0x0EEE, VSRAM[3] = 0x03FF", $"CRAM[2] = 0x{memory.Cram[2]:X4}, VSRAM[3] = 0x{memory.Vsram[3]:X4}");
    }

    private static IEnumerable<DemoCheck> CramChecks()
    {
        var rig = Fresh();
        rig.Map(PlaneA, 0, 0, 1);
        rig.Map(PlaneA, 1, 0, 2);
        rig.Map(PlaneA, 2, 0, 3);
        rig.Frame();
        yield return DemoCheck.True("Wpisy 7-3-3-bitowe: 7 → 255 (czerwony, zielony, niebieski)", rig.Pixel(0, 0) == Red && rig.Pixel(8, 0) == Green && rig.Pixel(16, 0) == Blue, "czerwony, zielony, niebieski", $"0x{rig.Pixel(0, 0):X8}, 0x{rig.Pixel(8, 0):X8}, 0x{rig.Pixel(16, 0):X8}");

        rig.WriteCram(5, [0x0222, 0x0EEE]);
        rig.Map(PlaneA, 3, 0, 5);
        rig.Map(PlaneA, 4, 0, 6);
        rig.Frame();
        yield return DemoCheck.True("Poziom 1 daje 36 (0x24), poziom 7 daje 255; w CRAM liczą się bity 3–1, 7–5 i 11–9", rig.Pixel(24, 0) == 0xFF242424u && rig.Pixel(32, 0) == White, "0xFF242424 i 0xFFFFFFFF", $"0x{rig.Pixel(24, 0):X8} i 0x{rig.Pixel(32, 0):X8}");

        rig.Command(0, 3);
        rig.Word(0x0FFF);
        yield return DemoCheck.Equal("Zapis do CRAM maskuje nieużywane bity (0x0FFF → 0x0EEE)", (ushort)0x0EEE, rig.Vdp.Capture().Cram[0]);

        rig.Map(PlaneA, 5, 0, 1 | (1 << 13));
        rig.Frame();
        yield return DemoCheck.Equal("Bity 14–13 atrybutu wybierają linię palety: kolor 1 w linii 1 to wpis 17", White, rig.Pixel(40, 0));

        rig.Map(PlaneA, 6, 0, 0);
        rig.Frame();
        yield return DemoCheck.Equal("Kolor 0 jest przezroczysty; tłem jest wpis 0 CRAM (tu biały po poprzednim zapisie)", White, rig.Pixel(48, 0));

        rig.WriteCram(63, [0x0E00]);
        yield return DemoCheck.Equal("CRAM ma 64 wpisy (ostatni pod adresem 126)", (ushort)0x0E00, rig.Vdp.Capture().Cram[63]);
    }

    private static IEnumerable<DemoCheck> PlaneChecks()
    {
        var rig = Fresh();
        rig.Map(PlaneB, 0, 0, 2);
        rig.Map(PlaneA, 0, 0, 1);
        rig.Map(PlaneB, 1, 0, 2);
        rig.Frame();
        yield return DemoCheck.True("Plan A leży nad planem B, a kolor 0 kafelka przepuszcza plan B", rig.Pixel(0, 0) == Red && rig.Pixel(8, 0) == Green, "czerwony (A), zielony (B)", $"0x{rig.Pixel(0, 0):X8}, 0x{rig.Pixel(8, 0):X8}");

        rig.Map(PlaneB, 2, 0, 2 | 0x8000);
        rig.Map(PlaneA, 2, 0, 1);
        rig.Map(PlaneB, 3, 0, 2 | 0x8000);
        rig.Map(PlaneA, 3, 0, 1 | 0x8000);
        rig.Frame();
        yield return DemoCheck.True("Plan B z priorytetem przykrywa plan A bez priorytetu; plan A z priorytetem wygrywa z B z priorytetem", rig.Pixel(16, 0) == Green && rig.Pixel(24, 0) == Red, "zielony, czerwony", $"0x{rig.Pixel(16, 0):X8}, 0x{rig.Pixel(24, 0):X8}");

        // Kafelek 20: tylko lewa kolumna w kolorze 1 oraz tylko górny wiersz w kolorze 2
        var corner = new byte[64];
        for (var i = 0; i < 8; i++) { corner[i * 8] = 1; corner[i] = 2; }
        rig.WriteTile(20, corner);
        rig.Map(PlaneA, 5, 0, 20);
        rig.Map(PlaneA, 6, 0, 20 | 0x0800);
        rig.Map(PlaneA, 7, 0, 20 | 0x1000);
        rig.Frame();
        yield return DemoCheck.True("Bit 11 odbija kafelek w poziomie: lewa kolumna ląduje po prawej", rig.Pixel(40, 3) == Red && rig.Pixel(48, 3) == Black && rig.Pixel(55, 3) == Red, "(40) czerwony, (48) tło, (55) czerwony", $"0x{rig.Pixel(40, 3):X8}, 0x{rig.Pixel(48, 3):X8}, 0x{rig.Pixel(55, 3):X8}");
        yield return DemoCheck.True("Bit 12 odbija kafelek w pionie: górny wiersz ląduje na dole", rig.Pixel(56, 0) == Red && rig.Pixel(60, 7) == Green && rig.Pixel(60, 0) == Black && rig.Pixel(41, 0) == Green, "(56,0) czerwony, (60,7) zielony, (60,0) tło", $"0x{rig.Pixel(56, 0):X8}, 0x{rig.Pixel(60, 7):X8}, 0x{rig.Pixel(60, 0):X8}");

        rig.Map(PlaneA, 8, 0, 1 | (1 << 13));
        rig.Map(PlaneA, 9, 0, 1 | (2 << 13));
        rig.WriteCram(32, [0, Rgb(7, 7, 0)]);
        rig.Frame();
        yield return DemoCheck.True("Linia palety z atrybutu: linia 1 daje biały, linia 2 żółty", rig.Pixel(64, 0) == White && rig.Pixel(72, 0) == 0xFFFFFF00u, "biały, żółty", $"0x{rig.Pixel(64, 0):X8}, 0x{rig.Pixel(72, 0):X8}");
    }

    private static IEnumerable<DemoCheck> ScrollChecks()
    {
        var rig = Fresh();
        rig.Map(PlaneA, 0, 0, 1);
        rig.Map(PlaneB, 0, 0, 2);
        rig.Map(PlaneA, 63, 0, 3);
        rig.Command(HScrollTable, 1);
        rig.Word(8);
        rig.Word(0);
        rig.Frame();
        yield return DemoCheck.True("HScroll: wpis 0 przewija plan A (+8 przesuwa w prawo), wpis 1 plan B — B stoi w miejscu",
            rig.Pixel(0, 0) == Blue && rig.Pixel(8, 0) == Red && rig.Pixel(16, 0) == Black, "(0) niebieski (kolumna 63 planu A), (8) czerwony, plan B zakryty przez A tylko na kolumnie 0",
            $"0x{rig.Pixel(0, 0):X8}, 0x{rig.Pixel(8, 0):X8}, 0x{rig.Pixel(16, 0):X8}");

        rig.Command(HScrollTable, 1);
        rig.Word(0);
        rig.Word(8);
        rig.Frame();
        yield return DemoCheck.True("HScroll plan B: wpis 1 przesuwa tylko plan B, plan A zostaje", rig.Pixel(0, 0) == Red && rig.Pixel(8, 0) == Green, "(0) czerwony (A), (8) zielony (B przesunięty)", $"0x{rig.Pixel(0, 0):X8}, 0x{rig.Pixel(8, 0):X8}");

        rig.Command(HScrollTable, 1);
        rig.Word(0);
        rig.Word(0);
        rig.Map(PlaneA, 0, 1, 4);
        rig.Command(0, 5);
        rig.Word(8);
        rig.Word(0);
        rig.Frame();
        yield return DemoCheck.True("VSRAM: wpis 0 przewija plan A (+8 przesuwa w górę o jeden wiersz kafelków)", rig.Pixel(0, 0) == Yellow, "kafelek z wiersza 1 widoczny w linii 0", $"0x{rig.Pixel(0, 0):X8}");

        rig.Command(0, 5);
        rig.Word(0);
        rig.Word(0);
        rig.Map(PlaneA, 0, 31, 3);
        rig.Command(0, 5);
        rig.Word(0x1F8);
        rig.Word(0);
        rig.Frame();
        yield return DemoCheck.Equal("Plan 64×32 zawija się po 256 liniach: przewinięcie o −8 pokazuje wiersz 31", Blue, rig.Pixel(0, 0));
    }

    private static IEnumerable<DemoCheck> SpriteChecks()
    {
        var rig = Fresh();
        rig.WriteSprite(0, 10, 20, 1, 1, 0, 1);
        rig.Frame();
        yield return DemoCheck.True("Sprite 1×1 na (10,20) rysuje dokładnie 8×8 punktów (współrzędne mają przesunięcie 128)", rig.Pixel(10, 20) == Red && rig.Pixel(17, 27) == Red && rig.Pixel(9, 20) == Black && rig.Pixel(10, 19) == Black && rig.Pixel(18, 20) == Black, "czerwony 10..17 × 20..27, poza tym tło", $"(10,20) = 0x{rig.Pixel(10, 20):X8}, (9,20) = 0x{rig.Pixel(9, 20):X8}");

        // Sprite 2×3 kafelki: kolejność kafelków to kolumna po kolumnie (tile + kolumna × wysokość + wiersz)
        rig.WriteSprite(0, 100, 40, 2, 3, 0, 1);
        rig.Frame();
        yield return DemoCheck.True("Sprite 2×3 ma 16×24 punkty, a kafelki biegną kolumnami: (0,0) = 1, (0,1) = 2, (0,2) = 3, (1,0) = 4",
            rig.Pixel(100, 40) == Red && rig.Pixel(100, 48) == Green && rig.Pixel(100, 56) == Blue && rig.Pixel(108, 40) == Yellow && rig.Pixel(116, 40) == Black && rig.Pixel(100, 64) == Black, "czerwony, zielony, niebieski, żółty; poza 16×24 tło",
            $"0x{rig.Pixel(100, 40):X8}, 0x{rig.Pixel(100, 48):X8}, 0x{rig.Pixel(100, 56):X8}, 0x{rig.Pixel(108, 40):X8}");

        rig.WriteSprite(0, 10, 20, 1, 1, 1, 1);
        rig.WriteSprite(1, 50, 20, 1, 1, 0, 2);
        rig.WriteSprite(2, 90, 20, 1, 1, 0, 3);
        rig.Frame();
        yield return DemoCheck.True("Lista powiązana: wpis 0 → 1, link 0 kończy listę, więc wpis 2 nie jest rysowany", rig.Pixel(10, 20) == Red && rig.Pixel(50, 20) == Green && rig.Pixel(90, 20) == Black, "czerwony, zielony, tło", $"0x{rig.Pixel(10, 20):X8}, 0x{rig.Pixel(50, 20):X8}, 0x{rig.Pixel(90, 20):X8}");

        var corner = new byte[64];
        for (var i = 0; i < 8; i++) corner[i * 8] = 1;
        rig.WriteTile(20, corner);
        rig.WriteSprite(0, 10, 20, 1, 1, 0, 20 | 0x0800);
        rig.Frame();
        yield return DemoCheck.True("Bit 11 odbija sprite w poziomie: lewa kolumna kafelka ląduje po prawej", rig.Pixel(10, 22) == Black && rig.Pixel(17, 22) == Red, "(10) tło, (17) czerwony", $"0x{rig.Pixel(10, 22):X8}, 0x{rig.Pixel(17, 22):X8}");

        rig.Map(PlaneA, 5, 0, 2 | 0x8000);
        rig.Map(PlaneA, 7, 0, 2);
        rig.WriteSprite(0, 40, 0, 1, 1, 1, 1);
        rig.WriteSprite(1, 56, 0, 1, 1, 0, 1);
        rig.Frame();
        yield return DemoCheck.True("Sprite chowa się za kafelkiem z priorytetem, ale jest nad kafelkiem bez priorytetu", rig.Pixel(40, 0) == Green && rig.Pixel(56, 0) == Red, "(40) zielony kafelek, (56) czerwony sprite", $"0x{rig.Pixel(40, 0):X8}, 0x{rig.Pixel(56, 0):X8}");

        yield return DemoCheck.True("Limit sprite'ów na linii: 20 w H40 bez flagi, 21 ustawia bit 6 statusu", LineFlag(true, 20, 0x40) == false && LineFlag(true, 21, 0x40), "20: brak flagi, 21: flaga", $"20: {LineFlag(true, 20, 0x40)}, 21: {LineFlag(true, 21, 0x40)}");
        yield return DemoCheck.True("W H32 limit wynosi 16 na linii", LineFlag(false, 16, 0x40) == false && LineFlag(false, 17, 0x40), "16: brak flagi, 17: flaga", $"16: {LineFlag(false, 16, 0x40)}, 17: {LineFlag(false, 17, 0x40)}");

        var overlap = Fresh();
        overlap.WriteSprite(0, 10, 20, 1, 1, 1, 1);
        overlap.WriteSprite(1, 14, 20, 1, 1, 0, 2);
        overlap.Frame();
        var collided = (overlap.Vdp.ReadWord(4) & 0x20) != 0;
        var apart = Fresh();
        apart.WriteSprite(0, 10, 20, 1, 1, 1, 1);
        apart.WriteSprite(1, 40, 20, 1, 1, 0, 2);
        apart.Frame();
        var separated = (apart.Vdp.ReadWord(4) & 0x20) != 0;
        yield return DemoCheck.True("Dwa nakładające się sprite'y ustawiają bit 5 statusu (kolizja), rozłączne nie", collided && !separated, "nakładają się: tak, rozłączne: nie", $"nakładają się: {collided}, rozłączne: {separated}");
    }

    /// <summary>Ustawia <paramref name="count"/> sprite'ów obok siebie na jednej linii i zwraca, czy w statusie jest bit <paramref name="mask"/>.</summary>
    private static bool LineFlag(bool h40, int count, int mask)
    {
        var rig = Fresh(0, h40);
        for (var i = 0; i < count; i++) rig.WriteSprite(i, i * 8, 20, 1, 1, i == count - 1 ? 0 : i + 1, 1);
        rig.Frame();
        return (rig.Vdp.ReadWord(4) & mask) != 0;
    }

    private static IEnumerable<DemoCheck> DmaChecks()
    {
        var fill = new VdpRig(0);
        fill.Setup();
        fill.Reg(15, 1);
        fill.Reg(19, 3);
        fill.Reg(20, 0);
        fill.Reg(23, 0x80);
        fill.Command(0x0100, 0x21);
        fill.Vdp.WriteWord(0, 0x00AB);
        var busy = fill.Vdp.DmaActive;
        fill.Vdp.Advance(112 * 4, fill.Profile);
        var vram = fill.Vdp.Capture().Vram;
        yield return DemoCheck.True("Wypełnienie: zapis danych po komendzie z bitem DMA zaczyna DMA, bajt 0xAB trafia pod 3 kolejne adresy (przyrost 1)",
            busy && !fill.Vdp.DmaActive && vram[0x100] == 0xAB && vram[0x101] == 0xAB && vram[0x102] == 0xAB && vram[0x103] == 0, "trwa → zakończone, 0xAB × 3", $"trwało = {busy}, {vram[0x100]:X2} {vram[0x101]:X2} {vram[0x102]:X2} {vram[0x103]:X2}");

        var copy = new VdpRig(0);
        copy.Setup();
        copy.Reg(15, 1);
        copy.Command(0x0100, 1);
        copy.Word(0xABCD);
        copy.Reg(19, 2);
        copy.Reg(20, 0);
        copy.Reg(21, 0);
        copy.Reg(22, 1);
        copy.Reg(23, 0xC0);
        copy.Command(0x0200, 0x21);
        copy.Vdp.Advance(112 * 3, copy.Profile);
        var copied = copy.Vdp.Capture().Vram;
        yield return DemoCheck.True("Kopia VRAM: 2 bajty spod 0x0100 trafiają pod 0x0200 (osobny licznik źródła)", copied[0x200] == 0xAB && copied[0x201] == 0xCD, "0xAB 0xCD", $"0x{copied[0x200]:X2} 0x{copied[0x201]:X2}");

        var bus = new VdpRig(0);
        bus.Setup();
        bus.Vdp.SetDmaRead(static address => (ushort)(0x1000 + (address >> 1)));
        bus.Reg(15, 2);
        bus.Reg(19, 4);
        bus.Reg(20, 0);
        bus.Reg(21, 0x00);
        bus.Reg(22, 0x10);
        bus.Reg(23, 0x00);
        bus.Command(0x0400, 0x21);
        bus.Vdp.Advance(112 * 5, bus.Profile);
        var transferred = bus.Vdp.Capture().Vram;
        var words = (transferred[0x400] << 8 | transferred[0x401], transferred[0x406] << 8 | transferred[0x407]);
        yield return DemoCheck.True("DMA z pamięci 68000: 4 słowa spod adresu 0x2000 (rejestry 21–23 = adres słowa 0x1000) trafiają do VRAM, a licznik zgłasza 4 słowa",
            words.Item1 == 0x2000 && words.Item2 == 0x2003 && bus.Vdp.Dma68kWordsProcessed == 4 && !bus.Vdp.DmaActive,
            "0x2000 … 0x2003, 4 słowa", $"pierwsze 0x{words.Item1:X4}, czwarte 0x{words.Item2:X4}, słów {bus.Vdp.Dma68kWordsProcessed}");

        var active = DmaWordsOverOneLine(blanking: false);
        var blank = DmaWordsOverOneLine(blanking: true);
        yield return DemoCheck.True("Przepustowość (przybliżenie VDP): ok. 30 słów na linię w obrazie, ok. 85 w wygaszaniu", active is >= 29 and <= 32 && blank is >= 84 and <= 88, "29–32 w obrazie, 84–88 w wygaszaniu", $"{active} w obrazie, {blank} w wygaszaniu");
    }

    private static long DmaWordsOverOneLine(bool blanking)
    {
        var rig = new VdpRig(0);
        rig.Setup();
        rig.Reg(15, 1);
        rig.Reg(19, 0xFF);
        rig.Reg(20, 0);
        rig.Reg(23, 0x80);
        if (blanking) rig.Vdp.Advance((long)rig.Profile.VisibleLines * MegaDriveVdp.MasterCyclesPerLine, rig.Profile);
        var before = rig.Vdp.DmaWordsProcessed;
        rig.Command(0x0100, 0x21);
        rig.Vdp.WriteWord(0, 0x0055);
        rig.Vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, rig.Profile);
        return rig.Vdp.DmaWordsProcessed - before;
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        var ntsc = MegaDriveProfile.All[0];
        var rig = new VdpRig(0);
        rig.Reg(1, 0x20);
        rig.Vdp.Advance((long)ntsc.VisibleLines * MegaDriveVdp.MasterCyclesPerLine, ntsc);
        var before = rig.Vdp.InterruptLevel;
        rig.Vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, ntsc);
        var after = rig.Vdp.InterruptLevel;
        var status = rig.Vdp.ReadWord(4);
        yield return DemoCheck.True("Przerwanie V (poziom 6) po ostatniej widocznej linii NTSC (224; tu flaga pojawia się pod koniec pierwszej linii wygaszania); odczyt statusu pokazuje bit 7 i kasuje je", before == 0 && after == 6 && (status & 0x80) != 0 && rig.Vdp.InterruptLevel == 0, "0 → 6 → 0, status bit 7", $"{before} → {after} → {rig.Vdp.InterruptLevel}, status 0x{status:X4}");

        var pal = MegaDriveProfile.All[1];
        var palRig = new VdpRig(1);
        palRig.Reg(1, 0x20);
        palRig.Vdp.Advance((long)pal.VisibleLines * MegaDriveVdp.MasterCyclesPerLine, pal);
        var palBefore = palRig.Vdp.InterruptLevel;
        palRig.Vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, pal);
        yield return DemoCheck.True("W PAL przerwanie V pojawia się po 240 liniach", palBefore == 0 && palRig.Vdp.InterruptLevel == 6, "0 → 6", $"{palBefore} → {palRig.Vdp.InterruptLevel}");

        var masked = new VdpRig(0);
        masked.Vdp.Advance((long)(ntsc.VisibleLines + 1) * MegaDriveVdp.MasterCyclesPerLine, ntsc);
        yield return DemoCheck.True("Przy wyłączonym bicie 5 rejestru 1 przerwanie V jest oczekujące, ale nie wywołuje poziomu 6", masked.Vdp.VerticalInterruptPending && masked.Vdp.InterruptLevel == 0, "oczekuje, poziom 0", $"oczekuje = {masked.Vdp.VerticalInterruptPending}, poziom {masked.Vdp.InterruptLevel}");

        var horizontal = new VdpRig(0);
        horizontal.Reg(0, 0x10);
        horizontal.Reg(10, 3);
        var levels = new int[5];
        for (var line = 0; line < 5; line++)
        {
            horizontal.Vdp.Advance(MegaDriveVdp.MasterCyclesPerLine, ntsc);
            levels[line] = horizontal.Vdp.InterruptLevel;
            if (levels[line] != 0) horizontal.Vdp.AcknowledgeInterrupt(4);
        }
        yield return DemoCheck.True("Przerwanie H co (rejestr 10 + 1) linii: przy wartości 3 poziom 4 pojawia się po linii 4, nie wcześniej", levels[0] == 0 && levels[1] == 0 && levels[2] == 0 && levels[3] == 4 && levels[4] == 0, "0, 0, 0, 4, 0", string.Join(", ", levels));

        var priority = new VdpRig(0);
        priority.Reg(0, 0x10);
        priority.Reg(1, 0x20);
        priority.Vdp.Advance((long)(ntsc.VisibleLines + 1) * MegaDriveVdp.MasterCyclesPerLine, ntsc);
        var first = priority.Vdp.InterruptLevel;
        var vector = priority.Vdp.AcknowledgeInterrupt(6);
        var next = priority.Vdp.InterruptLevel;
        yield return DemoCheck.True("Przerwanie V (6) ma pierwszeństwo przed H (4); potwierdzenie poziomu 6 zwraca wektor 30 i odsłania H", first == 6 && vector == 30 && next == 4, "6, wektor 30, potem 4", $"{first}, wektor {vector}, potem {next}");

        var frame = new VdpRig(0);
        frame.Vdp.Advance((long)ntsc.LinesPerFrame * MegaDriveVdp.MasterCyclesPerLine - 1, ntsc);
        var almost = frame.Vdp.FrameVersion;
        frame.Vdp.Advance(1, ntsc);
        yield return DemoCheck.True("Ramka NTSC ma 262 linie po 3420 taktów głównych (ok. 59,92 Hz), PAL 313 linii (ok. 49,70 Hz)",
            almost == 0 && frame.Vdp.FrameVersion == 1 && Math.Abs(ntsc.FramesPerSecond - 59.92) < 0.02 && Math.Abs(MegaDriveProfile.All[1].FramesPerSecond - 49.70) < 0.02, "wersja ramki 0 → 1, 59,92 Hz i 49,70 Hz", $"{almost} → {frame.Vdp.FrameVersion}, {ntsc.FramesPerSecond:F2} Hz i {MegaDriveProfile.All[1].FramesPerSecond:F2} Hz");
    }

    /// <summary>VDP sterowany jak przez 68000: każde słowo portu danych przechodzi przez FIFO, więc po każdym zapisie mija jeden slot (112 taktów).</summary>
    internal sealed class VdpRig(int profileIndex)
    {
        public MegaDriveVdp Vdp { get; } = new();
        public MegaDriveProfile Profile { get; } = MegaDriveProfile.All[profileIndex];
        public byte[] Regs { get; } = new byte[24];

        /// <summary>Takty główne zużyte przez zapisy z <see cref="Word"/>; krok dema odejmuje je od budżetu.</summary>
        public long Spent { get; set; }

        public void Reg(int register, int value)
        {
            Vdp.WriteWord(4, (ushort)(0x8000 | (register << 8) | (value & 0xFF)));
            Regs[register] = (byte)value;
        }

        public void Setup()
        {
            Reg(0, 0x04);
            Reg(1, 0x74);
            Reg(2, PlaneA >> 10);
            Reg(3, 0x28);
            Reg(4, PlaneB >> 13);
            Reg(5, SpriteTable >> 9);
            Reg(10, 0);
            Reg(11, 0);
            Reg(12, 0x81);
            Reg(13, HScrollTable >> 10);
            Reg(15, 2);
            Reg(16, 1);
        }

        public void Command(int address, int code)
        {
            Vdp.WriteWord(4, (ushort)(((code & 3) << 14) | (address & 0x3FFF)));
            Vdp.WriteWord(4, (ushort)(((code >> 2) << 4) | ((address >> 14) & 3)));
        }

        public void Word(int value)
        {
            Vdp.WriteWord(0, (ushort)value);
            Vdp.Advance(112, Profile);
            Spent += 112;
        }

        public void Frame()
        {
            var ticks = (long)MegaDriveVdp.MasterCyclesPerLine * Profile.LinesPerFrame;
            Vdp.Advance(ticks, Profile);
            Spent += ticks;
        }

        public void WriteCram(int index, int[] colors)
        {
            Command(index * 2, 3);
            foreach (var color in colors) Word(color);
        }

        public void WriteTile(int tile, byte[] pixels)
        {
            Command(tile * 32, 1);
            for (var i = 0; i < 64; i += 4) Word((pixels[i] << 12) | (pixels[i + 1] << 8) | (pixels[i + 2] << 4) | pixels[i + 3]);
        }

        public void Map(int plane, int column, int row, int attribute)
        {
            Command(plane + (row * 64 + column) * 2, 1);
            Word(attribute);
        }

        public void WriteSprite(int number, int x, int y, int widthTiles, int heightTiles, int link, int attribute)
        {
            Command(SpriteTable + number * 8, 1);
            Word((y + 128) & 0x3FF);
            Word(((widthTiles - 1) << 10) | ((heightTiles - 1) << 8) | link);
            Word(attribute);
            Word((x + 128) & 0x3FF);
        }

        /// <summary>Punkt obrazu w współrzędnych ekranu (po środkowaniu H32 i przesunięciu NTSC o 8 linii).</summary>
        public uint Pixel(int x, int y)
        {
            var width = (Regs[12] & 1) != 0 ? 320 : 256;
            var row = y + (Profile.IsPal ? 0 : 8);
            return Vdp.Frame.Span[row * MegaDriveVdp.Width + (MegaDriveVdp.Width - width) / 2 + x];
        }

        public static byte[] SolidTile(int color)
        {
            var tile = new byte[64];
            Array.Fill(tile, (byte)color);
            return tile;
        }

        public static byte[] Stripes()
        {
            var tile = new byte[64];
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++) tile[y * 8 + x] = (byte)(((x + y) & 4) == 0 ? 8 : 6);
            return tile;
        }

        /// <summary>Litera „F” z jednym kolorem; przezroczyste tło pokazuje, że kolor 0 przepuszcza plan niżej, a asymetria — odbicia.</summary>
        public static byte[] Glyph()
        {
            string[] rows = ["11111110", "11000000", "11000000", "11111100", "11000000", "11000000", "11000000", "00000000"];
            var tile = new byte[64];
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++) tile[y * 8 + x] = (byte)(rows[y][x] == '1' ? 1 : 0);
            return tile;
        }
    }
}
