using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.Machines.Plus4;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// TED 7360 (Commodore 16 / 116 / Plus/4) na prawdziwej klasie <see cref="Ted7360"/>: ekran znakowy 40×25 w kilku trybach (zwykły z odwróceniem i migotaniem,
/// ECM z czterema tłami, multicolor, bitmapa hires i multicolor), paleta 121 kolorów (15 barw × 8 jasności + czerń), ramka, okno 38×24 i wygaszenie,
/// przerwanie rastra ($FF09/$FF0A/$FF0B), trzy liczniki 16-bitowe ($FF00–$FF05) oraz dwa głosy dźwięku ($FF0E–$FF12) z szumem na głosie 2 i trybem cyfrowym.
/// Model jest uproszczony i demo to mówi: paleta RGB jest przybliżeniem (liczy się struktura barwa × jasność, nie dokładne wartości), znaki liczy RAM
/// (bez ROM-u), ekran jest rysowany linia po linii bez cykli DMA „złej linii” w obrazie, a szum to 8-bitowy rejestr przesuwny taktowany głosem 2.
/// </summary>
public sealed class Ted7360Demo : ChipDemo
{
    private const int AttrBase = 0x0800, CodeBase = 0x0C00, CharBase = 0x1000, BitmapBase = 0x2000;
    private static readonly string[] ModeNames = ["paleta 16 × 8", "tekst 40×25", "ECM (4 tła)", "tekst multicolor", "bitmapa hires", "bitmapa multicolor"];
    private static readonly string[] HueNames = ["czarny", "biały", "czerwony", "błękitny", "fioletowy", "zielony", "niebieski", "żółty", "pomarańczowy", "brązowy", "różowy", "ciemnoszary", "szary", "jasnozielony", "jasnoniebieski", "jasnofioletowy"];

    private readonly short[] _buffer = new short[2048];
    private TedRig _rig = new();
    private long _version = 1;
    private bool _irqSeen;

    public override string Id => "plus4.ted7360";
    public override string Chip => "TED 7360";
    public override string Group => "Commodore";
    public override string Title => "TED — 121 kolorów, tryby ekranu, przerwanie rastra, liczniki i dwa głosy";
    public override string Description => "Układ wideo, dźwięku i liczników Commodore 16 / 116 / Plus/4: paleta 15 barw w 8 jasnościach plus czerń, tryby tekstowy, ECM, multicolor i bitmapowy, ramka z oknem 38×24, przerwanie rastra, trzy liczniki 16-bitowe i dwa głosy prostokątne z szumem. Ekran i dźwięk liczy prawdziwa klasa Ted7360.";
    public override long ClockHz => _rig.Ted.ClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("standard", "Układ", DemoParameterKind.Choice, 0, 0, 1, Choices: [new DemoChoice(0, "PAL (312 linii)"), new DemoChoice(1, "NTSC (262 linie)")]),
        new("mode", "Tryb ekranu", DemoParameterKind.Choice, 0, 0, 5, Choices: ModeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("luma", "Jasność kolorów znaków (bity 4–6)", DemoParameterKind.Number, 6, 0, 7, 1),
        new("bg", "Kolor tła $FF15 (jasność·16 + barwa)", DemoParameterKind.Number, 0x31, 0, 127, 1),
        new("border", "Kolor ramki $FF19 (jasność·16 + barwa)", DemoParameterKind.Number, 0x6E, 0, 127, 1),
        new("rasterline", "Linia przerwania rastra ($FF0B + bit 0 $FF0A)", DemoParameterKind.Number, 100, 0, 311, 1),
        new("irqraster", "Maska przerwania rastra ($FF0A bit 1)", DemoParameterKind.Toggle, 1),
        new("irqt1", "Maska licznika 1 ($FF0A bit 3)", DemoParameterKind.Toggle, 0),
        new("irqt2", "Maska licznika 2 ($FF0A bit 4)", DemoParameterKind.Toggle, 0),
        new("irqt3", "Maska licznika 3 ($FF0A bit 6)", DemoParameterKind.Toggle, 0),
        new("t1", "Licznik 1 (przeładowywany)", DemoParameterKind.Number, 20_000, 1, 65_535, 1, "cykli"),
        new("t2", "Licznik 2", DemoParameterKind.Number, 30_000, 1, 65_535, 1, "cykli"),
        new("t3", "Licznik 3", DemoParameterKind.Number, 40_000, 1, 65_535, 1, "cykli"),
        new("load", "Załaduj i uruchom liczniki", DemoParameterKind.Action, 0),
        new("ack", "Zgaś flagi przerwań ($FF09)", DemoParameterKind.Action, 0),
        new("volume", "Głośność ($FF11 bity 0–3, powyżej 8 bez zmian)", DemoParameterKind.Number, 8, 0, 15, 1),
        new("v1on", "Głos 1 ($FF11 bit 4)", DemoParameterKind.Toggle, 1),
        new("freq1", "Częstotliwość głosu 1 (10 bitów)", DemoParameterKind.Number, 772, 0, 1023, 1),
        new("v2on", "Głos 2 ($FF11 bit 5)", DemoParameterKind.Toggle, 0),
        new("freq2", "Częstotliwość głosu 2 (10 bitów)", DemoParameterKind.Number, 900, 0, 1023, 1),
        new("noise", "Szum na głosie 2 ($FF11 bit 6)", DemoParameterKind.Toggle, 0),
        new("dac", "Tryb cyfrowy ($FF11 bit 7)", DemoParameterKind.Toggle, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("palette", "Paleta 121 kolorów", "15 barw w 8 jasnościach plus jedna czerń: 128 wartości rejestru daje 121 różnych kolorów, jasność rośnie z bitami 4–6, a barwa 0 jest zawsze czarna.",
            ParameterKeys: ["mode", "border"]),
        new("text", "Ekran znakowy", "Kolor znaku z RAM-u atrybutów, tło z $FF15, bit 7 kodu odwraca znak, bit 7 atrybutu miga co 32 ramki, kursor co 16; okno 38×24 i bit DEN zmieniają obszar obrazu.",
            ParameterKeys: ["mode", "luma", "bg", "border"]),
        new("ecm", "ECM i multicolor", "ECM: dwa górne bity kodu wybierają jedno z czterech teł ($FF15–$FF18), znak ma 64 pozycje; multicolor: pary bitów to tło, $FF16, $FF17 i kolor znaku.",
            ParameterKeys: ["mode", "luma", "bg"]),
        new("bitmap", "Bitmapa", "Hires: bit zapalony ma kolor z RAM-u atrybutów, zgaszony z RAM-u kodu; multicolor: pary to tło, kolor z kodu, kolor z atrybutu i $FF16.",
            ParameterKeys: ["mode", "luma", "bg"]),
        new("raster", "Przerwanie rastra", "Flaga rastra ($FF09 bit 1) ustawia się, gdy licznik linii zrówna się z 9-bitowym porównaniem; linię IRQ podnosi dopiero maska $FF0A, a zapis jedynki do $FF09 kasuje flagę.",
            ParameterKeys: ["rasterline", "irqraster", "ack"]),
        new("timers", "Liczniki 1, 2 i 3", "Licznik 1 po przejściu przez zero przeładowuje się z zatrzasku, liczniki 2 i 3 liczą dalej bez przeładowania; każdy ustawia swoją flagę w $FF09 (bity 3, 4 i 6).",
            ParameterKeys: ["t1", "t2", "t3", "load", "irqt1", "irqt2", "irqt3", "ack"]),
        new("voices", "Dwa głosy", "Częstotliwość to zegar podwojony / 16 / (1024 − n); głośność powyżej 8 nie rośnie, tryb cyfrowy daje stały poziom, dwa głosy są uśredniane.",
            ParameterKeys: ["v1on", "freq1", "v2on", "freq2", "volume", "dac"]),
        new("noise", "Szum", "Bit 6 $FF11 zamienia głos 2 w szum z 8-bitowego rejestru przesuwnego; szum jest deterministyczny po resecie, wolniejszy głos zmienia go rzadziej, a bez bitu 5 milczy.",
            ParameterKeys: ["v2on", "freq2", "noise", "volume"]),
    ];

    protected override void OnReset()
    {
        _rig = new TedRig(Values["standard"] == 0);
        _irqSeen = false;
        Audio = new();
        Apply();
    }

    protected override void OnStep(long cycles)
    {
        var ted = _rig.Ted;
        if (ted.Advance(cycles)) _version++;
        int count;
        do
        {
            count = ted.ReadSamples(_buffer);
            for (var index = 0; index < count; index++) EmitSample(_buffer[index]);
        }
        while (count == _buffer.Length);

        if (ted.Irq && !_irqSeen) Record("IRQ", $"TED podnosi przerwanie, $FF09 = ${_rig.R(0x09):X2}");
        _irqSeen = ted.Irq;
    }

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "standard":
                _rig = new TedRig(value == 0);
                Record("układ", value == 0 ? "PAL: 312 linii po 57 cykli" : "NTSC: 262 linie po 57 cykli");
                Apply();
                break;
            case "load":
                if (value == 0) break;
                _rig.LoadTimers((int)Values["t1"], (int)Values["t2"], (int)Values["t3"]);
                Record("liczniki", $"T1 = {Values["t1"]:0} (przeładowywany), T2 = {Values["t2"]:0}, T3 = {Values["t3"]:0}");
                break;
            case "ack":
                if (value == 0) break;
                _rig.W(0x09, 0xFF);
                _irqSeen = false;
                Record("$FF09", "flagi przerwań skasowane");
                break;
            case "mode":
                Apply();
                Record("tryb", ModeNames[(int)value]);
                break;
            default:
                Apply();
                break;
        }
    }

    private void Apply()
    {
        var rig = _rig;
        var raster = (int)Values["rasterline"];
        rig.ApplyVideo((int)Values["mode"], (int)Values["luma"], (int)Values["bg"], (int)Values["border"]);
        rig.W(0x0B, (byte)raster);
        rig.W(0x0A, (byte)(((raster >> 8) & 1) | (Values["irqraster"] != 0 ? 0x02 : 0) | (Values["irqt1"] != 0 ? 0x08 : 0) | (Values["irqt2"] != 0 ? 0x10 : 0) | (Values["irqt3"] != 0 ? 0x40 : 0)));
        var f1 = (int)Values["freq1"];
        var f2 = (int)Values["freq2"];
        rig.W(0x0E, (byte)f1);
        rig.W(0x0F, (byte)f2);
        rig.W(0x10, (byte)(f2 >> 8));
        rig.W(0x12, (byte)((rig.R(0x12) & 0xFC) | (f1 >> 8)));
        rig.W(0x11, (byte)((int)Values["volume"] | (Values["v1on"] != 0 ? 0x10 : 0) | (Values["v2on"] != 0 ? 0x20 : 0) | (Values["noise"] != 0 ? 0x40 : 0) | (Values["dac"] != 0 ? 0x80 : 0)));
        rig.Frame();
        _version++;
    }

    protected override DemoFrame? ReadFrame() =>
        new(Ted7360.CanvasWidth, Ted7360.CanvasHeight, _rig.Ted.Canvas.ToArray(), _version, (4.0 / 3.0) * Ted7360.CanvasHeight / Ted7360.CanvasWidth, (320, 200));

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var rig = _rig;
        var ted = rig.Ted;
        byte R(int register) => rig.R(register);
        var t1 = R(0x00) | (R(0x01) << 8);
        var t2 = R(0x02) | (R(0x03) << 8);
        var t3 = R(0x04) | (R(0x05) << 8);
        var status = R(0x09);
        var control = R(0x11);
        var f1 = R(0x0E) | ((R(0x12) & 3) << 8);
        var f2 = R(0x0F) | ((R(0x10) & 3) << 8);
        string Voice(bool on, int n) => on ? $"{ted.ClockHz * 2.0 / 16 / (1024 - n):F1} Hz" : "wyłączony";
        string Colour(int value) => $"{HueNames[value & 15]}, jasność {(value >> 4) & 7}";
        string Flag(int value, int mask) => (value & mask) != 0 ? "1" : "0";
        return
        [
            new("$FF00/01", 0x00, (byte)t1, $"licznik 1 = {t1}"),
            new("$FF02/03", 0x02, (byte)t2, $"licznik 2 = {t2}"),
            new("$FF04/05", 0x04, (byte)t3, $"licznik 3 = {t3}"),
            new("$FF06", 0x06, R(0x06), $"DEN {Flag(R(0x06), 0x10)}, wiersze {((R(0x06) & 0x08) != 0 ? 25 : 24)}, ECM {Flag(R(0x06), 0x40)}, BMM {Flag(R(0x06), 0x20)}, YSCROLL {R(0x06) & 7}"),
            new("$FF07", 0x07, R(0x07), $"kolumny {((R(0x07) & 0x08) != 0 ? 40 : 38)}, multicolor {Flag(R(0x07), 0x10)}, XSCROLL {R(0x07) & 7}"),
            new("$FF09", 0x09, status, $"flagi: raster {Flag(status, 0x02)}, T1 {Flag(status, 0x08)}, T2 {Flag(status, 0x10)}, T3 {Flag(status, 0x40)}, IRQ {Flag(status, 0x80)}"),
            new("$FF0A", 0x0A, R(0x0A), $"maska, bit 8 porównania rastra = {R(0x0A) & 1}"),
            new("$FF0B", 0x0B, R(0x0B), $"porównanie rastra (młodszy bajt), bieżąca linia {ted.RasterLine}"),
            new("$FF0E", 0x0E, R(0x0E), $"głos 1: {Voice((control & 0x10) != 0, f1)}"),
            new("$FF0F", 0x0F, R(0x0F), $"głos 2: {((control & 0x40) != 0 ? "szum" : "prostokąt")}, {Voice((control & 0x20) != 0, f2)}"),
            new("$FF11", 0x11, control, $"głośność {control & 15}, głos 1 {Flag(control, 0x10)}, głos 2 {Flag(control, 0x20)}, szum {Flag(control, 0x40)}, tryb cyfrowy {Flag(control, 0x80)}"),
            new("$FF15", 0x15, R(0x15), $"tło: {Colour(R(0x15) & 0x7F)}"),
            new("$FF19", 0x19, R(0x19), $"ramka: {Colour(R(0x19) & 0x7F)}"),
            new("$FF1D", 0x1D, R(0x1D), $"raster {ted.RasterLine}"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "palette" => PaletteChecks(),
        "text" => TextChecks(),
        "ecm" => EcmChecks(),
        "bitmap" => BitmapChecks(),
        "raster" => RasterChecks(),
        "timers" => TimerChecks(),
        "voices" => VoiceChecks(cancellationToken),
        "noise" => NoiseChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static string Hex(uint argb) => $"{argb & 0xFFFFFF:X6}";

    private static int Brightness(uint argb) => (int)(((argb >> 16) & 0xFF) + ((argb >> 8) & 0xFF) + (argb & 0xFF));

    private static IEnumerable<DemoCheck> PaletteChecks()
    {
        var all = Enumerable.Range(0, 128).Select(static value => Ted7360.ToArgb((byte)value)).ToArray();
        yield return DemoCheck.Equal("128 wartości rejestru koloru daje 121 różnych kolorów (15 barw × 8 jasności + czerń)", 121, all.Distinct().Count());
        yield return DemoCheck.True("Barwa 0 jest czarna przy każdej z 8 jasności", Enumerable.Range(0, 8).All(luma => all[luma << 4] == 0xFF000000), "8 × 000000", $"{Enumerable.Range(0, 8).Count(luma => all[luma << 4] == 0xFF000000)} z 8");
        var monotonic = Enumerable.Range(1, 15).All(hue => Enumerable.Range(1, 7).All(luma => Brightness(all[(luma << 4) | hue]) > Brightness(all[((luma - 1) << 4) | hue])));
        yield return DemoCheck.True("Dla każdej z 15 barw jasność rośnie wraz z bitami 4–6", monotonic, "rosnąca", "nie");
        yield return DemoCheck.True("Biały o jasności 7 to FFFFFF, o jasności 0 jest ciemny, ale nie czarny", all[0x71] == 0xFFFFFFFF && all[0x01] != 0xFF000000 && Brightness(all[0x01]) < Brightness(all[0x71]) / 4, "FFFFFF / ciemny", $"{Hex(all[0x71])} / {Hex(all[0x01])}");
        yield return DemoCheck.True("Bit 7 rejestru koloru jest ignorowany (siedem bitów)", Ted7360.ToArgb(0xF5) == Ted7360.ToArgb(0x75), "taki sam", "inny");

        var rig = new TedRig();
        rig.ApplyVideo(0, luma: 6, background: 0x31, border: 0x6E);
        rig.Frame();
        var grid = true;
        for (var luma = 0; luma < 8 && grid; luma++)
        for (var hue = 0; hue < 16 && grid; hue++)
            grid = rig.Pixel(hue * 8 + 2, luma * 8 + 2) == Ted7360.ToArgb((byte)((luma << 4) | hue));
        yield return DemoCheck.True("Siatka 16 × 8 na ekranie ma w każdej komórce kolor ze swojej jasności i barwy", grid, "128 zgodnych", "niezgodne");
    }

    private static IEnumerable<DemoCheck> TextChecks()
    {
        const int Bg = 0x41, Fg = 0x75, Border = 0x32;
        var colorFg = Ted7360.ToArgb(Fg);
        var colorBg = Ted7360.ToArgb(Bg);
        var colorBorder = Ted7360.ToArgb(Border);
        var rig = new TedRig();
        rig.Setup(0x1B, 0x08, 0x00, Bg, Border);
        rig.Cell(0, 1, Fg);       // pełny
        rig.Cell(1, 0, Fg);       // pusty
        rig.Cell(2, 0x81, Fg);    // pełny odwrócony
        rig.Cell(3, 0x80, Fg);    // pusty odwrócony
        rig.Cell(4, 2, Fg);       // szachownica 0xAA
        rig.Cell(40 * 24, 1, Fg); // ostatni wiersz
        rig.Frame();
        yield return DemoCheck.True("Okno tekstu 320×200 zaczyna się w (32, 32) kanwy 384×264; poza nim jest ramka", rig.Ted.Canvas[0] == colorBorder && rig.Pixel(0, 0) == colorFg, $"{Hex(colorBorder)} / {Hex(colorFg)}", $"{Hex(rig.Ted.Canvas[0])} / {Hex(rig.Pixel(0, 0))}");
        yield return DemoCheck.True("Pusty znak ma kolor tła z $FF15", rig.Pixel(8, 0) == colorBg, Hex(colorBg), Hex(rig.Pixel(8, 0)));
        yield return DemoCheck.True("Bit 7 kodu odwraca znak: pełny staje się tłem, pusty kolorem znaku", rig.Pixel(16, 0) == colorBg && rig.Pixel(24, 0) == colorFg, $"{Hex(colorBg)} / {Hex(colorFg)}", $"{Hex(rig.Pixel(16, 0))} / {Hex(rig.Pixel(24, 0))}");
        yield return DemoCheck.True("Szachownica 0xAA: piksel 0 kolor znaku, piksel 1 tło", rig.Pixel(32, 0) == colorFg && rig.Pixel(33, 0) == colorBg, $"{Hex(colorFg)} / {Hex(colorBg)}", $"{Hex(rig.Pixel(32, 0))} / {Hex(rig.Pixel(33, 0))}");

        var edge = rig.Pixel(0, 199);
        rig.W(0x06, 0x13);
        rig.Frame();
        yield return DemoCheck.True("RSEL = 0 (24 wiersze) chowa cztery górne i cztery dolne linie okna w ramce", edge == colorFg && rig.Pixel(0, 199) == colorBorder && rig.Pixel(0, 3) == colorBorder && rig.Pixel(0, 4) == colorFg, "ramka na liniach 0–3 i 196–199", $"199: {Hex(rig.Pixel(0, 199))}, 3: {Hex(rig.Pixel(0, 3))}");

        rig.W(0x06, 0x1B);
        rig.W(0x07, 0x00);
        rig.Frame();
        yield return DemoCheck.True("CSEL = 0 (38 kolumn) chowa po 8 punktów z lewej i z prawej", rig.Pixel(0, 10) == colorBorder && rig.Pixel(8, 10) == colorBg && rig.Pixel(319, 10) == colorBorder, "ramka, tło, ramka", $"{Hex(rig.Pixel(0, 10))} {Hex(rig.Pixel(8, 10))} {Hex(rig.Pixel(319, 10))}");

        rig.W(0x07, 0x08);
        rig.W(0x06, 0x0B);
        rig.Frame();
        yield return DemoCheck.True("DEN = 0 wygasza ekran: całe okno ma kolor ramki", rig.Pixel(0, 0) == colorBorder && rig.Pixel(100, 100) == colorBorder, Hex(colorBorder), Hex(rig.Pixel(0, 0)));

        var flash = new TedRig();
        flash.Setup(0x1B, 0x08, 0x00, Bg, Border);
        flash.Cell(0, 1, Fg | 0x80);
        flash.Frame();
        var before = flash.Pixel(0, 0);
        for (var frame = 0; frame < 32; frame++) flash.Frame();
        yield return DemoCheck.True("Bit 7 atrybutu miga (kolor znaku ma 7 bitów): w ramce 32 pełny znak jest odwrócony", before == colorFg && flash.Pixel(0, 0) == colorBg, $"{Hex(colorFg)} → {Hex(colorBg)}", $"{Hex(before)} → {Hex(flash.Pixel(0, 0))}");

        var cursor = new TedRig();
        cursor.Setup(0x1B, 0x08, 0x00, Bg, Border);
        cursor.Cell(6, 1, Fg);
        cursor.W(0x0D, 6);
        cursor.Frame();
        var off = cursor.Pixel(48, 0);
        for (var frame = 0; frame < 16; frame++) cursor.Frame();
        yield return DemoCheck.True("Kursor ($FF0C/$FF0D) odwraca komórkę co 16 ramek", off == colorFg && cursor.Pixel(48, 0) == colorBg, $"{Hex(colorFg)} → {Hex(colorBg)}", $"{Hex(off)} → {Hex(cursor.Pixel(48, 0))}");
    }

    private static IEnumerable<DemoCheck> EcmChecks()
    {
        int[] backgrounds = [0x21, 0x32, 0x43, 0x54];
        var rig = new TedRig();
        rig.Setup(0x5B, 0x08, 0x00, backgrounds[0], 0x00);
        rig.W(0x16, (byte)backgrounds[1]);
        rig.W(0x17, (byte)backgrounds[2]);
        rig.W(0x18, (byte)backgrounds[3]);
        for (var index = 0; index < 4; index++) rig.Cell(index, index << 6, 0x75);
        rig.Cell(4, 0x41, 0x75);   // tło 1, znak 1 (pełny)
        rig.Cell(5, 0x81, 0x75);   // tło 2, znak 1; bit 7 nie odwraca w ECM
        rig.Frame();
        var shown = Enumerable.Range(0, 4).Select(index => rig.Pixel(index * 8, 0)).ToArray();
        yield return DemoCheck.True("Dwa górne bity kodu wybierają tło spośród $FF15, $FF16, $FF17 i $FF18", shown.SequenceEqual(backgrounds.Select(static value => Ted7360.ToArgb((byte)value))), "4 różne tła", string.Join(' ', shown.Select(Hex)));
        yield return DemoCheck.True("W ECM znak ma 6 bitów kodu: 0x41 to znak 1 (pełny) w kolorze znaku", rig.Pixel(32, 0) == Ted7360.ToArgb(0x75), Hex(Ted7360.ToArgb(0x75)), Hex(rig.Pixel(32, 0)));
        yield return DemoCheck.True("W ECM bit 7 kodu nie odwraca znaku (pełny zostaje kolorem znaku)", rig.Pixel(40, 0) == Ted7360.ToArgb(0x75), Hex(Ted7360.ToArgb(0x75)), Hex(rig.Pixel(40, 0)));

        var multi = new TedRig();
        multi.Setup(0x1B, 0x18, 0x00, 0x21, 0x00);
        multi.W(0x16, 0x32);
        multi.W(0x17, 0x43);
        multi.Cell(0, 4, 0x75);   // 0x1B = 00 01 10 11
        multi.Cell(1, 4, 0x75);
        multi.Frame();
        uint[] expected = [Ted7360.ToArgb(0x21), Ted7360.ToArgb(0x32), Ted7360.ToArgb(0x43), Ted7360.ToArgb(0x75)];
        var pairs = Enumerable.Range(0, 4).Select(pair => multi.Pixel(pair * 2, 0)).ToArray();
        yield return DemoCheck.True("Multicolor: pary bitów 00, 01, 10, 11 to $FF15, $FF16, $FF17 i kolor znaku", pairs.SequenceEqual(expected), "tło, 16, 17, znak", string.Join(' ', pairs.Select(Hex)));
        yield return DemoCheck.True("Każda para bitów to dwa punkty tego samego koloru", Enumerable.Range(0, 4).All(pair => multi.Pixel(pair * 2, 0) == multi.Pixel(pair * 2 + 1, 0)), "pary podwojone", "nie");
        yield return DemoCheck.True("Multicolor dotyczy całego ekranu (bit 4 $FF07), nie pojedynczej komórki: sąsiednia komórka też ma pary", multi.Pixel(8 + 2, 0) == expected[1] && multi.Pixel(8 + 6, 0) == expected[3], $"{Hex(expected[1])} / {Hex(expected[3])}", $"{Hex(multi.Pixel(10, 0))} / {Hex(multi.Pixel(14, 0))}");

        multi.W(0x07, 0x08);
        multi.Frame();
        yield return DemoCheck.True("Po zgaszeniu bitu 4 $FF07 ten sam znak to zwykłe 8 punktów: punkt 3 jest kolorem znaku", multi.Pixel(3, 0) == expected[3] && multi.Pixel(2, 0) == expected[0], $"{Hex(expected[3])} / {Hex(expected[0])}", $"{Hex(multi.Pixel(3, 0))} / {Hex(multi.Pixel(2, 0))}");
    }

    private static IEnumerable<DemoCheck> BitmapChecks()
    {
        const int Attr = 0x75, Code = 0x32, Bg = 0x21, Mc = 0x43;
        var rig = new TedRig();
        rig.Setup(0x3B, 0x08, 0x08, Bg, 0x00);
        rig.W(0x16, Mc);
        rig.Cell(0, Code, Attr);
        rig.Cell(1, Code, Attr);
        rig.Ram[BitmapBase] = 0x80;
        rig.Ram[BitmapBase + 8 + 3] = 0xC0;
        rig.Frame();
        yield return DemoCheck.True("Hires: bit zapalony ma kolor z RAM-u atrybutów ($0800), zgaszony z RAM-u kodu ($0C00)", rig.Pixel(0, 0) == Ted7360.ToArgb(Attr) && rig.Pixel(1, 0) == Ted7360.ToArgb(Code), $"{Hex(Ted7360.ToArgb(Attr))} / {Hex(Ted7360.ToArgb(Code))}", $"{Hex(rig.Pixel(0, 0))} / {Hex(rig.Pixel(1, 0))}");
        yield return DemoCheck.True("Bitmapa leży komórka po komórce: bajt 8 + 3 to linia 3 komórki 1", rig.Pixel(8, 3) == Ted7360.ToArgb(Attr) && rig.Pixel(9, 3) == Ted7360.ToArgb(Attr) && rig.Pixel(10, 3) == Ted7360.ToArgb(Code), "dwa punkty znaku, potem kod", $"{Hex(rig.Pixel(8, 3))} {Hex(rig.Pixel(9, 3))} {Hex(rig.Pixel(10, 3))}");
        yield return DemoCheck.True("Linia bez zapalonych bitów w całości ma kolor z RAM-u kodu", Enumerable.Range(0, 8).All(x => rig.Pixel(x, 5) == Ted7360.ToArgb(Code)), Hex(Ted7360.ToArgb(Code)), Hex(rig.Pixel(3, 5)));

        var multi = new TedRig();
        multi.Setup(0x3B, 0x18, 0x08, Bg, 0x00);
        multi.W(0x16, Mc);
        multi.Cell(0, Code, Attr);
        multi.Ram[BitmapBase] = 0x1B;   // 00 01 10 11
        multi.Frame();
        uint[] expected = [Ted7360.ToArgb(Bg), Ted7360.ToArgb(Code), Ted7360.ToArgb(Attr), Ted7360.ToArgb(Mc)];
        var shown = Enumerable.Range(0, 4).Select(pair => multi.Pixel(pair * 2, 0)).ToArray();
        yield return DemoCheck.True("Multicolor: pary to tło $FF15, kolor z kodu, kolor z atrybutu i $FF16", shown.SequenceEqual(expected), "tło, kod, atrybut, $FF16", string.Join(' ', shown.Select(Hex)));
        yield return DemoCheck.True("Para bitów to dwa punkty o tym samym kolorze", Enumerable.Range(0, 4).All(pair => multi.Pixel(pair * 2, 0) == multi.Pixel(pair * 2 + 1, 0)), "podwojone", "nie");

        var baseAddress = (rig.R(0x12) & 0x38) << 10;
        yield return DemoCheck.True("Bitmapa pobiera dane spod adresu z bitów 3–5 $FF12 (tu $2000), nie z generatora znaków", baseAddress == BitmapBase, "$2000", $"${baseAddress:X4}");
    }

    private static IEnumerable<DemoCheck> RasterChecks()
    {
        var rig = new TedRig();
        rig.W(0x0B, 100);
        rig.W(0x0A, 0x02);
        rig.Advance(99 * Ted7360.CyclesPerLine);
        yield return DemoCheck.True("Przed linią porównania flaga rastra jest zgaszona i nie ma IRQ", (rig.R(0x09) & 0x02) == 0 && !rig.Ted.Irq, "0, brak IRQ", $"{rig.R(0x09):X2}");
        rig.Advance(Ted7360.CyclesPerLine);
        yield return DemoCheck.True("W linii 100 flaga rastra ustawia się, a przy włączonej masce wchodzi IRQ i bit 7 $FF09", (rig.R(0x09) & 0x82) == 0x82 && rig.Ted.Irq && rig.Ted.RasterLine == 100, "flaga i IRQ", $"{rig.R(0x09):X2}");
        rig.W(0x09, 0x02);
        yield return DemoCheck.True("Zapis jedynki do $FF09 kasuje flagę i gasi IRQ", (rig.R(0x09) & 0x82) == 0 && !rig.Ted.Irq, "0", $"{rig.R(0x09):X2}");
        rig.Advance(312 * Ted7360.CyclesPerLine);
        yield return DemoCheck.True("Flaga ustawia się znowu co ramkę (312 linii PAL)", (rig.R(0x09) & 0x02) != 0, "ustawiona", "zgaszona");

        var masked = new TedRig();
        masked.W(0x0B, 50);
        masked.W(0x0A, 0x00);
        masked.Advance(50 * Ted7360.CyclesPerLine);
        yield return DemoCheck.True("Bez maski flaga się ustawia, ale linia IRQ i bit 7 zostają zgaszone", (masked.R(0x09) & 0x02) != 0 && !masked.Ted.Irq && (masked.R(0x09) & 0x80) == 0, "flaga bez IRQ", $"{masked.R(0x09):X2}");

        var high = new TedRig();
        high.W(0x0B, 14);
        high.W(0x0A, 0x03);
        high.Advance(270 * Ted7360.CyclesPerLine);
        yield return DemoCheck.True("Bit 0 $FF0A to dziewiąty bit porównania: 256 + 14 = linia 270", high.Ted.RasterLine == 270 && (high.R(0x09) & 0x02) != 0 && high.R(0x1D) == 14 && (high.R(0x1C) & 1) == 1, "linia 270, $FF1C bit 0 = 1", $"linia {high.Ted.RasterLine}, FF1D {high.R(0x1D)}, FF1C {high.R(0x1C):X2}");

        yield return DemoCheck.True("Niewykorzystane bity $FF09 czytają się jako 1 (maska 0x21), a $FF0A ma bity 5 i 7 w jedynce", (rig.R(0x09) & 0x21) == 0x21 && (rig.R(0x0A) & 0xA0) == 0xA0, "0x21, 0xA0", $"{rig.R(0x09):X2}, {rig.R(0x0A):X2}");
        yield return DemoCheck.WithinPercent("Ramka PAL: zegar / (312 × 57) ≈ 50 Hz", 50, Ted7360.PalClockHz / (312.0 * 57), 0.5, "Hz");
        yield return DemoCheck.WithinPercent("Ramka NTSC: zegar / (262 × 57) ≈ 60 Hz", 60, Ted7360.NtscClockHz / (262.0 * 57), 0.5, "Hz");
    }

    private static IEnumerable<DemoCheck> TimerChecks()
    {
        var rig = new TedRig();
        rig.W(0x00, 0x10);
        rig.W(0x01, 0x00);
        yield return DemoCheck.True("Zapis starszego bajtu licznika 1 ładuje go i uruchamia (16)", rig.R(0x00) == 16 && rig.R(0x01) == 0, "16", $"{rig.R(0x00)}");
        rig.Advance(16);
        yield return DemoCheck.True("Po 16 cyklach licznik 1 doszedł do 0, flaga jeszcze zgaszona", rig.R(0x00) == 0 && (rig.R(0x09) & 0x08) == 0, "0, brak flagi", $"{rig.R(0x00)}, {rig.R(0x09):X2}");
        rig.Advance(1);
        yield return DemoCheck.True("Cykl później przeładował się z zatrzasku (16) i ustawił flagę bit 3", rig.R(0x00) == 16 && (rig.R(0x09) & 0x08) != 0, "16, flaga", $"{rig.R(0x00)}, {rig.R(0x09):X2}");
        rig.W(0x00, 0x05);
        rig.Advance(10);
        yield return DemoCheck.True("Zapis młodszego bajtu zatrzymuje licznik 1 (wartość stoi)", rig.R(0x00) == 16, "16", $"{rig.R(0x00)}");

        var two = new TedRig();
        two.W(0x02, 0x05);
        two.W(0x03, 0x00);
        two.W(0x04, 0x03);
        two.W(0x05, 0x00);
        two.Advance(5);
        yield return DemoCheck.True("Liczniki 2 i 3 po 5 cyklach: T2 = 0 bez flagi, T3 minął zero i ma flagę bit 6", two.R(0x02) == 0 && (two.R(0x09) & 0x10) == 0 && (two.R(0x09) & 0x40) != 0, "T2 0, flaga T3", $"{two.R(0x02)}, {two.R(0x09):X2}");
        two.Advance(2);
        yield return DemoCheck.True("Licznik 2 po przejściu przez zero ustawia flagę bit 4 i liczy dalej do 0xFFFE bez przeładowania", (two.R(0x09) & 0x10) != 0 && two.R(0x02) == 0xFE && two.R(0x03) == 0xFF, "FFFE, flaga", $"{two.R(0x03):X2}{two.R(0x02):X2}");

        two.W(0x09, 0xFF);
        yield return DemoCheck.True("Zapis jedynek do $FF09 kasuje flagi liczników", (two.R(0x09) & 0x58) == 0, "brak flag", $"{two.R(0x09):X2}");

        var irq = new TedRig();
        irq.W(0x0A, 0x08);
        irq.W(0x00, 0x04);
        irq.W(0x01, 0x00);
        irq.Advance(5);
        yield return DemoCheck.True("Maska bit 3 $FF0A + flaga licznika 1 podnosi IRQ i bit 7 $FF09", irq.Ted.Irq && (irq.R(0x09) & 0x80) != 0, "IRQ", "brak");

        var ones = new TedRig();
        ones.W(0x00, 0x34);
        ones.W(0x01, 0x12);
        yield return DemoCheck.Equal("Licznik 1 = $1234 czyta się jako młodszy $34 i starszy $12", "34 12", $"{ones.R(0x00):X2} {ones.R(0x01):X2}");
    }

    private static short[] Render(TedRig rig, long cycles, CancellationToken cancellationToken)
    {
        var samples = new List<short>();
        var buffer = new short[4096];
        while (cycles > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(cycles, 16_384);
            rig.Ted.Advance(slice);
            cycles -= slice;
            int count;
            do
            {
                count = rig.Ted.ReadSamples(buffer);
                for (var index = 0; index < count; index++) samples.Add(buffer[index]);
            }
            while (count == buffer.Length);
        }
        return [.. samples];
    }

    private static TedRig Tone(byte control, int freq1 = 772, int freq2 = 900)
    {
        var rig = new TedRig();
        rig.W(0x0E, (byte)freq1);
        rig.W(0x12, (byte)((rig.R(0x12) & 0xFC) | (freq1 >> 8)));
        rig.W(0x0F, (byte)freq2);
        rig.W(0x10, (byte)(freq2 >> 8));
        rig.W(0x11, control);
        return rig;
    }

    private static IEnumerable<DemoCheck> VoiceChecks(CancellationToken cancellationToken)
    {
        const long Half = Ted7360.PalClockHz / 2;
        double Hz(byte control, int f1 = 772, int f2 = 900) => AudioAnalysis.ZeroCrossingFrequency(Render(Tone(control, f1, f2), Half, cancellationToken), 44_100);
        double Expected(int n) => Ted7360.PalClockHz * 2.0 / 16 / (1024 - n);

        yield return DemoCheck.WithinPercent("Głos 1, n = 772: zegar × 2 / 16 / (1024 − n) ≈ 440 Hz", Expected(772), Hz(0x18), 2, "Hz");
        yield return DemoCheck.WithinPercent("Głos 2, n = 900 (starsze bity w $FF10): ≈ 894 Hz", Expected(900), Hz(0x28), 2, "Hz");
        yield return DemoCheck.WithinPercent("Głos 1, n = 1000 (dwa górne bity w $FF12): ≈ 4618 Hz", Expected(1000), Hz(0x18, 1000), 3, "Hz");

        var loud = AudioAnalysis.Rms(Render(Tone(0x18), Half, cancellationToken));
        var louder = AudioAnalysis.Rms(Render(Tone(0x1F), Half, cancellationToken));
        var half = AudioAnalysis.Rms(Render(Tone(0x14), Half, cancellationToken));
        var mute = AudioAnalysis.Rms(Render(Tone(0x10), Half / 2, cancellationToken));
        yield return DemoCheck.WithinPercent("Głośność powyżej 8 nie rośnie: 15 brzmi tak samo jak 8", loud, louder, 0.5, "RMS");
        yield return DemoCheck.WithinPercent("Głośność 4 to połowa głośności 8", loud / 2, half, 1, "RMS");
        yield return DemoCheck.True("Głośność 0 wycisza", mute < 0.01, "RMS < 0,01", $"RMS {mute:F4}");

        var off = AudioAnalysis.Rms(Render(Tone(0x08), Half / 2, cancellationToken));
        yield return DemoCheck.True("Bez bitów 4 i 5 $FF11 oba głosy milczą", off < 0.01, "RMS < 0,01", $"RMS {off:F4}");

        var both = Render(Tone(0x38), Half, cancellationToken);
        var peak = both.Max(static s => Math.Abs((int)s));
        yield return DemoCheck.True("Dwa głosy naraz są uśredniane: szczyt nie przekracza jednego głosu (9000)", peak <= 9_001, "≤ 9000", $"{peak}");

        var dac = Render(Tone(0x88), Half / 8, cancellationToken);
        var dacQuarter = Render(Tone(0x84), Half / 8, cancellationToken);
        yield return DemoCheck.True("Tryb cyfrowy (bit 7): stały poziom proporcjonalny do głośności, bez przebiegu", dac.Distinct().Count() == 1 && dac[0] == 12_000 && dacQuarter[0] == 6_000, "12000 i 6000", $"{dac[0]} i {dacQuarter[0]}");
    }

    private static IEnumerable<DemoCheck> NoiseChecks(CancellationToken cancellationToken)
    {
        const long Half = Ted7360.PalClockHz / 2;
        var noise = Render(Tone(0x68, freq2: 900), Half, cancellationToken);
        var square = Render(Tone(0x28, freq2: 900), Half, cancellationToken);
        var changes = Changes(noise);
        yield return DemoCheck.WithinPercent("Szum ma ten sam poziom co głos prostokątny (±1 razy głośność)", AudioAnalysis.Rms(square), AudioAnalysis.Rms(noise), 5, "RMS");
        yield return DemoCheck.True("Szum zmienia znak nieregularnie: przejść jest dużo więcej niż jedno na okres tonu", changes > 100, "> 100 zmian", $"{changes}");

        var again = Render(Tone(0x68, freq2: 900), Half, cancellationToken);
        yield return DemoCheck.True("Po resecie rejestr szumu startuje od 0xFF: dwa układy dają ten sam przebieg", noise.AsSpan().SequenceEqual(again), "identyczny", "różny");

        var slow = Changes(Render(Tone(0x68, freq2: 500), Half, cancellationToken));
        yield return DemoCheck.True("Wolniejszy głos 2 (n = 500 zamiast 900) przesuwa rejestr rzadziej, więc zmian jest mniej", slow < changes, $"< {changes}", $"{slow}");

        var silent = AudioAnalysis.Rms(Render(Tone(0x48, freq2: 900), Half / 2, cancellationToken));
        yield return DemoCheck.True("Sam bit 6 bez bitu 5 (głos 2 wyłączony) nie daje dźwięku", silent < 0.01, "RMS < 0,01", $"RMS {silent:F4}");

        var mute = AudioAnalysis.Rms(Render(Tone(0x60, freq2: 900), Half / 2, cancellationToken));
        yield return DemoCheck.True("Głośność 0 wycisza szum", mute < 0.01, "RMS < 0,01", $"RMS {mute:F4}");

        var mixed = Render(Tone(0x78, freq2: 900), Half, cancellationToken);
        var peak = mixed.Max(static s => Math.Abs((int)s));
        yield return DemoCheck.True("Szum z głosem 1: oba uśredniane, szczyt nie przekracza 9000", peak <= 9_001, "≤ 9000", $"{peak}");
    }

    private static int Changes(short[] samples)
    {
        var changes = 0;
        for (var index = 1; index < samples.Length; index++)
            if (samples[index] != samples[index - 1]) changes++;
        return changes;
    }

    /// <summary>TED z pamięcią 64 KB bez ROM-u: znaki z RAM-u ($1000), atrybuty $0800, kody $0C00, bitmapa $2000.</summary>
    private sealed class TedRig
    {
        public TedRig(bool pal = true)
        {
            Ted = new Ted7360((address, _) => Ram[address & 0xFFFF], pal);
        }

        public Ted7360 Ted { get; }
        public byte[] Ram { get; } = new byte[0x10000];

        public void W(int register, byte value) => Ted.Write((ushort)(0xFF00 + register), value);

        public byte R(int register) => Ted.Read((ushort)(0xFF00 + register));

        public void Advance(long cycles) => Ted.Advance(cycles);

        public void Frame() => Ted.Advance((long)Ted.TotalLines * Ted7360.CyclesPerLine);

        public uint Pixel(int x, int y) => Ted.Canvas[(Ted7360.BorderTop + y) * Ted7360.CanvasWidth + Ted7360.BorderLeft + x];

        public void Cell(int index, int code, int attr)
        {
            Ram[AttrBase + index] = (byte)attr;
            Ram[CodeBase + index] = (byte)code;
        }

        public void LoadTimers(int t1, int t2, int t3)
        {
            W(0x00, (byte)t1); W(0x01, (byte)(t1 >> 8));
            W(0x02, (byte)t2); W(0x03, (byte)(t2 >> 8));
            W(0x04, (byte)t3); W(0x05, (byte)(t3 >> 8));
        }

        /// <summary>Rejestry ekranu: $FF06/$FF07 (tryb), $FF12 (baza bitmapy, bit 2 = 0 → znaki z RAM-u), $FF13 (znaki $1000), $FF14 (atrybuty $0800, kody $0C00), tło i ramka.</summary>
        public void Setup(byte control1, byte control2, byte bitmapControl, int background, int border)
        {
            FillGlyphs();
            W(0x06, control1);
            W(0x07, control2);
            W(0x12, bitmapControl);
            W(0x13, CharBase >> 8);
            W(0x14, 0x08);
            W(0x15, (byte)background);
            W(0x19, (byte)border);
        }

        public void ApplyVideo(int mode, int luma, int background, int border)
        {
            Array.Clear(Ram, AttrBase, 0x800);
            Array.Clear(Ram, BitmapBase, 8000);
            var shift = luma << 4;
            switch (mode)
            {
                case 0:   // paleta: komórka (wiersz, kolumna) = jasność wiersza, barwa kolumny
                    Setup(0x1B, 0x08, 0x00, background, border);
                    for (var row = 0; row < 25; row++)
                    for (var column = 0; column < 40; column++) Cell(row * 40 + column, 1, ((row & 7) << 4) | (column & 15));
                    return;
                case 1:
                    Setup(0x1B, 0x08, 0x00, background, border);
                    for (var cell = 0; cell < 1000; cell++) Cell(cell, (cell % 8) | ((cell / 7) % 5 == 0 ? 0x80 : 0), shift | (1 + cell % 15));
                    return;
                case 2:
                    Setup(0x5B, 0x08, 0x00, background, border);
                    W(0x16, (byte)(shift | 2)); W(0x17, (byte)(shift | 5)); W(0x18, (byte)(shift | 7));
                    for (var cell = 0; cell < 1000; cell++) Cell(cell, ((cell & 3) << 6) | (cell % 8), shift | (1 + cell % 15));
                    return;
                case 3:
                    Setup(0x1B, 0x18, 0x00, background, border);
                    W(0x16, (byte)(shift | 2)); W(0x17, (byte)(shift | 5));
                    for (var cell = 0; cell < 1000; cell++) Cell(cell, cell % 8, shift | (1 + cell % 15));
                    return;
                default:   // 4 = bitmapa hires, 5 = bitmapa multicolor
                    Setup(0x3B, mode == 4 ? (byte)0x08 : (byte)0x18, 0x08, background, border);
                    W(0x16, (byte)(shift | 2));
                    for (var cell = 0; cell < 1000; cell++)
                    {
                        Cell(cell, shift | ((cell / 40) % 7 + 1), shift | (1 + cell % 15));
                        for (var line = 0; line < 8; line++) Ram[BitmapBase + cell * 8 + line] = (cell + line) % 3 == 0 ? (byte)0x1B : (line & 1) == 0 ? (byte)0xE4 : (byte)0x39;
                    }
                    return;
            }
        }

        private void FillGlyphs()
        {
            for (var code = 0; code < 128; code++)
            for (var line = 0; line < 8; line++)
                Ram[CharBase + code * 8 + line] = (code & 7) switch
                {
                    1 => 0xFF,
                    2 => (line & 1) == 0 ? (byte)0xAA : (byte)0x55,
                    3 => 0xF0,
                    4 => 0x1B,
                    5 => line < 4 ? (byte)0xFF : (byte)0x00,
                    6 => (byte)(0x80 >> line),
                    7 => 0x0F,
                    _ => 0x00,
                };
        }
    }
}
