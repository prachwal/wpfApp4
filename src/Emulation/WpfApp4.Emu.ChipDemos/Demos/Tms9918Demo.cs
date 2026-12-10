using System.Globalization;
using WpfApp4.Emu.Devices.Tms9918;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// TMS9918A z MSX na prawdziwej klasie <see cref="Tms9918a"/>: cztery tryby obrazu (Graphics I, Graphics II, Multicolor, Text 40×24), 32 sprite'y
/// (8×8 i 16×16, powiększenie, Early Clock), limit czterech sprite'ów na linii z flagą 5S i numerem piątego, kolizja (flaga C) oraz rejestr statusu
/// z flagą klatki F i przerwaniem. Układ ma w modelu uproszczenia, które demo nazywa wprost: bity 0–4 statusu bez 5S są zerem (prawdziwy układ
/// zostawia tam numer ostatniego przetworzonego sprite'a), dostęp do VRAM nie ma okien czasowych, a ramka tekstu ma lewy margines 18 punktów.
/// </summary>
public sealed class Tms9918Demo : ChipDemo
{
    private const int FrameCycles = 59_736; // 3 579 545 Hz / 59,92 Hz (NTSC)
    private const int NameGraphics1 = 0x1400, ColorGraphics1 = 0x2000, NameGraphics2 = 0x3800, NameLow = 0x0800;
    private const int SpriteAttributes = 0x3B00, SpritePatterns = 0x1800;
    private static readonly string[] ModeNames = ["Graphics I", "Graphics II", "Multicolor", "Text 40×24"];

    private Rig _rig = new();
    private readonly uint[] _pixels = new uint[Tms9918a.FrameSize];
    private long _version;
    private long _remainder;
    private int _phase;
    private int _frames;

    public override string Id => "msx.tms9918";
    public override string Chip => "TMS9918A";
    public override string Group => "MSX";
    public override string Title => "TMS9918A — tryby obrazu, sprite'y, 5S i kolizje";
    public override string Description => "Procesor wideo z MSX: Graphics I (kafle z jednym kolorem na 8 znaków), Graphics II (kolory na wiersz kafla, trzy tablice), Multicolor (bloki 4×4) i Text 40×24, a nad nimi 32 sprite'y 1 bit z kolorem. W linii mieszczą się cztery sprite'y; piąty ustawia 5S i nie jest rysowany, nałożenie się dwóch ustawia flagę C. Demo czyta status po każdej klatce, jak procedura przerwania.";
    public override long ClockHz => 3_579_545;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Tryb obrazu", DemoParameterKind.Choice, 0, 0, 3, Choices: ModeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("backdrop", "Kolor tła / ramki (R7)", DemoParameterKind.Number, 4, 0, 15),
        new("textcolor", "Kolor tekstu (R7, tryb Text)", DemoParameterKind.Number, 15, 0, 15),
        new("sprites", "Liczba sprite'ów", DemoParameterKind.Number, 5, 0, 8),
        new("spacing", "Odstęp sprite'ów w poziomie", DemoParameterKind.Number, 24, 2, 40, Unit: "px"),
        new("spritey", "Pozycja pionowa sprite'ów", DemoParameterKind.Number, 70, 0, 180, Unit: "px"),
        new("size16", "Sprite'y 16×16", DemoParameterKind.Toggle, 0),
        new("magnify", "Powiększenie ×2", DemoParameterKind.Toggle, 0),
        new("animate", "Ruch sprite'ów", DemoParameterKind.Toggle, 1),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("modes", "Tryby obrazu", "Graphics I: jeden bajt koloru na osiem znaków; Graphics II: kolor na wiersz kafla i trzy niezależne tablice; Multicolor: bloki 4×4; Text: sześć punktów na znak. Kolor 0 jest przezroczysty i pokazuje tło; wyłączenie ekranu (R1 bit 6) daje samo tło.",
            ParameterKeys: ["mode", "backdrop", "textcolor"]),
        new("sprites", "Sprite'y", "Pozycja Y liczy się od linii poniżej (Y + 1), 0xD0 kończy listę, niższy numer leży wyżej. Rozmiar 16×16 składa się z czterech wzorów (lewa góra, lewy dół, prawa góra, prawy dół), powiększenie podwaja, bit Early Clock cofa o 32 punkty.",
            ParameterKeys: ["mode", "sprites", "spacing", "spritey", "size16", "magnify", "animate"]),
        new("limit", "Limit czterech sprite'ów na linii (5S)", "Piąty sprite w linii nie jest rysowany; status ustawia 5S (bit 6) i wpisuje jego numer w bitach 0–4, a odczyt statusu kasuje flagę.",
            ParameterKeys: ["sprites", "spacing", "spritey"]),
        new("collision", "Kolizja sprite'ów (C)", "Flaga C (bit 5) powstaje, gdy dwa sprite'y mają zapalony ten sam punkt, także gdy jeden ma kolor 0 (przezroczysty); puste punkty wzoru nie kolidują. Odczyt statusu ją kasuje.",
            ParameterKeys: ["sprites", "spacing", "spritey", "animate"]),
        new("status", "Status, przerwanie i port VRAM", "Flaga F na końcu klatki i przerwanie (R1 bit 5); odczyt statusu kasuje F, C, 5S i zatrzask adresu. Adres składa się z dwóch bajtów, bit 6 drugiego bajtu wybiera zapis, odczyt ma bufor wyprzedzający, a adres zawija się po 16 KB.",
            ParameterKeys: []),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _phase = 0;
        _frames = 0;
        _remainder = 0;
        Build();
    }

    protected override void OnParameterChanged(string key, double value)
    {
        Build();
        Record("VDP", $"{ModeNames[(int)Values["mode"]]}, sprite'ów {(int)Values["sprites"]}");
    }

    protected override void OnStep(long cycles)
    {
        _remainder += cycles;
        while (_remainder >= FrameCycles)
        {
            _remainder -= FrameCycles;
            _frames++;
            if (Values["animate"] != 0) _phase++;
            WriteSprites();
            RenderNow();
            var status = _rig.Vdp.Read(1);
            if ((status & 0x60) != 0)
                Record("STATUS", $"{status:X2}: {StatusText(status)}");
            if (_frames % 60 == 0)
                Record("VBL", $"klatka {_frames.ToString(CultureInfo.InvariantCulture)}");
        }
    }

    private void Build()
    {
        var rig = _rig;
        rig.Vdp.Reset();
        var values = Values;
        rig.SetMode((int)values["mode"], (int)values["backdrop"], (int)values["textcolor"], values["size16"] != 0, values["magnify"] != 0);
        rig.FillScene((int)values["mode"]);
        rig.LoadSpritePatterns();
        WriteSprites();
        RenderNow();
    }

    private void WriteSprites()
    {
        var values = Values;
        var count = (int)values["sprites"];
        var size16 = values["size16"] != 0;
        for (var i = 0; i < count; i++)
        {
            var x = (16 + i * (int)values["spacing"] + _phase) & 0xFF;
            _rig.Sprite(i, x, (int)values["spritey"], size16 ? 4 : i % 4, 2 + i * 2 % 14 + 1);
        }

        _rig.EndSprites(count);
    }

    private void RenderNow()
    {
        _rig.Render();
        var palette = Tms9918a.Palette;
        for (var i = 0; i < _pixels.Length; i++) _pixels[i] = palette[_rig.Indices[i] & 0x0F];
        _version++;
    }

    protected override DemoFrame? ReadFrame() =>
        new(Tms9918a.FrameWidth, Tms9918a.FrameHeight, (uint[])_pixels.Clone(), _version, 8.0 / 7.0, (256, 192));

    private static string StatusText(byte status) => string.Join(' ', new[]
    {
        (status & 0x80) != 0 ? "F" : null,
        (status & 0x40) != 0 ? $"5S (sprite {status & 0x1F})" : null,
        (status & 0x20) != 0 ? "C" : null,
    }.OfType<string>());

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var vdp = _rig.Vdp;
        var state = vdp.CaptureState();
        var views = new List<RegisterView>(12);
        var text = new[]
        {
            $"{((state.Registers[0] & 2) != 0 ? "M3" : "—")}",
            $"{((state.Registers[1] & 0x40) != 0 ? "ekran" : "wygaszony")}, {((state.Registers[1] & 0x20) != 0 ? "INT" : "bez INT")}, {((state.Registers[1] & 2) != 0 ? "16×16" : "8×8")}{((state.Registers[1] & 1) != 0 ? " ×2" : "")}",
            $"nazwy {vdp.NameTableAddress:X4}",
            $"kolory {(state.Registers[3] << 6):X4}",
            $"wzory {((state.Registers[4] & 7) << 11):X4}",
            $"atrybuty sprite'ów {((state.Registers[5] & 0x7F) << 7):X4}",
            $"wzory sprite'ów {((state.Registers[6] & 7) << 11):X4}",
            $"tło {state.Registers[7] & 0x0F}, tekst {state.Registers[7] >> 4}",
        };
        for (var i = 0; i < 8; i++) views.Add(new($"R{i}", i, state.Registers[i], text[i]));
        views.Add(new("STATUS", 0x10, state.Status, StatusText(state.Status)));
        views.Add(new("ADRES", 0x11, (byte)(state.Address >> 8), $"{state.Address:X4}"));
        views.Add(new("INT", 0x12, (byte)(vdp.IntPending ? 1 : 0)));
        return views;
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "modes" => ModeChecks(),
        "sprites" => SpriteChecks(),
        "limit" => LimitChecks(),
        "collision" => CollisionChecks(),
        "status" => StatusChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> ModeChecks()
    {
        var g1 = new Rig();
        g1.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        g1.Fill(0x0008, [0xF0, 0xF0, 0xF0, 0xF0, 0x0F, 0x0F, 0x0F, 0x0F]); // znak 1
        g1.Fill(ColorGraphics1, [0x00, 0x4A]); // znaki 0–7: kolory 0 (przezroczysty); znaki 8–15: pierwszy plan 4, tło A
        g1.Fill(NameGraphics1, [1, 9]);
        g1.Fill(0x0048, [0xFF, 0, 0, 0, 0, 0, 0, 0]); // znak 9: górny wiersz pełny
        g1.Render();
        yield return DemoCheck.True("Graphics I: kolor 0 w pierwszym planie i tle jest przezroczysty, więc pokazuje się kolor tła", g1.Pixel(0, 0) == 1 && g1.Pixel(7, 0) == 1, "tło 1", $"{g1.Pixel(0, 0)}, {g1.Pixel(7, 0)}");
        yield return DemoCheck.True("Graphics I: bajt koloru dotyczy ośmiu znaków (znak 9 → bajt 1): wzór 1 = pierwszy plan 4, tło A", g1.Pixel(8, 0) == 4 && g1.Pixel(8, 1) == 0x0A, "(8,0) = 4, (8,1) = A", $"{g1.Pixel(8, 0)}, {g1.Pixel(8, 1)}");

        var g2 = new Rig();
        g2.SetMode(1, backdrop: 1, textColor: 15, size16: false, magnify: false);
        g2.Fill(NameGraphics2, [0]);
        g2.Fill(NameGraphics2 + 256, [0]); // druga część ekranu (wiersze 8–15) używa własnej tablicy
        g2.Fill(0x0000, [0xFF, 0xFF]);
        g2.Fill(0x0800, [0x00, 0xFF]);
        g2.Fill(0x2000, [0x21, 0x43]); // wiersz 0 kafla: pierwszy plan 2, tło 1; wiersz 1: 4 i 3
        g2.Fill(0x2800, [0x65, 0x87]);
        g2.Render();
        yield return DemoCheck.True("Graphics II: każdy wiersz kafla ma własny kolor (wiersz 0 → 2, wiersz 1 → 4)", g2.Pixel(0, 0) == 2 && g2.Pixel(0, 1) == 4, "2 i 4", $"{g2.Pixel(0, 0)} i {g2.Pixel(0, 1)}");
        yield return DemoCheck.True("Graphics II: druga trzecia część ekranu bierze wzory i kolory z osobnej tablicy (R4 = 03, R3 = FF)", g2.Pixel(0, 64) == 5 && g2.Pixel(0, 65) == 8, "(0,64) = 5, (0,65) = 8", $"{g2.Pixel(0, 64)}, {g2.Pixel(0, 65)}");

        var mc = new Rig();
        mc.SetMode(2, backdrop: 1, textColor: 15, size16: false, magnify: false);
        mc.Fill(NameLow, [0]);
        mc.Fill(0x0000, [0x23, 0x45, 0x67, 0x89]); // cztery wiersze 4×4 dla znaku 0: lewy blok w starszej połówce bajtu
        mc.Render();
        yield return DemoCheck.True("Multicolor: lewa połowa bajtu = lewy blok 4×4, prawa = prawy; kolejne bajty = kolejne wiersze po 4 linie", mc.Pixel(0, 0) == 2 && mc.Pixel(4, 0) == 3 && mc.Pixel(0, 4) == 4 && mc.Pixel(4, 4) == 5 && mc.Pixel(3, 3) == 2, "2 3 / 4 5", $"{mc.Pixel(0, 0)} {mc.Pixel(4, 0)} / {mc.Pixel(0, 4)} {mc.Pixel(4, 4)}");

        var text = new Rig();
        text.SetMode(3, backdrop: 4, textColor: 15, size16: false, magnify: false);
        text.Fill(NameLow, [1, 1]);
        text.Fill(0x0008, [0xF8, 0x84, 0x84, 0x84, 0x84, 0x84, 0x84, 0xF8]);
        text.Render();
        yield return DemoCheck.True("Text: znak ma 6 punktów szerokości, kolor z R7 (starsza połówka), tło z młodszej", text.TextPixel(0, 0) == 15 && text.TextPixel(5, 0) == 4 && text.TextPixel(1, 1) == 4 && text.TextPixel(0, 1) == 15, "(0,0) = 15, (5,0) = 4, (1,1) = 4", $"{text.TextPixel(0, 0)}, {text.TextPixel(5, 0)}, {text.TextPixel(1, 1)}");
        yield return DemoCheck.True("Text: drugi znak zaczyna się 6 punktów dalej; obszar ma 40 × 6 = 240 punktów", text.TextPixel(6, 0) == 15 && text.TextPixel(240, 0) == 4, "(6,0) = 15, poza 240 tło", $"{text.TextPixel(6, 0)}, {text.TextPixel(240, 0)}");

        g1.Vdp.Write(1, 0x80);
        g1.Vdp.Write(1, 0x81); // R1 = 80: ekran wygaszony
        g1.Render();
        yield return DemoCheck.True("R1 bit 6 = 0 wygasza ekran: wszystko jest tłem (R7)", g1.Pixel(8, 0) == 1 && g1.Pixel(0, 100) == 1, "tło 1", $"{g1.Pixel(8, 0)}, {g1.Pixel(0, 100)}");
    }

    private static IEnumerable<DemoCheck> SpriteChecks()
    {
        var rig = new Rig();
        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        rig.LoadSpritePatterns();
        rig.Sprite(0, 10, 20, 1, 6);
        rig.EndSprites(1);
        rig.Render();
        yield return DemoCheck.True("Sprite 8×8 z pozycją Y = 20 zaczyna się w linii 21 (Y + 1) i zajmuje 8×8 punktów", rig.Pixel(10, 21) == 6 && rig.Pixel(17, 28) == 6 && rig.Pixel(10, 20) == 1 && rig.Pixel(10, 29) == 1 && rig.Pixel(9, 21) == 1 && rig.Pixel(18, 21) == 1, "6 w (10..17, 21..28), poza tym tło", $"{rig.Pixel(10, 21)}, {rig.Pixel(10, 20)}, {rig.Pixel(18, 21)}");

        rig.Sprite(0, 10, 20, 1, 0);
        rig.Render();
        yield return DemoCheck.True("Kolor sprite'a 0 jest przezroczysty", rig.Pixel(10, 21) == 1, "tło 1", $"{rig.Pixel(10, 21)}");

        rig.Sprite(0, 10, 20, 1, 6);
        rig.Sprite(1, 12, 20, 1, 9);
        rig.EndSprites(2);
        rig.Render();
        yield return DemoCheck.True("Niższy numer sprite'a leży nad wyższym", rig.Pixel(12, 21) == 6 && rig.Pixel(18, 21) == 9, "(12,21) = 6, (18,21) = 9", $"{rig.Pixel(12, 21)}, {rig.Pixel(18, 21)}");

        rig.Sprite(0, 10, 20, 1, 6);
        rig.Sprite(1, 40, 0xD0, 1, 9);
        rig.Sprite(2, 60, 20, 1, 9);
        rig.Render();
        yield return DemoCheck.True("Y = 0xD0 kończy listę: sprite'y za nim nie są rysowane", rig.Pixel(10, 21) == 6 && rig.Pixel(60, 21) == 1 && rig.Pixel(40, 21) == 1, "tylko sprite 0", $"{rig.Pixel(10, 21)}, {rig.Pixel(40, 21)}, {rig.Pixel(60, 21)}");

        rig.SetMode(0, backdrop: 1, textColor: 15, size16: true, magnify: false);
        rig.Fill(SpritePatterns + 32, new byte[32]);
        rig.Fill(SpritePatterns + 32, Enumerable.Repeat((byte)0xFF, 8).ToArray());          // wzór 4: lewa góra
        rig.Fill(SpritePatterns + 40, Enumerable.Repeat((byte)0x0F, 8).ToArray());          // wzór 5: lewy dół (połowa)
        rig.Fill(SpritePatterns + 48, Enumerable.Repeat((byte)0xF0, 8).ToArray());          // wzór 6: prawa góra (połowa)
        rig.Fill(SpritePatterns + 56, Enumerable.Repeat((byte)0x03, 8).ToArray());          // wzór 7: prawy dół
        rig.Sprite(0, 100, 50, 4, 8);
        rig.EndSprites(1);
        rig.Render();
        yield return DemoCheck.True("16×16: wzór N = lewa góra, N+1 = lewy dół, N+2 = prawa góra, N+3 = prawy dół",
            rig.Pixel(100, 51) == 8 && rig.Pixel(107, 51) == 8      // N: pełny wiersz lewej góry
            && rig.Pixel(104, 59) == 8 && rig.Pixel(100, 59) == 1   // N+1: tylko młodsze 4 bity (0x0F)
            && rig.Pixel(108, 51) == 8 && rig.Pixel(112, 51) == 1   // N+2: tylko starsze 4 bity (0xF0)
            && rig.Pixel(114, 59) == 8 && rig.Pixel(108, 59) == 1,  // N+3: 0x03 → dwa ostatnie punkty
            "cztery ćwiartki we właściwych miejscach", $"{rig.Pixel(100, 51)}, {rig.Pixel(104, 59)}, {rig.Pixel(108, 51)}, {rig.Pixel(114, 59)}");

        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: true);
        rig.LoadSpritePatterns();
        rig.Sprite(0, 10, 20, 1, 6);
        rig.EndSprites(1);
        rig.Render();
        yield return DemoCheck.True("Powiększenie podwaja sprite (8×8 → 16×16 punktów)", rig.Pixel(25, 36) == 6 && rig.Pixel(26, 36) == 1 && rig.Pixel(10, 21) == 6 && rig.Pixel(10, 37) == 1, "do (25, 36), poza tym tło", $"{rig.Pixel(25, 36)}, {rig.Pixel(26, 36)}, {rig.Pixel(10, 37)}");

        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        rig.Sprite(0, 40, 20, 1, 6 | 0x80);
        rig.Render();
        yield return DemoCheck.True("Early Clock (bit 7 koloru) cofa sprite o 32 punkty", rig.Pixel(8, 21) == 6 && rig.Pixel(40, 21) == 1, "(8,21) = 6", $"{rig.Pixel(8, 21)}, {rig.Pixel(40, 21)}");

        rig.Sprite(0, 100, 0xFF, 1, 6);
        rig.Render();
        yield return DemoCheck.True("Y = 0xFF (−1): sprite zaczyna się w linii 0", rig.Pixel(100, 0) == 6 && rig.Pixel(100, 7) == 6 && rig.Pixel(100, 8) == 1, "linie 0–7", $"{rig.Pixel(100, 0)}, {rig.Pixel(100, 7)}, {rig.Pixel(100, 8)}");
    }

    private static IEnumerable<DemoCheck> LimitChecks()
    {
        var rig = new Rig();
        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        rig.LoadSpritePatterns();
        for (var i = 0; i < 6; i++) rig.Sprite(i, 10 + i * 20, 50, 1, 2 + i);
        rig.EndSprites(6);
        rig.Render();
        var status = rig.Vdp.Read(1);
        yield return DemoCheck.True("Piąty sprite w linii ustawia 5S i wpisuje swój numer (4) w bitach 0–4", (status & 0x40) != 0 && (status & 0x1F) == 4, "5S = 1, numer 4", $"status {status:X2}");
        yield return DemoCheck.True("Sprite'y 0–3 są widoczne, 4 i 5 nie", rig.Pixel(10, 51) == 2 && rig.Pixel(70, 51) == 5 && rig.Pixel(90, 51) == 1 && rig.Pixel(110, 51) == 1, "2, 5, tło, tło", $"{rig.Pixel(10, 51)}, {rig.Pixel(70, 51)}, {rig.Pixel(90, 51)}, {rig.Pixel(110, 51)}");
        yield return DemoCheck.Equal("Odczyt statusu kasuje F, C i 5S (bity 7–5)", (byte)0, (byte)(rig.Vdp.Read(1) & 0xE0));

        var staggered = new Rig();
        staggered.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        staggered.LoadSpritePatterns();
        for (var i = 0; i < 6; i++) staggered.Sprite(i, 10 + i * 20, 20 + i * 12, 1, 2 + i);
        staggered.EndSprites(6);
        staggered.Render();
        var clean = staggered.Vdp.Read(1);
        yield return DemoCheck.True("Sprite'y w różnych liniach nie przekraczają limitu: bez 5S", (clean & 0x40) == 0 && staggered.Pixel(110, 21 + 5 * 12) == 7, "5S = 0, szósty widoczny", $"status {clean:X2}");

        var early = new Rig();
        early.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        early.LoadSpritePatterns();
        for (var i = 0; i < 5; i++) early.Sprite(i, 10 + i * 20, 50, 1, 2 + i);
        early.Sprite(5, 200, 0xD0, 1, 9);
        early.Render();
        yield return DemoCheck.True("Pięć sprite'ów przed znacznikiem 0xD0: piąty (numer 4) zgłasza 5S", (early.Vdp.Read(1) & 0x5F) == 0x44, "5S, numer 4", "inny status");
    }

    private static IEnumerable<DemoCheck> CollisionChecks()
    {
        var rig = new Rig();
        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        rig.LoadSpritePatterns();
        rig.Sprite(0, 10, 50, 1, 2);
        rig.Sprite(1, 100, 50, 1, 3);
        rig.EndSprites(2);
        rig.Render();
        yield return DemoCheck.True("Sprite'y rozłączne: flaga C = 0", (rig.Vdp.Read(1) & 0x20) == 0, "C = 0", "C = 1");

        rig.Sprite(1, 14, 50, 1, 3);
        rig.Render();
        var status = rig.Vdp.Read(1);
        yield return DemoCheck.True("Nałożenie dwóch sprite'ów ustawia flagę C (bit 5)", (status & 0x20) != 0, "C = 1", $"status {status:X2}");
        yield return DemoCheck.Equal("Odczyt statusu kasuje C (i F)", (byte)0, (byte)(rig.Vdp.Read(1) & 0xE0));

        rig.Sprite(1, 14, 50, 1, 0);
        rig.Render();
        yield return DemoCheck.True("Sprite z kolorem 0 też koliduje, choć go nie widać", (rig.Vdp.Read(1) & 0x20) != 0, "C = 1", "C = 0");

        rig.Fill(SpritePatterns, [0xFF, 0, 0, 0, 0, 0, 0, 0]);
        rig.Fill(SpritePatterns + 16, [0, 0xFF, 0, 0, 0, 0, 0, 0]);
        rig.Sprite(0, 10, 50, 0, 2);
        rig.Sprite(1, 10, 50, 2, 3);
        rig.Render();
        yield return DemoCheck.True("Puste punkty wzoru nie kolidują: dwa sprite'y w tym samym miejscu, ale zapalone w różnych wierszach", (rig.Vdp.Read(1) & 0x20) == 0, "C = 0", "C = 1");

        var hidden = new Rig();
        hidden.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        hidden.LoadSpritePatterns();
        for (var i = 0; i < 5; i++) hidden.Sprite(i, 10 + i * 20, 50, 1, 2 + i);
        hidden.Sprite(5, 90, 50, 1, 9); // szósty, nałożony na piąty (obaj poza limitem czterech)
        hidden.EndSprites(6);
        hidden.Render();
        yield return DemoCheck.True("Sprite'y poza limitem czterech nie biorą udziału w kolizji", (hidden.Vdp.Read(1) & 0x20) == 0, "C = 0", "C = 1");
    }

    private static IEnumerable<DemoCheck> StatusChecks()
    {
        var rig = new Rig();
        rig.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        yield return DemoCheck.True("Przed klatką F = 0 i nie ma przerwania", rig.Vdp.CaptureState().Status == 0 && !rig.Vdp.IntPending, "status 00", $"{rig.Vdp.CaptureState().Status:X2}");
        rig.Render();
        yield return DemoCheck.True("Koniec klatki ustawia F, przerwanie wymaga R1 bit 5", rig.Vdp.CaptureState().Status == 0x80 && rig.Vdp.IntPending, "F = 1, INT = 1", $"{rig.Vdp.CaptureState().Status:X2}, INT = {rig.Vdp.IntPending}");
        rig.Vdp.Write(1, 0xC0);
        rig.Vdp.Write(1, 0x81);
        yield return DemoCheck.True("Wyłączenie bitu 5 R1 gasi linię INT, flaga F zostaje", !rig.Vdp.IntPending && rig.Vdp.CaptureState().Status == 0x80, "INT = 0, F = 1", $"INT = {rig.Vdp.IntPending}");
        yield return DemoCheck.Equal("Odczyt statusu zwraca F", (byte)0x80, rig.Vdp.Read(1));
        yield return DemoCheck.Equal("… i go kasuje", (byte)0x00, rig.Vdp.Read(1));

        var vram = new Rig();
        vram.Fill(0x0100, [0x11, 0x22, 0x33]);
        vram.Addr(0x0100, write: false);
        var first = vram.Vdp.Read(0);
        var second = vram.Vdp.Read(0);
        yield return DemoCheck.True("Ustawienie adresu odczytu ładuje bufor wyprzedzający: pierwszy odczyt to bajt spod adresu", first == 0x11 && second == 0x22, "11, 22", $"{first:X2}, {second:X2}");

        vram.Addr(0x0200, write: true);
        vram.Vdp.Write(0, 0xA1);
        vram.Vdp.Write(0, 0xA2);
        yield return DemoCheck.True("Zapis danych zwiększa adres o 1", vram.Vdp.Vram[0x0200] == 0xA1 && vram.Vdp.Vram[0x0201] == 0xA2, "A1 A2", $"{vram.Vdp.Vram[0x0200]:X2} {vram.Vdp.Vram[0x0201]:X2}");

        vram.Addr(0x3FFF, write: true);
        vram.Vdp.Write(0, 0xB1);
        vram.Vdp.Write(0, 0xB2);
        yield return DemoCheck.True("Adres zawija się po 16 KB (3FFF → 0000)", vram.Vdp.Vram[0x3FFF] == 0xB1 && vram.Vdp.Vram[0] == 0xB2, "B1 w 3FFF, B2 w 0000", $"{vram.Vdp.Vram[0x3FFF]:X2}, {vram.Vdp.Vram[0]:X2}");

        vram.Addr(0x0300, write: true);
        vram.Vdp.Write(1, 0x44);
        vram.Vdp.Write(1, 0x87); // R7 = 44: nie rusza adresu
        vram.Vdp.Write(0, 0xC1);
        yield return DemoCheck.True("Zapis rejestru (drugi bajt 1xxxxrrr) nie zmienia adresu VRAM", vram.Vdp.Registers[7] == 0x44 && vram.Vdp.Vram[0x0300] == 0xC1, "R7 = 44, C1 w 0300", $"R7 = {vram.Vdp.Registers[7]:X2}, {vram.Vdp.Vram[0x0300]:X2}");

        var latch = new Rig();
        latch.Vdp.Write(1, 0x55); // pierwszy bajt czeka w zatrzasku
        latch.Vdp.Read(1);        // odczyt statusu kasuje zatrzask
        latch.Addr(0x0010, write: true);
        latch.Vdp.Write(0, 0xD1);
        yield return DemoCheck.True("Odczyt statusu kasuje zatrzask pierwszego bajtu (kolejny adres jest składany od nowa)", latch.Vdp.Vram[0x0010] == 0xD1, "D1 w 0010", $"{latch.Vdp.Vram[0x0010]:X2}");

        var plain = new Rig();
        plain.SetMode(0, backdrop: 1, textColor: 15, size16: false, magnify: false);
        plain.Render();
        yield return DemoCheck.Equal("Model: bez 5S bity 0–4 statusu = 0 (prawdziwy układ zostawia tam numer ostatniego sprite'a)", (byte)0x80, plain.Vdp.Read(1));
    }

    internal sealed class Rig
    {
        public Tms9918a Vdp { get; } = new();
        public byte[] Indices { get; } = new byte[Tms9918a.FrameSize];

        public Rig() => EndSprites(0);

        public void Reg(int register, int value)
        {
            Vdp.Write(1, (byte)value);
            Vdp.Write(1, (byte)(0x80 | register));
        }

        public void Addr(int address, bool write)
        {
            Vdp.Write(1, (byte)address);
            Vdp.Write(1, (byte)(((address >> 8) & 0x3F) | (write ? 0x40 : 0)));
        }

        public void Fill(int address, ReadOnlySpan<byte> data)
        {
            Addr(address, write: true);
            foreach (var value in data) Vdp.Write(0, value);
        }

        public void SetMode(int mode, int backdrop, int textColor, bool size16, bool magnify)
        {
            Reg(0, mode == 1 ? 0x02 : 0x00);
            Reg(1, 0xE0 | (mode == 2 ? 0x08 : mode == 3 ? 0x10 : 0x00) | (size16 ? 0x02 : 0x00) | (magnify ? 0x01 : 0x00));
            Reg(2, mode switch { 0 => NameGraphics1 >> 10, 1 => NameGraphics2 >> 10, _ => NameLow >> 10 });
            Reg(3, mode == 1 ? 0xFF : ColorGraphics1 >> 6);
            Reg(4, mode == 1 ? 0x03 : 0x00);
            Reg(5, SpriteAttributes >> 7);
            Reg(6, SpritePatterns >> 11);
            Reg(7, (mode == 3 ? textColor << 4 : 0) | backdrop);
        }

        public void LoadSpritePatterns()
        {
            Fill(SpritePatterns, [0x3C, 0x42, 0x81, 0x81, 0x81, 0x81, 0x42, 0x3C]);                   // 0: pierścień
            Fill(SpritePatterns + 8, [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);               // 1: pełny
            Fill(SpritePatterns + 16, [0x18, 0x3C, 0x7E, 0xFF, 0xFF, 0x7E, 0x3C, 0x18]);              // 2: romb
            Fill(SpritePatterns + 24, [0x18, 0x18, 0x18, 0xFF, 0xFF, 0x18, 0x18, 0x18]);              // 3: krzyż
            Fill(SpritePatterns + 32, [0x0F, 0x30, 0x40, 0x40, 0x80, 0x80, 0x80, 0x80]);              // 4: lewa góra (16×16)
            Fill(SpritePatterns + 40, [0x80, 0x80, 0x80, 0x80, 0x40, 0x40, 0x30, 0x0F]);              // 5: lewy dół
            Fill(SpritePatterns + 48, [0xF0, 0x0C, 0x02, 0x02, 0x01, 0x01, 0x01, 0x01]);              // 6: prawa góra
            Fill(SpritePatterns + 56, [0x01, 0x01, 0x01, 0x01, 0x02, 0x02, 0x0C, 0xF0]);              // 7: prawy dół
        }

        /// <summary>Sprite o numerze <paramref name="index"/>; <paramref name="y"/> to wartość z tablicy atrybutów (obraz zaczyna się linię niżej).</summary>
        public void Sprite(int index, int x, int y, int pattern, int color) => Fill(SpriteAttributes + index * 4, [(byte)y, (byte)x, (byte)pattern, (byte)color]);

        public void EndSprites(int count) => Fill(SpriteAttributes + count * 4, [0xD0]);

        public void FillScene(int mode)
        {
            var data = new byte[0x300];
            switch (mode)
            {
                case 0:
                    for (var i = 0; i < 256; i++) Fill(i * 8, Glyph(i));
                    for (var i = 0; i < 32; i++) Fill(ColorGraphics1 + i, [(byte)(((2 + i % 14) << 4) | ((i * 3 + 4) % 14 + 2))]);
                    for (var i = 0; i < data.Length; i++) data[i] = (byte)(((i % 32) + (i / 32) * 3) & 0xFF);
                    Fill(NameGraphics1, data);
                    break;
                case 1:
                    for (var tile = 0; tile < 3 * 256; tile++) Fill(tile * 8, Glyph(tile));
                    for (var tile = 0; tile < 3 * 256; tile++)
                        for (var row = 0; row < 8; row++)
                            Fill(0x2000 + tile * 8 + row, [(byte)((((tile / 256) * 3 + row) % 14 + 2) << 4 | ((row * 5 + tile % 7) % 14 + 2))]);
                    for (var i = 0; i < data.Length; i++) data[i] = (byte)(i & 0xFF);
                    Fill(NameGraphics2, data);
                    break;
                case 2:
                    for (var code = 0; code < 192; code++)
                        for (var k = 0; k < 8; k++) Fill(code * 8 + k, [(byte)((((code * 7 + k * 3) & 15) << 4) | ((code * 5 + k) & 15))]);
                    for (var row = 0; row < 24; row++)
                        for (var col = 0; col < 32; col++) Fill(NameLow + row * 32 + col, [(byte)((row / 4) * 32 + col)]);
                    break;
                default:
                    for (var i = 0; i < 256; i++) Fill(i * 8, Glyph(i));
                    for (var i = 0; i < 960; i++) Fill(NameLow + i, [(byte)(33 + (i + i / 40 * 3) % 90)]);
                    break;
            }
        }

        private static byte[] Glyph(int code)
        {
            var rows = new byte[8];
            for (var row = 0; row < 8; row++) rows[row] = (byte)((code * 37 + row * 91) ^ (code << (row & 3)));
            return rows;
        }

        public void Render() => Vdp.RenderFrame(Indices);

        public byte Pixel(int x, int y) => Indices[(y + 24) * Tms9918a.FrameWidth + x + 12];

        public byte TextPixel(int x, int y) => Indices[(y + 24) * Tms9918a.FrameWidth + x + 18];
    }
}
