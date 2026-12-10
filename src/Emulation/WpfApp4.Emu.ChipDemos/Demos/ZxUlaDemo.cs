using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.ChipDemos.Analysis;
using WpfApp4.Emu.ChipDemos.Picture.Modes;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// ULA ZX Spectrum 48K na prawdziwej klasie <see cref="ZxUla"/>: ekran 256×192 z atrybutami 8×8 (INK, PAPER, BRIGHT, FLASH co 16 ramek) w znanym
/// przeplocie adresów bitmapy, ramka 352×296 z kolorem ramki, port 0xFE (zapis: ramka bity 0–2, MIC bit 3, głośniczek bit 4; odczyt: matryca klawiatury 8×5
/// wybierana liniami A8–A15 i EAR w bicie 6), przerwanie 50 Hz trwające 32 takty ramki oraz beeper z bitu 4.
/// Model jest uproszczony i demo to mówi: ekran jest rysowany w całości na końcu ramki (bez wyścigu z promieniem i kontencji pamięci),
/// MIC nie jest mieszany z dźwiękiem, a opóźnienie portu przy ostatnich liniach nie jest liczone.
/// </summary>
public sealed class ZxUlaDemo : ChipDemo
{
    private const long Cpu = 3_500_000;
    private const double Amplitude = 0.3;
    private static readonly string[] ColorNames = ["czarny", "niebieski", "czerwony", "fioletowy", "zielony", "błękitny", "żółty", "biały"];
    private static readonly string[] PatternNames = ["komórki INK/PAPER", "przekątna i ramka (przeplot adresów)", "szachownica atrybutów"];

    private Rig _rig = new();
    private SampleClock _clock = new(Cpu);
    private long _version = 1;

    public override string Id => "zx.ula";
    public override string Chip => "ULA";
    public override string Group => "Sinclair";
    public override string Title => "ULA — ekran z atrybutami, ramka, FLASH, port FE i beeper";
    public override string Description => "Układ ZX Spectrum: bitmapa 256×192 w przeplocie adresów i atrybuty 8×8 (INK, PAPER, BRIGHT, FLASH co 16 ramek), kolor ramki, port 0xFE z klawiaturą i EAR, przerwanie 50 Hz i głośniczek z bitu 4. Ramkę renderuje prawdziwa klasa ULA.";
    public override long ClockHz => Cpu;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Audio | DemoCapabilities.Waveform | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("border", "Kolor ramki (port FE bity 0–2)", DemoParameterKind.Choice, 1, 0, 7, Choices: ColorNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("pattern", "Wzór w pamięci", DemoParameterKind.Choice, 0, 0, 2, Choices: PatternNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("bright", "BRIGHT w atrybutach", DemoParameterKind.Toggle, 0),
        new("flash", "FLASH w atrybutach", DemoParameterKind.Toggle, 0),
        new("frames", "Ramki do przesunięcia", DemoParameterKind.Number, 16, 1, 100, 1, "ramek"),
        new("run", "Przesuń ramki", DemoParameterKind.Action, 0),
        new("beephz", "Beeper (0 = wyłączony)", DemoParameterKind.Number, 440, 0, 4000, 1, "Hz"),
        new("ear", "Wejście EAR (port FE bit 6)", DemoParameterKind.Toggle, 0),
        new("keyrow", "Półrzędy klawiatury (A8–A15)", DemoParameterKind.Number, 1, 0, 7),
        new("keycol", "Kolumna klawiatury", DemoParameterKind.Number, 0, 0, 4),
        new("key", "Klawisz naciśnięty", DemoParameterKind.Toggle, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("screen", "Ekran i ramka", "Piksel zapalony bitem bitmapy ma kolor INK, zgaszony PAPER; BRIGHT jaśnieje oba; wiersze leżą w przeplocie adresów; atrybut dotyczy komórki 8×8; ramka ma kolor z portu FE.",
            ParameterKeys: ["pattern", "border", "bright", "flash"]),
        new("flash", "FLASH", "Bit 7 atrybutu zamienia INK z PAPER co 16 ramek; zwykłe komórki się nie zmieniają.",
            ParameterKeys: ["pattern", "flash", "frames", "run"]),
        new("interrupt", "Przerwanie i ramka", "Przerwanie trwa 32 pierwsze takty ramki, ramka kończy się po 69 888 taktach (48K); okres jest parametrem konstruktora, a bit 6 portu Timex FF wyłącza przerwanie.",
            ParameterKeys: ["frames", "run"]),
        new("port", "Port 0xFE", "Zapis: ramka, MIC i głośniczek; odczyt: bity 5 i 7 = 1, EAR w bicie 6, klawisze aktywne zerem, kilka półrzędów naraz łączy się iloczynem.",
            ParameterKeys: ["border", "ear", "keyrow", "keycol", "key"]),
        new("beeper", "Beeper", "Bit 4 portu FE przełączany z częstotliwością 440 Hz daje taki ton; wyłączony i sam MIC dają ciszę.",
            ParameterKeys: ["beephz"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _clock = new SampleClock(Cpu);
        Audio = new();
        Apply();
    }

    protected override void OnStep(long cycles)
    {
        var rig = _rig;
        var before = rig.Frames;
        ChipAudio.Render(rig, _clock, cycles, () => rig.Beeping ? (rig.Ula.SpeakerOutput ? Amplitude : -Amplitude) : 0, EmitSample, average: true);
        if (rig.Frames != before) _version++;
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var u = _rig.Ula;
        switch (key)
        {
            case "border" or "pattern" or "bright" or "flash":
                Apply();
                if (key == "border") Record("FE", $"ramka: {ColorNames[(int)value]}");
                break;
            case "beephz":
                _rig.SetBeep(value, u.BorderColor);
                Record("głośniczek", value == 0 ? "wyłączony" : $"{value:0} Hz");
                break;
            case "ear":
                u.EarLevel = value != 0;
                Record("FE", $"EAR = {(value != 0 ? 1 : 0)}");
                break;
            case "key":
                u.SetKey((int)Values["keyrow"], (int)Values["keycol"], value != 0);
                Record("klawiatura", $"półrząd {(int)Values["keyrow"]}, kolumna {(int)Values["keycol"]}: {(value != 0 ? "wciśnięty" : "puszczony")}");
                break;
            case "run" when value != 0:
                var frames = (int)Values["frames"];
                for (var i = 0; i < frames; i++) OnStep(69_888);
                Record("czas", $"przesunięto o {frames} ramek");
                break;
        }
    }

    private void Apply()
    {
        var rig = _rig;
        Fill(rig.Vram, (int)Values["pattern"], Values["bright"] != 0, Values["flash"] != 0);
        rig.Ula.WritePort((byte)(int)Values["border"]);
        rig.SetBeep(Values["beephz"], (int)Values["border"]);
        rig.Ula.RenderFrame(rig.Vram, rig.Frame);
        _version++;
    }

    private static void Fill(byte[] vram, int pattern, bool bright, bool flash)
    {
        Array.Clear(vram);
        for (var row = 0; row < 24; row++)
        for (var column = 0; column < 32; column++)
        {
            var ink = pattern == 2 ? ((row + column) & 1) == 0 ? 2 : 4 : pattern == 1 ? 7 : column & 7;
            var paper = pattern == 2 ? ((row + column) & 1) == 0 ? 5 : 1 : pattern == 1 ? 0 : row & 7;
            vram[ZxScreen.AttributeOffset(row, column)] = ZxScreen.Attribute(ink, paper, bright, flash);
        }

        for (var y = 0; y < 192; y++)
        {
            if (pattern == 0)
            {
                for (var column = 0; column < 32; column++) vram[ZxScreen.BitmapOffset(y, column)] = (y & 1) == 0 ? (byte)0xAA : (byte)0x55;
            }
            else if (pattern == 2)
            {
                for (var column = 0; column < 32; column++) vram[ZxScreen.BitmapOffset(y, column)] = 0xF0;
            }
            else
            {
                ZxScreen.SetPixel(vram, y, y);
                ZxScreen.SetPixel(vram, 0, y);
                ZxScreen.SetPixel(vram, 255, y);
                for (var x = 0; x < 256 && (y == 0 || y == 191); x++) ZxScreen.SetPixel(vram, x, y);
            }
        }
    }

    protected override DemoFrame? ReadFrame() =>
        new(ZxUla.FrameWidth, ZxUla.FrameHeight, (uint[])_rig.Frame.Clone(), _version, (4.0 / 3.0) * ZxUla.FrameHeight / ZxUla.FrameWidth, (ZxUla.ActiveWidth, ZxUla.ActiveHeight));

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var u = _rig.Ula;
        var state = u.CaptureState();
        var row = (int)Values["keyrow"];
        var read = u.ReadPort((ushort)((~(1 << row) & 0xFF) << 8 | 0xFE));
        return
        [
            new("FE (zapis)", 0xFE, (byte)(u.BorderColor | (u.MicOutput ? 0x08 : 0) | (u.SpeakerOutput ? 0x10 : 0)), $"ramka {ColorNames[u.BorderColor]}, MIC {(u.MicOutput ? 1 : 0)}, głośniczek {(u.SpeakerOutput ? 1 : 0)}"),
            new("FE (odczyt)", 0xFE, read, $"półrząd {row}: klawisze aktywne zerem, EAR bit 6"),
            new("INT", 0x00, (byte)(u.InterruptActive ? 1 : 0), u.InterruptActive ? "aktywne (pierwsze 32 takty ramki)" : "nieaktywne"),
            new("RAMKA", 0x00, (byte)state.FrameCounter, $"{state.FrameCounter}, takt {state.FrameTStates}"),
            new("FLASH", 0x00, (byte)((state.FrameCounter & 16) != 0 ? 1 : 0), (state.FrameCounter & 16) != 0 ? "INK i PAPER zamienione" : "normalnie"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "screen" => ScreenChecks(),
        "flash" => FlashChecks(),
        "interrupt" => InterruptChecks(),
        "port" => PortChecks(),
        "beeper" => BeeperChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static uint At(uint[] frame, int x, int y) => frame[(ZxUla.ActiveTop + y) * ZxUla.FrameWidth + ZxUla.ActiveLeft + x];

    private static IEnumerable<DemoCheck> ScreenChecks()
    {
        var rig = new Rig();
        rig.Vram[ZxScreen.BitmapOffset(0, 0)] = 0x80;
        rig.Vram[ZxScreen.AttributeOffset(0, 0)] = ZxScreen.Attribute(1, 2, bright: false, flash: false);
        rig.Draw();
        yield return DemoCheck.True("Bit 1 bitmapy to INK (niebieski), bit 0 to PAPER (czerwony)", At(rig.Frame, 0, 0) == ZxUla.PaletteBgra[1] && At(rig.Frame, 1, 0) == ZxUla.PaletteBgra[2], "0000D7 / D70000", $"{At(rig.Frame, 0, 0):X8} / {At(rig.Frame, 1, 0):X8}");

        rig.Vram[ZxScreen.AttributeOffset(0, 0)] = ZxScreen.Attribute(1, 2, bright: true, flash: false);
        rig.Draw();
        yield return DemoCheck.True("BRIGHT jaśnieje INK i PAPER naraz (0000FF / FF0000)", At(rig.Frame, 0, 0) == ZxUla.PaletteBgra[9] && At(rig.Frame, 1, 0) == ZxUla.PaletteBgra[10], "0000FF / FF0000", $"{At(rig.Frame, 0, 0):X8} / {At(rig.Frame, 1, 0):X8}");

        rig.Vram[ZxScreen.AttributeOffset(0, 0)] = ZxScreen.Attribute(0, 7, bright: true, flash: false);
        rig.Draw();
        yield return DemoCheck.True("Jasna czerń to nadal czerń, jasny biały to FFFFFF", At(rig.Frame, 0, 0) == 0xFF000000 && At(rig.Frame, 1, 0) == 0xFFFFFFFF, "000000 / FFFFFF", $"{At(rig.Frame, 0, 0):X8} / {At(rig.Frame, 1, 0):X8}");

        var layout = new Rig();
        int[] lines = [1, 8, 64, 191];
        int[] offsets = [0x0100, 0x0020, 0x0800, 0x17E0];
        for (var i = 0; i < lines.Length; i++)
        {
            layout.Vram[offsets[i]] = 0x80;
            layout.Vram[ZxScreen.AttributeOffset(lines[i] >> 3, 0)] = ZxScreen.Attribute(7, 0, bright: false, flash: false);
        }

        layout.Draw();
        var lit = Enumerable.Range(0, 192).Where(y => At(layout.Frame, 0, y) == ZxUla.PaletteBgra[7]).ToArray();
        yield return DemoCheck.Equal("Przeplot adresów: bajty 0100, 0020, 0800, 17E0 to linie 1, 8, 64, 191", "1 8 64 191", string.Join(' ', lit));

        var attr = new Rig();
        attr.Vram[ZxScreen.BitmapOffset(191, 31)] = 0x01;
        attr.Vram[0x1AFF] = ZxScreen.Attribute(6, 0, bright: false, flash: false);
        attr.Draw();
        yield return DemoCheck.Equal("Atrybut 0x1AFF to komórka w wierszu 23, kolumnie 31: ostatni piksel ekranu jest żółty", ZxUla.PaletteBgra[6], At(attr.Frame, 255, 191));

        var border = new Rig();
        border.Ula.WritePort(0x05);
        border.Draw();
        yield return DemoCheck.True("Ramka ma kolor z bitów 0–2 portu FE (5 = błękitny) po wszystkich czterech stronach", border.Frame[0] == ZxUla.PaletteBgra[5] && border.Frame[ZxUla.FrameWidth * ZxUla.FrameHeight - 1] == ZxUla.PaletteBgra[5] && border.Frame[(ZxUla.ActiveTop + 10) * ZxUla.FrameWidth] == ZxUla.PaletteBgra[5] && border.Frame[(ZxUla.ActiveTop + 10) * ZxUla.FrameWidth + ZxUla.FrameWidth - 1] == ZxUla.PaletteBgra[5], "00D7D7 w czterech rogach", $"{border.Frame[0]:X8}");

        yield return DemoCheck.True("Ramka to 352×296, a pole obrazu 256×192 zaczyna się w (48, 52)", ZxUla.FrameWidth == 352 && ZxUla.FrameHeight == 296 && ZxUla.ActiveLeft == 48 && ZxUla.ActiveTop == 52, "352×296, (48, 52)", $"{ZxUla.FrameWidth}×{ZxUla.FrameHeight}");

        var thrown = false;
        try { new ZxUla().RenderFrame(new byte[100], new uint[ZxUla.FrameWidth * ZxUla.FrameHeight]); }
        catch (ArgumentException) { thrown = true; }
        yield return DemoCheck.True("Pamięć ekranu krótsza niż 6912 bajtów jest odrzucana", thrown, "ArgumentException", "brak wyjątku");
    }

    private static IEnumerable<DemoCheck> FlashChecks()
    {
        var rig = new Rig();
        rig.Vram[ZxScreen.BitmapOffset(0, 0)] = 0x80;
        rig.Vram[ZxScreen.AttributeOffset(0, 0)] = ZxScreen.Attribute(2, 5, bright: false, flash: true);
        rig.Vram[ZxScreen.BitmapOffset(0, 1)] = 0x80;
        rig.Vram[ZxScreen.AttributeOffset(0, 1)] = ZxScreen.Attribute(2, 5, bright: false, flash: false);
        var ink = ZxUla.PaletteBgra[2];
        var paper = ZxUla.PaletteBgra[5];
        var states = new List<bool>();
        var steady = true;
        for (var frame = 1; frame <= 33; frame++)
        {
            rig.Ula.Advance(69_888, rig.Vram, rig.Frame, out _);
            var flashing = At(rig.Frame, 0, 0);
            states.Add(flashing == paper);
            steady &= At(rig.Frame, 8, 0) == ink;
        }

        yield return DemoCheck.True("Przez ramki 1–15 komórka z FLASH jest normalna (INK czerwony)", states.Take(15).All(static inverted => !inverted), "15 ramek normalnych", $"{states.Take(15).Count(static i => !i)} z 15");
        yield return DemoCheck.True("Od ramki 16 do 31 INK i PAPER są zamienione (16 ramek)", states.Skip(15).Take(16).All(static inverted => inverted), "16 ramek odwróconych", $"{states.Skip(15).Take(16).Count(static i => i)} z 16");
        yield return DemoCheck.True("Od ramki 32 znów normalnie: okres migania to 32 ramki", !states[31] && !states[32], "normalnie", states[31] ? "odwrócone" : "normalnie");
        yield return DemoCheck.True("Komórka bez FLASH nie zmienia się przez całe 33 ramki", steady, "INK stały", "zmiana");
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        var ula = new ZxUla();
        var vram = new byte[ZxScreen.Size];
        var frame = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
        ula.Advance(1, vram, frame, out _);
        yield return DemoCheck.True("Tuż po starcie ramki przerwanie jest aktywne", ula.InterruptActive, "aktywne", "nieaktywne");
        ula.Advance(30, vram, frame, out _);
        yield return DemoCheck.True("Po 31 taktach nadal aktywne", ula.InterruptActive, "aktywne", "nieaktywne");
        ula.Advance(1, vram, frame, out _);
        yield return DemoCheck.True("Po 32 taktach przerwanie gaśnie (trwa dokładnie 32 takty)", !ula.InterruptActive, "nieaktywne", "aktywne");

        ula.Advance(69_888 - 33, vram, frame, out var early);
        yield return DemoCheck.True("Ramka 48K nie kończy się przed 69 888 taktami", !early, "nie ukończona", "ukończona");
        ula.Advance(1, vram, frame, out var done);
        yield return DemoCheck.True("Ramka kończy się po 69 888 taktach i przerwanie wraca", done && ula.InterruptActive, "ukończona, INT aktywne", $"ukończona {done}, INT {ula.InterruptActive}");

        var longer = new ZxUla(70_908);
        longer.Advance(69_888, vram, frame, out var shortOne);
        longer.Advance(1_020, vram, frame, out var longOne);
        yield return DemoCheck.True("Okres ramki jest parametrem konstruktora (128K: 70 908 taktów)", !shortOne && longOne, "70 908", $"po 69 888: {shortOne}");

        var timex = new ZxUla { TimexDec = 0x40 };
        timex.Advance(1, vram, frame, out _);
        yield return DemoCheck.True("Bit 6 portu Timex FF wyłącza przerwanie ramki (Fuse scld.c)", !timex.InterruptActive, "nieaktywne", "aktywne");

        var thrown = false;
        try { _ = new ZxUla(ZxUla.InterruptTStates); }
        catch (ArgumentOutOfRangeException) { thrown = true; }
        yield return DemoCheck.True("Okres ramki nie może być krótszy niż czas przerwania", thrown, "ArgumentOutOfRangeException", "brak wyjątku");
    }

    private static IEnumerable<DemoCheck> PortChecks()
    {
        var ula = new ZxUla();
        ula.WritePort(0xFF);
        yield return DemoCheck.True("Zapis FF: ramka 7, MIC 1, głośniczek 1 (bity 5–7 ignorowane)", ula.BorderColor == 7 && ula.MicOutput && ula.SpeakerOutput, "7, 1, 1", $"{ula.BorderColor}, {ula.MicOutput}, {ula.SpeakerOutput}");
        ula.WritePort(0x00);
        yield return DemoCheck.True("Zapis 00 gasi MIC i głośniczek", !ula.MicOutput && !ula.SpeakerOutput && ula.BorderColor == 0, "0, 0, 0", $"{ula.BorderColor}, {ula.MicOutput}, {ula.SpeakerOutput}");

        yield return DemoCheck.Equal("Odczyt bez klawiszy i EAR: BF (bity 5 i 7 = 1, kolumny = 1)", (byte)0xBF, ula.ReadPort(0xFEFE));
        ula.EarLevel = true;
        yield return DemoCheck.Equal("EAR = 1 ustawia bit 6: FF", (byte)0xFF, ula.ReadPort(0xFEFE));
        ula.EarLevel = false;

        ula.SetKey(1, 0, true);
        yield return DemoCheck.Equal("Klawisz A (półrząd 1, kolumna 0) przy A9 = 0 zeruje bit 0: BE", (byte)0xBE, ula.ReadPort(0xFDFE));
        yield return DemoCheck.Equal("Ten sam klawisz nie widać przy innym półrzędzie (FE): BF", (byte)0xBF, ula.ReadPort(0xFEFE));

        ula.SetKey(0, 1, true);
        yield return DemoCheck.Equal("Dwa półrzędy naraz (A8 = A9 = 0) łączą klawisze iloczynem: BC", (byte)0xBC, ula.ReadPort(0xFCFE));
        yield return DemoCheck.Equal("Wszystkie linie A8–A15 w stanie wysokim nie wybierają żadnego półrzędu: BF", (byte)0xBF, ula.ReadPort(0xFFFE));

        ula.ClearKeys();
        yield return DemoCheck.Equal("ClearKeys puszcza wszystkie klawisze", (byte)0xBF, ula.ReadPort(0xFCFE));

        var thrown = false;
        try { ula.SetKey(8, 0, true); }
        catch (ArgumentOutOfRangeException) { thrown = true; }
        yield return DemoCheck.True("Półrząd 8 nie istnieje: SetKey rzuca wyjątek", thrown, "ArgumentOutOfRangeException", "brak wyjątku");
    }

    private static IEnumerable<DemoCheck> BeeperChecks(CancellationToken cancellationToken)
    {
        var tone = RenderBeep(440, 0x10, cancellationToken);
        yield return DemoCheck.WithinPercent("Beeper 440 Hz (bit 4 portu FE)", 440, AudioAnalysis.ZeroCrossingFrequency(tone, 44_100), 1, "Hz");

        var high = RenderBeep(2000, 0x10, cancellationToken);
        yield return DemoCheck.WithinPercent("Beeper 2000 Hz", 2000, AudioAnalysis.ZeroCrossingFrequency(high, 44_100), 2, "Hz");

        var silent = RenderBeep(0, 0x10, cancellationToken);
        yield return DemoCheck.True("Beeper wyłączony: cisza", AudioAnalysis.Rms(silent) < 0.01, "RMS < 0,01", $"RMS {AudioAnalysis.Rms(silent):F4}");

        var mic = RenderBeep(440, 0x08, cancellationToken);
        yield return DemoCheck.True("Sam MIC (bit 3) przełączany 440 Hz nie daje tonu w głośniczku", AudioAnalysis.ZeroCrossingFrequency(mic, 44_100) < 1, "brak przejść przez zero", $"{AudioAnalysis.ZeroCrossingFrequency(mic, 44_100):F1} Hz");
    }

    private static short[] RenderBeep(double hz, byte bit, CancellationToken cancellationToken)
    {
        var rig = new Rig { ToggleBit = bit };
        rig.SetBeep(hz, 0);
        var clock = new SampleClock(Cpu);
        var samples = new short[(int)(Cpu / 4 * 44_100 / Cpu)];
        var offset = 0;
        var remaining = Cpu / 4;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slice = Math.Min(remaining, 16_384);
            ChipAudio.Render(rig, clock, slice, () => rig.Beeping ? (rig.Ula.SpeakerOutput ? Amplitude : -Amplitude) : 0, sample => { if (offset < samples.Length) samples[offset++] = sample; }, average: true);
            remaining -= slice;
        }
        return samples;
    }

    /// <summary>ULA z pamięcią ekranu i generatorem beepera: przełącza wybrany bit portu FE co pół okresu, a ramkę renderuje przy jej końcu.</summary>
    private sealed class Rig : IDevice
    {
        private long _half;
        private long _countdown;
        private bool _level;
        private int _border;

        public ZxUla Ula { get; } = new();
        public byte[] Vram { get; } = new byte[ZxScreen.Size];
        public uint[] Frame { get; } = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
        public byte ToggleBit { get; init; } = 0x10;
        public int Frames { get; private set; }
        public bool Beeping => _half != 0;
        public string Name => "ZX ULA";

        public void Draw() => Ula.RenderFrame(Vram, Frame);

        public void SetBeep(double hz, int border)
        {
            _border = border;
            _half = hz <= 0 ? 0 : Math.Max(1, (long)Math.Round(Cpu / (2 * hz)));
            _countdown = _half;
            _level = false;
            Ula.WritePort((byte)border);
        }

        public void Reset() => Ula.Reset();

        public void Advance(long cycles)
        {
            while (cycles > 0)
            {
                var step = _half == 0 ? cycles : Math.Min(cycles, _countdown);
                Ula.Advance(step, Vram, Frame, out var completed);
                if (completed) Frames++;
                cycles -= step;
                if (_half == 0) continue;
                _countdown -= step;
                if (_countdown != 0) continue;
                _level = !_level;
                Ula.WritePort((byte)(_border | (_level ? ToggleBit : 0)));
                _countdown = _half;
            }
        }
    }
}
