using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.ChipDemos.Picture.Modes;
using WpfApp4.Emu.Devices.Vic6560;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// VIC-I (6560 NTSC / 6561 PAL) z VIC-20 na prawdziwej klasie <see cref="Vic6560"/>: ekran znakowy 22×23 (albo 22×11 znaków podwójnej wysokości 8×16),
/// tryb multicolor wybierany bitem 3 pamięci kolorów, kolory tła, ramki i pomocniczy z $900E/$900F, trzy głosy prostokątne (bas, alt, sopran),
/// kanał szumu i głośność ($900A–$900E) oraz licznik rastra ($9003/$9004).
/// Model jest uproszczony i demo to mówi: ekran jest rysowany migawkowo na końcu ramki (bez efektów rastrowych i bez ramki w układzie —
/// ramkę dorysowuje demo), szum to rejestr przesuwny taktowany generatorem 32 razy wolniejszym od sopranu, a głosy są średnią próbek
/// (nie analogowym miksem).
/// </summary>
public sealed class Vic6560Demo : ChipDemo
{
    private const int FrameWidth = 232, FrameHeight = 284;
    private static readonly string[] ColorNames =
        ["czarny", "biały", "czerwony", "błękitny", "fioletowy", "zielony", "niebieski", "żółty", "pomarańczowy", "jasnopomarańczowy", "różowy", "jasnobłękitny", "jasnofioletowy", "jasnozielony", "jasnoniebieski", "jasnożółty"];

    private readonly short[] _buffer = new short[2048];
    private Vic20Screen _screen = new();
    private long _version = 1;

    public override string Id => "vic20.vic6560";
    public override string Chip => "VIC 6560/6561";
    public override string Group => "Commodore";
    public override string Title => "VIC-I — ekran znakowy, multicolor, ramka i trzy głosy z szumem";
    public override string Description => "Układ wideo i dźwięku VIC-20: 22 kolumny znaków 8×8 albo 8×16, kolor tła, ramki i pomocniczy z $900E/$900F, multicolor włączany bitem 3 pamięci kolorów, trzy głosy prostokątne i szum ($900A–$900D) z głośnością oraz licznik rastra PAL/NTSC. Ekran i dźwięk liczy prawdziwa klasa Vic6560.";
    public override long ClockHz => (long)Math.Round(_screen.Vic.ClockHz);
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("standard", "Układ", DemoParameterKind.Choice, 0, 0, 1, Choices: [new DemoChoice(0, "6561 (PAL)"), new DemoChoice(1, "6560 (NTSC)")]),
        new("tall", "Znaki podwójnej wysokości 8×16 ($9003 bit 0)", DemoParameterKind.Toggle, 0),
        new("multi", "Multicolor (bit 3 pamięci kolorów)", DemoParameterKind.Toggle, 0),
        new("reverse", "Tryb odwrócony ($900F bit 3 = 0)", DemoParameterKind.Toggle, 0),
        new("screen", "Kolor tła ($900F bity 4–7)", DemoParameterKind.Choice, 1, 0, 15, Choices: ColorNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("border", "Kolor ramki ($900F bity 0–2)", DemoParameterKind.Choice, 3, 0, 7, Choices: ColorNames.Take(8).Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("aux", "Kolor pomocniczy ($900E bity 4–7)", DemoParameterKind.Choice, 2, 0, 15, Choices: ColorNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("volume", "Głośność ($900E bity 0–3)", DemoParameterKind.Number, 8, 0, 15, 1),
        new("bass", "Bas ($900A, 0 = wyłączony)", DemoParameterKind.Number, 0, 0, 127, 1),
        new("alto", "Alt ($900B, 0 = wyłączony)", DemoParameterKind.Number, 0, 0, 127, 1),
        new("soprano", "Sopran ($900C, 0 = wyłączony)", DemoParameterKind.Number, 90, 0, 127, 1),
        new("noise", "Szum ($900D, 0 = wyłączony)", DemoParameterKind.Number, 0, 0, 127, 1),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("text", "Ekran znakowy", "22 kolumny × 23 wiersze znaków 8×8: kolor znaku z pamięci kolorów (bity 0–2), tło i ramka z $900F; odwrócony tryb zamienia znak z tłem.",
            ParameterKeys: ["standard", "screen", "border", "reverse"]),
        new("tall", "Znaki 8×16", "Bit 0 $9003 podwaja wysokość znaku: wierszy jest 11, a kod znaku adresuje 16 bajtów generatora zamiast 8.",
            ParameterKeys: ["tall", "screen", "border"]),
        new("multi", "Multicolor", "Bit 3 pamięci kolorów włącza komórce multicolor: pary bitów to tło, ramka, kolor znaku i kolor pomocniczy; pozostałe komórki zostają zwykłe.",
            ParameterKeys: ["multi", "aux", "screen", "border"]),
        new("voices", "Trzy głosy", "Bas, alt i sopran to prostokąty o dzielnikach 256, 128 i 64 (oktawy), a bit 7 rejestru je włącza; głośność skaluje amplitudę.",
            ParameterKeys: ["bass", "alto", "soprano", "volume"]),
        new("noise", "Szum", "Kanał szumu ma ten sam poziom co głos prostokątny, jest deterministyczny po resecie i milknie przy głośności 0.",
            ParameterKeys: ["noise", "volume"]),
        new("raster", "Raster i porty", "Licznik rastra ($9004 = bity 8–1, $9003 bit 7 = bit 0) liczy linie z cykli CPU, ramka PAL ma 312 linii po 71 cykli, NTSC 261 po 65; piórko i paddle są tylko do odczytu.",
            ParameterKeys: ["standard"]),
    ];

    protected override void OnReset()
    {
        _screen = new Vic20Screen(Values["standard"] == 1 ? Vic6560Standard.Ntsc : Vic6560Standard.Pal);
        Audio = new();
        Apply();
    }

    protected override void OnStep(long cycles)
    {
        var vic = _screen.Vic;
        vic.Advance(cycles);
        int count;
        do
        {
            count = vic.ReadSamples(_buffer);
            for (var index = 0; index < count; index++) EmitSample(_buffer[index]);
        }
        while (count == _buffer.Length);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "standard")
        {
            _screen = new Vic20Screen(value == 1 ? Vic6560Standard.Ntsc : Vic6560Standard.Pal);
            Record("układ", value == 1 ? "6560 (NTSC): 261 linii po 65 cykli" : "6561 (PAL): 312 linii po 71 cykli");
        }

        Apply();
        switch (key)
        {
            case "tall": Record("$9003", value != 0 ? "znaki 8×16, 11 wierszy" : "znaki 8×8, 23 wiersze"); break;
            case "multi": Record("pamięć kolorów", value != 0 ? "bit 3 ustawiony: multicolor" : "bit 3 zgaszony: zwykłe znaki"); break;
            case "screen": Record("$900F", $"tło: {ColorNames[(int)value]}"); break;
            case "border": Record("$900F", $"ramka: {ColorNames[(int)value]}"); break;
            case "aux": Record("$900E", $"kolor pomocniczy: {ColorNames[(int)value]}"); break;
            case "volume": Record("$900E", $"głośność {value:0}"); break;
            case "bass" or "alto" or "soprano" or "noise":
                Record("głos", $"{VoiceName(key)}: {(value == 0 ? "wyłączony" : $"{Frequency(key, value):F1} Hz")}");
                break;
        }
    }

    private void Apply()
    {
        var s = _screen;
        var tall = Values["tall"] != 0;
        s.Program(tall ? 11 : 23, tall, (int)Values["screen"], (int)Values["border"], (int)Values["aux"], Values["reverse"] != 0, (int)Values["volume"]);
        s.FillGlyphs(tall ? 16 : 8);
        var multi = Values["multi"] != 0 ? 8 : 0;
        var cells = tall ? 22 * 11 : 22 * 23;
        for (var cell = 0; cell < cells; cell++) s.SetCell(cell, cell % Vic20Screen.GlyphCount, ((cell / 22 + cell % 22) & 7) | multi);
        foreach (var (key, register) in Voices) s.Vic.Write(register, VoiceRegister(Values[key]));
        s.Vic.RenderFrame();
        _version++;
    }

    private static readonly (string Key, uint Register)[] Voices = [("bass", 0x0A), ("alto", 0x0B), ("soprano", 0x0C), ("noise", 0x0D)];

    private static byte VoiceRegister(double value) => value == 0 ? (byte)0 : (byte)(0x80 | (int)value);

    private static string VoiceName(string key) => key switch { "bass" => "bas", "alto" => "alt", "soprano" => "sopran", _ => "szum" };

    private double Frequency(string key, double value) =>
        _screen.Vic.ClockHz / (key switch { "bass" => 256, "alto" => 128, "soprano" => 64, _ => 32 }) / (256 - (0x80 | (int)value));

    protected override DemoFrame? ReadFrame()
    {
        var vic = _screen.Vic;
        var pixels = new uint[FrameWidth * FrameHeight];
        Array.Fill(pixels, Vic6560.Palette[vic.BorderColor]);
        var (width, height) = (vic.FrameWidth, vic.FrameHeight);
        if (width > 0 && height > 0)
        {
            var (left, top) = ((FrameWidth - width) / 2, (FrameHeight - height) / 2);
            for (var y = 0; y < height; y++) vic.FrameBuffer.Slice(y * width, width).CopyTo(pixels.AsSpan((top + y) * FrameWidth + left, width));
        }

        return new DemoFrame(FrameWidth, FrameHeight, pixels, _version, (4.0 / 3.0) * FrameHeight / FrameWidth, (width, height));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var v = _screen.Vic;
        string Voice(double hz, bool on, string name) => $"{name}: {(on ? $"{hz:F1} Hz" : "wyłączony")}";
        return
        [
            new("$9000", 0x00, v.Read(0x00), $"początek X {v.OriginX}, przeplot {(v.Interlace ? "włączony" : "wyłączony")}"),
            new("$9001", 0x01, v.Read(0x01), $"początek Y {v.OriginY}"),
            new("$9002", 0x02, v.Read(0x02), $"kolumny {v.Columns}, bit 9 adresu ekranu {(v.Read(0x02) >> 7)}"),
            new("$9003", 0x03, v.Read(0x03), $"wiersze {v.Rows}, znak 8×{v.CharHeight}, bit 0 rastra {v.Read(0x03) >> 7}"),
            new("$9004", 0x04, v.Read(0x04), $"raster {v.RasterLine} (bity 8–1)"),
            new("$9005", 0x05, v.Read(0x05), $"ekran ${v.ScreenMatrixBase:X4}, znaki ${v.CharMatrixBase:X4} (adresy VIC)"),
            new("$9006", 0x06, v.Read(0x06), "piórko X"),
            new("$9007", 0x07, v.Read(0x07), "piórko Y"),
            new("$9008", 0x08, v.Read(0x08), "paddle X"),
            new("$9009", 0x09, v.Read(0x09), "paddle Y"),
            new("$900A", 0x0A, v.Read(0x0A), Voice(v.Voice1Frequency, v.Voice1Enabled, "bas")),
            new("$900B", 0x0B, v.Read(0x0B), Voice(v.Voice2Frequency, v.Voice2Enabled, "alt")),
            new("$900C", 0x0C, v.Read(0x0C), Voice(v.Voice3Frequency, v.Voice3Enabled, "sopran")),
            new("$900D", 0x0D, v.Read(0x0D), Voice(v.NoiseFrequency, v.NoiseEnabled, "szum")),
            new("$900E", 0x0E, v.Read(0x0E), $"głośność {v.Volume}, pomocniczy: {ColorNames[v.AuxColor]}"),
            new("$900F", 0x0F, v.Read(0x0F), $"tło: {ColorNames[v.ScreenColor]}, ramka: {ColorNames[v.BorderColor]}, tryb {(v.ReverseMode ? "odwrócony" : "normalny")}"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "text" => TextChecks(),
        "tall" => TallChecks(),
        "multi" => MultiChecks(),
        "voices" => VoiceChecks(cancellationToken),
        "noise" => NoiseChecks(cancellationToken),
        "raster" => RasterChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static string Hex(uint argb) => $"{argb & 0xFFFFFF:X6}";

    private static IEnumerable<DemoCheck> TextChecks()
    {
        var palette = Vic6560.Palette;
        var s = new Vic20Screen();
        s.Program(23, false, screen: 1, border: 3, aux: 2);
        s.FillGlyphs(8);
        s.SetCell(0, 1, 2);   // pełny znak, kolor 2 (czerwony)
        s.SetCell(1, 0, 5);   // pusty znak
        s.SetCell(2, 2, 6);   // szachownica
        s.SetCell(4, 1, 0x07);
        s.Vic.RenderFrame();
        yield return DemoCheck.True("22 kolumny × 23 wiersze znaków 8×8 to 176×184 punkty", s.Vic.FrameWidth == 176 && s.Vic.FrameHeight == 184, "176×184", $"{s.Vic.FrameWidth}×{s.Vic.FrameHeight}");
        yield return DemoCheck.True("Bit zapalony w znaku ma kolor z pamięci kolorów (2 = czerwony)", s.Pixel(0, 0) == palette[2], Hex(palette[2]), Hex(s.Pixel(0, 0)));
        yield return DemoCheck.True("Pusty znak ma kolor tła ($900F bity 4–7 = 1, biały)", s.Pixel(8, 0) == palette[1], Hex(palette[1]), Hex(s.Pixel(8, 0)));
        yield return DemoCheck.True("Szachownica 0xAA: piksel 0 to kolor znaku, piksel 1 to tło", s.Pixel(16, 0) == palette[6] && s.Pixel(17, 0) == palette[1], $"{Hex(palette[6])} / {Hex(palette[1])}", $"{Hex(s.Pixel(16, 0))} / {Hex(s.Pixel(17, 0))}");
        yield return DemoCheck.True("Kolor znaku ma 3 bity: wartość 7 daje żółty (paleta 7)", s.Pixel(32, 0) == palette[7], Hex(palette[7]), Hex(s.Pixel(32, 0)));
        yield return DemoCheck.Equal("Kolor ramki to bity 0–2 $900F (3 = błękitny), tła bity 4–7", "3, 1", $"{s.Vic.BorderColor}, {s.Vic.ScreenColor}");

        s.Vic.Write(0x0F, 0xFF);
        yield return DemoCheck.Equal("$900F = FF: ramka 7 (tylko 3 bity), tło 15 (4 bity)", "7, 15", $"{s.Vic.BorderColor}, {s.Vic.ScreenColor}");
        s.Vic.Write(0x0F, 0x1B);
        yield return DemoCheck.True("$900F = 1B (wartość KERNAL-a): tryb normalny", !s.Vic.ReverseMode, "normalny", "odwrócony");

        s.Program(23, false, screen: 1, border: 3, aux: 2, reverse: true);
        s.Vic.RenderFrame();
        yield return DemoCheck.True("Bit 3 $900F = 0 odwraca tryb: pełny znak ma kolor tła, pusty kolor znaku", s.Pixel(0, 0) == palette[1] && s.Pixel(8, 0) == palette[5], $"{Hex(palette[1])} / {Hex(palette[5])}", $"{Hex(s.Pixel(0, 0))} / {Hex(s.Pixel(8, 0))}");

        s.Program(23, false, screen: 9, border: 3, aux: 2);
        s.Vic.RenderFrame();
        yield return DemoCheck.True("Kolor tła ma 4 bity: 9 to jasnopomarańczowy", s.Pixel(8, 0) == palette[9], Hex(palette[9]), Hex(s.Pixel(8, 0)));

        s.Vic.Write(0x02, 20);
        s.Vic.RenderFrame();
        yield return DemoCheck.Equal("Rejestr $9002 ustawia liczbę kolumn: 20 kolumn = 160 punktów", 160, s.Vic.FrameWidth);

        yield return DemoCheck.True("Paleta ma 16 różnych kolorów: czarny i biały na początku", palette.Distinct().Count() == 16 && palette[0] == 0xFF000000 && palette[1] == 0xFFFFFFFF, "16 różnych", $"{palette.Distinct().Count()}");
    }

    private static IEnumerable<DemoCheck> TallChecks()
    {
        var palette = Vic6560.Palette;
        var s = new Vic20Screen();
        s.Program(11, true, screen: 1, border: 3, aux: 2);
        s.FillGlyphs(16);
        s.SetCell(0, 5, 2);
        s.SetCell(22, 5, 2);
        s.Vic.RenderFrame();
        yield return DemoCheck.True("Bit 0 $9003 = 1 i 11 wierszy to znaki 8×16 i 176×176 punktów", s.Vic.DoubleHeightChars && s.Vic.CharHeight == 16 && s.Vic.Rows == 11 && s.Vic.FrameHeight == 176, "8×16, 11 wierszy, 176", $"8×{s.Vic.CharHeight}, {s.Vic.Rows} wierszy, {s.Vic.FrameHeight}");
        yield return DemoCheck.True("Górna połowa znaku (linia 0 i 7) ma kolor znaku", s.Pixel(0, 0) == palette[2] && s.Pixel(0, 7) == palette[2], Hex(palette[2]), $"{Hex(s.Pixel(0, 0))} / {Hex(s.Pixel(0, 7))}");
        yield return DemoCheck.True("Dolna połowa tego samego znaku (linia 8 i 15) ma kolor tła", s.Pixel(0, 8) == palette[1] && s.Pixel(0, 15) == palette[1], Hex(palette[1]), $"{Hex(s.Pixel(0, 8))} / {Hex(s.Pixel(0, 15))}");
        yield return DemoCheck.True("Następny wiersz znaków zaczyna się w linii 16", s.Pixel(0, 16) == palette[2], Hex(palette[2]), Hex(s.Pixel(0, 16)));

        // Znak o kodzie 1: w trybie 8×16 jego dane leżą 16 bajtów od początku generatora, w 8×8 — 8 bajtów.
        s.Memory[Vic20Screen.CharBase + 16] = 0xFF;
        s.Memory[Vic20Screen.CharBase + 8] = 0x00;
        s.SetCell(0, 1, 2);
        s.Vic.RenderFrame();
        var tall = s.Pixel(0, 0);
        s.Program(23, false, screen: 1, border: 3, aux: 2);
        s.Vic.RenderFrame();
        var small = s.Pixel(0, 0);
        yield return DemoCheck.True("Kod 1 czyta bajt $3010 w trybie 8×16, a $3008 w 8×8", tall == palette[2] && small == palette[1], $"{Hex(palette[2])} / {Hex(palette[1])}", $"{Hex(tall)} / {Hex(small)}");
        yield return DemoCheck.Equal("23 wiersze znaków 8×8 to 184 linie", 184, s.Vic.FrameHeight);
    }

    private static IEnumerable<DemoCheck> MultiChecks()
    {
        var palette = Vic6560.Palette;
        var s = new Vic20Screen();
        s.Program(23, false, screen: 1, border: 3, aux: 13);
        s.FillGlyphs(8);
        s.SetCell(0, 4, 0x0A);   // 0x1B = 00 01 10 11, kolor znaku 2, multicolor
        s.SetCell(1, 4, 0x02);   // ten sam znak bez multicolor
        s.Vic.RenderFrame();
        yield return DemoCheck.True("Pary 00 i 01: tło (biały) i kolor ramki (błękitny), po dwa punkty", s.Pixel(0, 0) == palette[1] && s.Pixel(1, 0) == palette[1] && s.Pixel(2, 0) == palette[3] && s.Pixel(3, 0) == palette[3], $"{Hex(palette[1])} ×2, {Hex(palette[3])} ×2", $"{Hex(s.Pixel(0, 0))} {Hex(s.Pixel(1, 0))} {Hex(s.Pixel(2, 0))} {Hex(s.Pixel(3, 0))}");
        yield return DemoCheck.True("Pary 10 i 11: kolor znaku (2, czerwony) i pomocniczy (13, jasnozielony)", s.Pixel(4, 0) == palette[2] && s.Pixel(5, 0) == palette[2] && s.Pixel(6, 0) == palette[13] && s.Pixel(7, 0) == palette[13], $"{Hex(palette[2])} ×2, {Hex(palette[13])} ×2", $"{Hex(s.Pixel(4, 0))} {Hex(s.Pixel(5, 0))} {Hex(s.Pixel(6, 0))} {Hex(s.Pixel(7, 0))}");
        yield return DemoCheck.True("Ten sam znak bez bitu 3 koloru to zwykłe 8 punktów: piksel 3 to kolor znaku, piksel 2 to tło", s.Pixel(8 + 3, 0) == palette[2] && s.Pixel(8 + 2, 0) == palette[1], $"{Hex(palette[2])} / {Hex(palette[1])}", $"{Hex(s.Pixel(11, 0))} / {Hex(s.Pixel(10, 0))}");
        yield return DemoCheck.True("Multicolor jest wybierany osobno dla każdej komórki: sąsiednie komórki mają różny tryb", s.Pixel(3, 0) != s.Pixel(11, 0), "różne", "takie same");

        s.Vic.Write(0x0F, (byte)((1 << 4) | 8 | 5));
        s.Vic.Write(0x0E, 0xF0);
        s.Vic.RenderFrame();
        yield return DemoCheck.True("Zmiana ramki na 5 zmienia parę 01, a pomocniczego na 15 parę 11", s.Pixel(2, 0) == palette[5] && s.Pixel(6, 0) == palette[15], $"{Hex(palette[5])} / {Hex(palette[15])}", $"{Hex(s.Pixel(2, 0))} / {Hex(s.Pixel(6, 0))}");
        yield return DemoCheck.Equal("Kolor pomocniczy ma 4 bity ($900E bity 4–7): F = 15", 15, s.Vic.AuxColor);
        yield return DemoCheck.True("Obszar multicolor ma tę samą szerokość: 176 punktów", s.Vic.FrameWidth == 176, "176", $"{s.Vic.FrameWidth}");
    }

    private static short[] Render(Vic20Screen screen, long cycles, CancellationToken cancellationToken)
    {
        var samples = new List<short>();
        var buffer = new short[4096];
        while (cycles > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(cycles, 16_384);
            screen.Vic.Advance(slice);
            cycles -= slice;
            int count;
            do
            {
                count = screen.Vic.ReadSamples(buffer);
                for (var index = 0; index < count; index++) samples.Add(buffer[index]);
            }
            while (count == buffer.Length);
        }
        return [.. samples];
    }

    private static Vic20Screen Tone(byte bass, byte alto, byte soprano, byte noise, int volume)
    {
        var s = new Vic20Screen();
        s.Program(23, false, 1, 3, 2, volume: volume);
        s.Vic.Write(0x0A, bass);
        s.Vic.Write(0x0B, alto);
        s.Vic.Write(0x0C, soprano);
        s.Vic.Write(0x0D, noise);
        return s;
    }

    private static IEnumerable<DemoCheck> VoiceChecks(CancellationToken cancellationToken)
    {
        const long Second = 1_108_404;
        double Hz(byte bass, byte alto, byte soprano) => AudioAnalysis.ZeroCrossingFrequency(Render(Tone(bass, alto, soprano, 0, 15), Second, cancellationToken), 44_100);

        var clock = Vic6560.PalClockHz;
        var bass = Hz(0xF0, 0, 0);
        var alto = Hz(0, 0xF0, 0);
        var soprano = Hz(0, 0, 0xF0);
        yield return DemoCheck.WithinPercent("Bas $F0: takt / 256 / (256 − 240) ≈ 270,6 Hz", clock / 256 / 16, bass, 2, "Hz");
        yield return DemoCheck.WithinPercent("Alt $F0 brzmi oktawę wyżej (dzielnik 128)", clock / 128 / 16, alto, 2, "Hz");
        yield return DemoCheck.WithinPercent("Sopran $F0 brzmi dwie oktawy wyżej (dzielnik 64)", clock / 64 / 16, soprano, 2, "Hz");
        yield return DemoCheck.WithinPercent("Stosunek sopranu do basu to 4", 4, soprano / bass, 3, "×");

        var off = Render(Tone(0x70, 0x70, 0x70, 0x70, 15), Second / 4, cancellationToken);
        yield return DemoCheck.True("Bez bitu 7 w rejestrach głosy milczą mimo ustawionej częstotliwości", AudioAnalysis.Rms(off) < 0.01, "RMS < 0,01", $"RMS {AudioAnalysis.Rms(off):F4}");

        var loud = AudioAnalysis.Rms(Render(Tone(0xF0, 0, 0, 0, 15), Second / 2, cancellationToken));
        var quiet = AudioAnalysis.Rms(Render(Tone(0xF0, 0, 0, 0, 5), Second / 2, cancellationToken));
        var mute = AudioAnalysis.Rms(Render(Tone(0xF0, 0, 0, 0, 0), Second / 4, cancellationToken));
        yield return DemoCheck.WithinPercent("Głośność 15 kontra 5: amplituda rośnie liniowo (3×)", 3, loud / quiet, 2, "×");
        yield return DemoCheck.True("Głośność 0 wycisza wszystkie głosy", mute < 0.01, "RMS < 0,01", $"RMS {mute:F4}");

        var mixed = Render(Tone(0xF0, 0xF0, 0, 0, 15), Second / 2, cancellationToken);
        var peak = mixed.Max(static sample => Math.Abs((int)sample));
        yield return DemoCheck.True("Dwa głosy naraz są uśredniane, nie sumowane: szczyt nie przekracza jednego głosu", peak <= 12_001, "≤ 12 000", $"{peak}");
    }

    private static IEnumerable<DemoCheck> NoiseChecks(CancellationToken cancellationToken)
    {
        const long Quarter = 1_108_404 / 4;
        var noise = Render(Tone(0, 0, 0, 0xF0, 15), Quarter, cancellationToken);
        var tone = Render(Tone(0xF0, 0, 0, 0, 15), Quarter, cancellationToken);
        yield return DemoCheck.WithinPercent("Szum ma ten sam poziom co głos prostokątny (±1 razy głośność)", AudioAnalysis.Rms(tone), AudioAnalysis.Rms(noise), 5, "RMS");
        var changes = 0;
        for (var index = 1; index < noise.Length; index++)
            if (noise[index] != noise[index - 1]) changes++;
        yield return DemoCheck.True("Szum zmienia znak nieregularnie: przejść jest dużo, a nie jedno na okres tonu", changes > 100, "> 100 zmian", $"{changes}");

        var again = Render(Tone(0, 0, 0, 0xF0, 15), Quarter, cancellationToken);
        yield return DemoCheck.True("Po resecie rejestr szumu startuje od 0xFFFF: dwa układy dają ten sam przebieg", noise.AsSpan().SequenceEqual(again), "identyczny", "różny");

        var mute = Render(Tone(0, 0, 0, 0xF0, 0), Quarter / 2, cancellationToken);
        yield return DemoCheck.True("Głośność 0 wycisza szum", AudioAnalysis.Rms(mute) < 0.01, "RMS < 0,01", $"RMS {AudioAnalysis.Rms(mute):F4}");

        var off = Render(Tone(0, 0, 0, 0x70, 15), Quarter / 2, cancellationToken);
        yield return DemoCheck.True("Bez bitu 7 $900D szum milczy", AudioAnalysis.Rms(off) < 0.01, "RMS < 0,01", $"RMS {AudioAnalysis.Rms(off):F4}");

        var slow = Render(Tone(0, 0, 0, 0xC0, 15), Quarter, cancellationToken);
        var slowChanges = 0;
        for (var index = 1; index < slow.Length; index++)
            if (slow[index] != slow[index - 1]) slowChanges++;
        yield return DemoCheck.True("Niższy rejestr szumu (C0 zamiast F0) przesuwa rejestr rzadziej, więc zmian jest mniej", slowChanges < changes, $"< {changes}", $"{slowChanges}");
    }

    private static IEnumerable<DemoCheck> RasterChecks()
    {
        var pal = new Vic20Screen(Vic6560Standard.Pal);
        pal.Vic.Advance(71 * 7);
        yield return DemoCheck.True("PAL, 7 linii po 71 cykli: raster 7, $9004 = 3, bit 7 $9003 = 1 (bit 0 rastra)", pal.Vic.RasterLine == 7 && pal.Vic.Read(0x04) == 3 && (pal.Vic.Read(0x03) & 0x80) != 0, "7, 3, 1", $"{pal.Vic.RasterLine}, {pal.Vic.Read(0x04)}, {pal.Vic.Read(0x03) >> 7}");
        pal.Vic.Write(0x04, 0xFF);
        yield return DemoCheck.Equal("Zapis do $9004 jest ignorowany (raster tylko do odczytu)", (byte)3, pal.Vic.Read(0x04));

        pal.Vic.Advance(71 * (312 - 7) - 1);
        yield return DemoCheck.Equal("Tuż przed końcem ramki PAL raster to 311", 311, pal.Vic.RasterLine);
        pal.Vic.Advance(1);
        yield return DemoCheck.Equal("Po 312 liniach raster wraca do 0", 0, pal.Vic.RasterLine);
        yield return DemoCheck.WithinPercent("Ramka PAL: takt / (312 × 71) ≈ 50 Hz", 50, Vic6560.PalClockHz / (312 * 71), 0.5, "Hz");

        var ntsc = new Vic20Screen(Vic6560Standard.Ntsc);
        ntsc.Vic.Advance(65 * 261 - 1);
        yield return DemoCheck.Equal("NTSC: ramka ma 261 linii po 65 cykli, ostatnia linia to 260", 260, ntsc.Vic.RasterLine);
        yield return DemoCheck.WithinPercent("Ramka NTSC ≈ 60 Hz", 60, Vic6560.NtscClockHz / (261 * 65), 1, "Hz");
        yield return DemoCheck.True("Nazwa układu: 6561 dla PAL, 6560 dla NTSC", pal.Vic.Name == "VIC 6561" && ntsc.Vic.Name == "VIC 6560", "6561 / 6560", $"{pal.Vic.Name} / {ntsc.Vic.Name}");

        pal.Vic.PaddleX = 0x55;
        pal.Vic.LightPenY = 0x33;
        pal.Vic.Write(0x08, 0xAA);
        yield return DemoCheck.True("Paddle i piórko czytane z $9006–$9009; zapis CPU nic nie zmienia", pal.Vic.Read(0x08) == 0x55 && pal.Vic.Read(0x07) == 0x33, "55 / 33", $"{pal.Vic.Read(0x08):X2} / {pal.Vic.Read(0x07):X2}");

        var done = new Vic20Screen(Vic6560Standard.Pal);
        done.Program(23, false, 1, 3, 2);
        done.FillGlyphs(8);
        done.SetCell(0, 1, 2);
        done.Vic.Advance(71 * 312);
        yield return DemoCheck.True("Ramka ekranu jest rysowana sama na końcu ramki rastra (bez wołania RenderFrame)", done.Vic.FrameWidth == 176 && done.Pixel(0, 0) == Vic6560.Palette[2], "176 punktów, kolor 2", $"{done.Vic.FrameWidth}");
    }
}
