using WpfApp4.Emu.ChipDemos.Picture.Modes;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Machines.Cpc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Gate Array Amstrad CPC (40007/40010) na prawdziwej klasie <see cref="CpcGateArray"/> z prawdziwym CRTC i pamięcią <see cref="CpcMemory"/> 6128:
/// trzy tryby obrazu (0: 160×200 i 16 piór, 1: 320×200 i 4 pióra, 2: 640×200 i 2 pióra) zatrzaskiwane na początku HSYNC, paleta 32 kodów sprzętowych (27 barw),
/// licznik przerwań co 52 linie z synchronizacją do VSYNC (podział rastra: zmiana pióra w przerwaniu), nakładki ROM dolnego i górnego (RMR, bity 2–3),
/// konfiguracja banków RAM 128 KB (port 7FC0) – obraz zawsze czytany z pierwszych 64 KB.
/// Model jest uproszczony i demo to mówi: znak CRTC to jedna mikrosekunda i 16 pikseli (bez opóźnień dostępu Z80 i kontencji pamięci),
/// tryb 3 rysowany jak tryb 0, kolory to pomiary z monitora CTM, a pióra 4–15 w trybie 0 demo ustawia samo (parametr zmienia pióra 0–16).
/// </summary>
public sealed class CpcGateArrayDemo : ChipDemo
{
    private const int TicksPerLine = 64, LinesPerFrame = 312, TicksPerFrame = TicksPerLine * LinesPerFrame;
    private static readonly string[] ModeNames = ["tryb 0: 160×200, 16 piór", "tryb 1: 320×200, 4 pióra", "tryb 2: 640×200, 2 pióra"];

    private CpcRig _rig = new();
    private readonly byte[] _inks = new byte[17];

    public override string Id => "cpc.gatearray";
    public override string Chip => "Gate Array";
    public override string Group => "Amstrad CPC";
    public override string Title => "Gate Array — tryby 0/1/2, paleta 27 barw, podział rastra i nakładki ROM/RAM";
    public override string Description => "Układ wideo i pamięci Amstrada CPC: tryby 160×200 (16 piór), 320×200 (4) i 640×200 (2), pióra z 27-kolorowej palety sprzętowej, licznik przerwań co 52 linie z synchronizacją do VSYNC (zmiana koloru w przerwaniu dzieli ekran na pasy), nakładki ROM dolnego i górnego oraz banki RAM 6128. Obraz rysuje prawdziwa klasa Gate Array z prawdziwym CRTC.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("mode", "Tryb obrazu (RMR bity 0–1)", DemoParameterKind.Choice, 1, 0, 2, Choices: ModeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("pen", "Pióro (16 = ramka)", DemoParameterKind.Number, 0, 0, 16, 1),
        new("color", "Kod koloru sprzętowego (0–31)", DemoParameterKind.Number, 11, 0, 31, 1),
        new("setink", "Przypisz kolor do pióra", DemoParameterKind.Action, 0),
        new("split", "Podział rastra w przerwaniu (pióro 0)", DemoParameterKind.Toggle, 0),
        new("lowrom", "ROM dolny nałożony (RMR bit 2 = 0)", DemoParameterKind.Toggle, 1),
        new("uprom", "ROM górny nałożony (RMR bit 3 = 0)", DemoParameterKind.Toggle, 1),
        new("ramcfg", "Konfiguracja RAM 6128 (port 7FC0, bity 0–2)", DemoParameterKind.Number, 0, 0, 7, 1),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("modes", "Tryby obrazu", "Każdy tryb daje inną liczbę pikseli i piór w tym samym 40-znakowym wierszu: 160 px po 4 punkty ramki, 320 px po 2 albo 640 px po 1; kolor piksela zależy od pióra, nie od kodu w pamięci.",
            ParameterKeys: ["mode"]),
        new("palette", "Paleta sprzętowa", "32 kody kolorów dają 27 różnych barw (pięć kodów jest duplikatami), bity 7–6 = 00 wybierają pióro, 01 jego kolor, a bit 4 wyboru pióra to ramka.",
            ParameterKeys: ["pen", "color", "setink"]),
        new("split", "Podział rastra", "Zmiana koloru pióra 0 w każdym przerwaniu Gate Array daje pasy o wysokości dokładnie 52 linii, bo przerwanie przychodzi co 52 zakończone HSYNC.",
            ParameterKeys: ["split", "mode"]),
        new("interrupt", "Przerwania i RMR", "Przerwanie wraca co 52 linie, w ramce jest ich sześć (jedno z synchronizacji z VSYNC), potwierdzenie zeruje bit 5 licznika, a RMR bit 4 zeruje licznik i zdejmuje żądanie; tryb jest zatrzaskiwany dopiero na początku następnej linii.",
            ParameterKeys: ["mode"]),
        new("rom", "ROM i banki RAM", "Odczyt pod nałożonym ROM-em widzi ROM, ale zapis trafia do RAM-u; bity 2–3 RMR wyłączają ROM dolny i górny; port 7FC0 przepina banki 6128, a obraz Gate Array zawsze pochodzi z pierwszych 64 KB.",
            ParameterKeys: ["lowrom", "uprom", "ramcfg"]),
    ];

    protected override void OnReset()
    {
        _rig = new CpcRig();
        DefaultInks(_inks);
        Apply();
    }

    protected override void OnStep(long cycles) => _rig.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        switch (key)
        {
            case "setink" when value != 0:
                var pen = (int)Values["pen"];
                _inks[pen] = (byte)(int)Values["color"];
                Apply();
                Record("Gate Array", $"pióro {(pen == 16 ? "ramka" : $"{pen}")}: kod {_inks[pen]} → #{CpcGateArray.HardwareColors[_inks[pen]] & 0xFFFFFF:X6}");
                break;
            case "mode":
                Apply();
                Record("RMR", $"{ModeNames[(int)value]} (zatrzask na początku linii)");
                break;
            case "split":
                Apply();
                Record("raster", value != 0 ? "pióro 0 zmienia kolor w każdym przerwaniu (co 52 linie)" : "podział wyłączony");
                break;
            case "lowrom" or "uprom":
                Apply();
                Record("RMR", $"{(key == "lowrom" ? "ROM dolny" : "ROM górny")} {(value != 0 ? "nałożony" : "wyłączony (widać RAM)")}");
                break;
            case "ramcfg":
                Apply();
                Record("7FC0", $"konfiguracja RAM {(int)value}: banki {string.Join(' ', CpcRig.Banks[(int)value])}");
                break;
        }
    }

    private void Apply()
    {
        var rig = _rig;
        var mode = (int)Values["mode"];
        rig.Split = Values["split"] != 0;
        rig.ProgramPens(_inks);
        rig.Rmr(mode, Values["lowrom"] != 0, Values["uprom"] != 0);
        rig.Gate.Write((byte)(0xC0 | (int)Values["ramcfg"]));
        CpcRig.FillScreen(rig.Memory.Ram, mode);
        rig.Advance(3 * TicksPerFrame);
    }

    private static void DefaultInks(byte[] inks)
    {
        // pióra 0–3: czerń, biel, błękit, żółć; reszta (tryb 0) – kolejne unikalne kody; ramka – czerwień.
        inks[0] = 20; inks[1] = 11; inks[2] = 4; inks[3] = 10;
        var unique = CpcRig.UniqueCodes;
        for (var pen = 4; pen < 16; pen++) inks[pen] = (byte)unique[pen * unique.Length / 16];
        inks[16] = 12;
    }

    protected override DemoFrame? ReadFrame()
    {
        var pixels = new uint[CpcGateArray.FrameWidth * CpcGateArray.FrameHeight];
        var version = _rig.Gate.CopyFrameTo(pixels);
        var mode = _rig.Gate.Mode;
        var width = mode switch { 0 => 160, 1 => 320, _ => 640 };
        return new DemoFrame(CpcGateArray.FrameWidth, CpcGateArray.FrameHeight, pixels, version, (4.0 / 3.0) * CpcGateArray.FrameHeight / CpcGateArray.FrameWidth, (width, 200));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var rig = _rig;
        var state = rig.Gate.CaptureState();
        var views = new List<RegisterView>
        {
            new("RMR", 0x80, rig.LastRmr, $"tryb {rig.LastRmr & 3}, ROM dolny {((rig.LastRmr & 4) == 0 ? "tak" : "nie")}, ROM górny {((rig.LastRmr & 8) == 0 ? "tak" : "nie")}"),
            new("TRYB (zatrzask)", 0x00, (byte)state.Mode, state.Mode == state.RequestedMode ? "zgodny z RMR" : $"czeka na HSYNC (żądany {state.RequestedMode})"),
            new("7FC0", 0xC0, (byte)rig.Memory.RamConfiguration, $"banki {string.Join(' ', CpcRig.Banks[rig.Memory.RamConfiguration])}"),
            new("LICZNIK 52", 0x00, (byte)state.Counter, state.Irq ? "przerwanie zgłoszone" : "bez przerwania"),
            new("IRQ/RAMKĘ", 0x00, (byte)rig.IrqsLastFrame, "przerwań w ostatniej pełnej ramce"),
        };
        var pens = rig.Gate.Mode switch { 0 => 16, 1 => 4, _ => 2 };
        for (var pen = 0; pen < pens; pen++) views.Add(new($"PIÓRO {pen}", 0x40, rig.Gate.Ink(pen), $"#{CpcGateArray.HardwareColors[rig.Gate.Ink(pen)] & 0xFFFFFF:X6}"));
        views.Add(new("RAMKA", 0x50, rig.Gate.Ink(16), $"#{CpcGateArray.HardwareColors[rig.Gate.Ink(16)] & 0xFFFFFF:X6}"));
        return views;
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "modes" => ModeChecks(),
        "palette" => PaletteChecks(),
        "split" => SplitChecks(),
        "interrupt" => InterruptChecks(),
        "rom" => RomChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static uint Window(uint[] frame, int x, int y) => frame[(CpcRig.WindowTop + y) * CpcGateArray.FrameWidth + CpcRig.WindowLeft + x];

    private static CpcRig Prepared(int mode, bool split = false)
    {
        var rig = new CpcRig { Split = split };
        var inks = new byte[17];
        DefaultInks(inks);
        rig.ProgramPens(inks);
        rig.Rmr(mode, true, true);
        CpcRig.FillScreen(rig.Memory.Ram, mode);
        rig.Advance(3 * TicksPerFrame);
        return rig;
    }

    private static uint[] Capture(CpcRig rig)
    {
        var frame = new uint[CpcGateArray.FrameWidth * CpcGateArray.FrameHeight];
        rig.Gate.CopyFrameTo(frame);
        return frame;
    }

    private static IEnumerable<DemoCheck> ModeChecks()
    {
        var inks = new byte[17];
        DefaultInks(inks);
        (int Mode, int Pens, int Width, int Scale)[] modes = [(0, 16, 160, 4), (1, 4, 320, 2), (2, 2, 640, 1)];
        foreach (var (mode, pens, width, scale) in modes)
        {
            var frame = Capture(Prepared(mode));
            var first = Window(frame, 0, 0);
            var last = Window(frame, 639, 199);
            yield return DemoCheck.True($"Tryb {mode}: pierwszy i ostatni punkt okna mają kolory pióra 0 i {pens - 1}", first == CpcGateArray.HardwareColors[inks[0]] && last == CpcGateArray.HardwareColors[inks[pens - 1]],
                $"{CpcGateArray.HardwareColors[inks[0]]:X8} / {CpcGateArray.HardwareColors[inks[pens - 1]]:X8}", $"{first:X8} / {last:X8}");

            var band = 640 / pens; // szerokość pasa pióra w punktach ramki
            yield return DemoCheck.True($"Tryb {mode}: {width} pikseli po {scale} punkt{(scale == 1 ? "" : "y")} ramki – pas pióra 0 kończy się po {band} punktach",
                Window(frame, band - 1, 5) == CpcGateArray.HardwareColors[inks[0]] && Window(frame, band, 5) == CpcGateArray.HardwareColors[inks[1]], $"pióro 0 do {band - 1}, pióro 1 od {band}", $"{Window(frame, band - 1, 5):X8} / {Window(frame, band, 5):X8}");
        }

        var m1 = new byte[4];
        CpcGateArray.DecodeByte(0x88, 1, m1);
        yield return DemoCheck.Equal("Tryb 1: bajt 88 to piksele 3,0,0,0 (bity 7,3 / 6,2 / 5,1 / 4,0)", "3 0 0 0", string.Join(' ', m1));
        var m2 = new byte[8];
        CpcGateArray.DecodeByte(0xA5, 2, m2);
        yield return DemoCheck.Equal("Tryb 2: bajt A5 to osiem pikseli, najstarszy bit pierwszy", "1 0 1 0 0 1 0 1", string.Join(' ', m2));
        var m0 = new byte[2];
        CpcGateArray.DecodeByte(0x80, 0, m0);
        yield return DemoCheck.Equal("Tryb 0: bajt 80 to piksele 1,0 (bity 7,3,5,1 / 6,2,4,0)", "1 0", string.Join(' ', m0));

        var latch = Prepared(1);
        latch.Gate.Write(0x82);
        yield return DemoCheck.Equal("Zapis RMR zmienia tryb dopiero na następnym HSYNC (przed nim nadal tryb 1)", 1, latch.Gate.Mode);
        latch.Advance(TicksPerLine + 1);
        yield return DemoCheck.Equal("Po zakończeniu linii tryb 2 jest zatrzaśnięty", 2, latch.Gate.Mode);
    }

    private static IEnumerable<DemoCheck> PaletteChecks()
    {
        var colors = CpcGateArray.HardwareColors;
        yield return DemoCheck.Equal("32 kody sprzętowe dają 27 różnych barw", 27, colors.Distinct().Count());
        yield return DemoCheck.True("Duplikaty: kody 1, 17, 9, 16, 8 mają barwy kodów 0, 2, 3, 4, 5", colors[1] == colors[0] && colors[17] == colors[2] && colors[9] == colors[3] && colors[16] == colors[4] && colors[8] == colors[5], "równe", "różne");

        var rig = Prepared(1);
        rig.Gate.Write(0x01);
        rig.Gate.Write(0x40 | 0x07);
        yield return DemoCheck.Equal("Pióro 1 przypisane do kodu 7 (01 = kolor): Ink(1) = 7", 7, rig.Gate.Ink(1));
        rig.Gate.Write(0x02);
        rig.Gate.Write(0x5F);
        yield return DemoCheck.Equal("Kod koloru ma 5 bitów: 5F zapisuje 1F", 31, rig.Gate.Ink(2));
        rig.Gate.Write(0x10);
        rig.Gate.Write(0x40 | 0x0C);
        yield return DemoCheck.Equal("Bit 4 wyboru pióra (10) wybiera ramkę: Ink(16) = 12", 12, rig.Gate.Ink(16));
        yield return DemoCheck.Equal("Wybór ramki nie zmienia piór 0–15 (pióro 2 zostaje 31)", 31, rig.Gate.Ink(2));

        rig.Advance(2 * TicksPerFrame);
        var frame = Capture(rig);
        yield return DemoCheck.Equal("Ramka wokół okna ma kolor wybranego koloru ramki", colors[12], frame[4 * CpcGateArray.FrameWidth + 4]);
        rig.Gate.Write(0x00);
        rig.Gate.Write(0x40 | 0x1A);
        rig.Advance(2 * TicksPerFrame);
        yield return DemoCheck.Equal("Zmiana koloru pióra 0 przemalowuje obszar tego pióra bez dotykania pamięci obrazu", colors[0x1A], Window(Capture(rig), 5, 5));
    }

    private static IEnumerable<DemoCheck> SplitChecks()
    {
        var rig = Prepared(1, split: true);
        var frame = Capture(rig);
        var runs = new List<(uint Color, int Length)>();
        for (var y = 0; y < 200; y++)
        {
            var color = Window(frame, 4, y);
            if (runs.Count > 0 && runs[^1].Color == color) runs[^1] = (color, runs[^1].Length + 1);
            else runs.Add((color, 1));
        }

        yield return DemoCheck.True("W oknie 200 linii pióro 0 zmienia kolor co najmniej trzy razy", runs.Count >= 4, "≥ 4 pasy", $"{runs.Count} pasów");
        var interior = runs.Skip(1).Take(runs.Count - 2).Select(static r => r.Length).ToArray();
        yield return DemoCheck.True("Pasy w środku mają dokładnie 52 linie (przerwanie co 52 HSYNC)", interior.Length >= 2 && interior.All(static l => l == 52), "52 52 …", string.Join(' ', interior));

        var sequence = CpcRig.SplitColors.Select(static code => CpcGateArray.HardwareColors[code]).ToArray();
        var start = Array.IndexOf(sequence, runs[0].Color);
        var cyclic = start >= 0 && runs.Select((r, i) => r.Color == sequence[(start + i) % sequence.Length]).All(static ok => ok);
        yield return DemoCheck.True("Kolejne pasy mają kolejne kolory z listy sześciu (po jednym na przerwanie)", cyclic, "kolejność cykliczna", string.Join(' ', runs.Select(static r => $"{r.Color:X8}")));

        var plain = Capture(Prepared(1));
        var distinct = Enumerable.Range(0, 200).Select(y => Window(plain, 4, y)).Distinct().Count();
        yield return DemoCheck.Equal("Bez podziału ten sam obszar ma jeden kolor", 1, distinct);
    }

    private static IEnumerable<DemoCheck> InterruptChecks()
    {
        var rig = new CpcRig { LogIrq = true };
        rig.Advance(4 * TicksPerFrame);
        var log = rig.IrqLog;
        var gaps = log.Zip(log.Skip(1), static (a, b) => b - a).ToArray();
        yield return DemoCheck.True("Przerwania wracają co 52 linie × 64 µs = 3328 µs", gaps.Count(static g => g == 3328) >= 15, "3328", string.Join(' ', gaps.Take(8)));
        yield return DemoCheck.Equal("Pełna ramka 312 linii zawiera sześć przerwań (jedno z synchronizacji z VSYNC)", 6, rig.IrqsLastFrame);

        var counter = new CpcRig { AutoAck = false };
        counter.RunUntil(static g => g.Irq);
        yield return DemoCheck.True("Po zgłoszeniu przerwania licznik zaczyna od zera", counter.Gate.InterruptCounter == 0 && counter.Gate.Irq, "licznik 0, IRQ", $"{counter.Gate.InterruptCounter}, {counter.Gate.Irq}");
        counter.Gate.AcknowledgeInterrupt();
        yield return DemoCheck.True("Potwierdzenie zdejmuje żądanie", !counter.Gate.Irq, "brak IRQ", "IRQ");
        counter.RunUntil(static g => g.InterruptCounter >= 40);
        var before = counter.Gate.InterruptCounter;
        counter.Gate.AcknowledgeInterrupt();
        yield return DemoCheck.Equal("Potwierdzenie zeruje bit 5 licznika (następne przerwanie nie wcześniej niż za 32 linie)", before & 0x1F, counter.Gate.InterruptCounter);

        var reset = new CpcRig { AutoAck = false };
        reset.RunUntil(static g => g.Irq);
        reset.Gate.Write(0x90);
        yield return DemoCheck.True("RMR bit 4 zeruje licznik i zdejmuje zgłoszone przerwanie", reset.Gate.InterruptCounter == 0 && !reset.Gate.Irq, "0, brak IRQ", $"{reset.Gate.InterruptCounter}, {reset.Gate.Irq}");
    }

    private static IEnumerable<DemoCheck> RomChecks()
    {
        var rig = new CpcRig();
        var m = rig.Memory;
        yield return DemoCheck.True("Po resecie widać ROM dolny (0x11 pod 0000) i górny (0x22 pod C000)", m.Read(0x0000) == 0x11 && m.Read(0xC000) == 0x22, "11 / 22", $"{m.Read(0x0000):X2} / {m.Read(0xC000):X2}");

        m.Write(0x0000, 0x55);
        yield return DemoCheck.True("Zapis pod ROM-em trafia do RAM-u, a odczyt nadal widzi ROM", m.Ram[0] == 0x55 && m.Read(0x0000) == 0x11, "RAM 55, odczyt 11", $"RAM {m.Ram[0]:X2}, odczyt {m.Read(0x0000):X2}");
        rig.Gate.Write(0x84);
        yield return DemoCheck.True("RMR bit 2 wyłącza ROM dolny: odczyt widzi RAM (55), górny ROM został", m.Read(0x0000) == 0x55 && m.Read(0xC000) == 0x22 && !m.LowerRomEnabled, "55 / 22", $"{m.Read(0x0000):X2} / {m.Read(0xC000):X2}");
        rig.Gate.Write(0x8C);
        yield return DemoCheck.True("RMR bit 3 wyłącza ROM górny: C000 czyta RAM", !m.UpperRomEnabled && m.Read(0xC000) == m.Ram[0xC000], "RAM", $"{m.Read(0xC000):X2}");
        rig.Gate.Write(0x80);
        yield return DemoCheck.True("RMR z bitami 2–3 równymi zeru znów nakłada oba ROM-y", m.LowerRomEnabled && m.UpperRomEnabled, "oba nałożone", $"{m.LowerRomEnabled}, {m.UpperRomEnabled}");

        rig.Gate.Write(0x8C);
        rig.Gate.Write(0xC0);
        m.Write(0xC000, 0xAA);
        rig.Gate.Write(0xC1);
        m.Write(0xC000, 0xBB);
        yield return DemoCheck.True("Konfiguracja 0: C000 to blok 3, konfiguracja 1: blok 7 (dwa różne bajty RAM)", m.Ram[3 * 0x4000] == 0xAA && m.Ram[7 * 0x4000] == 0xBB, "AA w bloku 3, BB w bloku 7", $"{m.Ram[3 * 0x4000]:X2}, {m.Ram[7 * 0x4000]:X2}");
        rig.Gate.Write(0xC0);
        yield return DemoCheck.Equal("Powrót do konfiguracji 0 przywraca widok bloku 3", (byte)0xAA, m.Read(0xC000));
        rig.Gate.Write(0xC2);
        m.Write(0x0000, 0x77);
        yield return DemoCheck.True("Konfiguracja 2 (bloki 4–7): zapis pod 0000 trafia do bloku 4", m.Ram[4 * 0x4000] == 0x77, "77 w bloku 4", $"{m.Ram[4 * 0x4000]:X2}");

        rig.Gate.Write(0xC0);
        m.Ram[0xC000] = 0xAB;
        rig.Gate.Write(0xC1);
        yield return DemoCheck.Equal("Obraz Gate Array czyta zawsze pierwsze 64 KB, niezależnie od konfiguracji CPU", (byte)0xAB, m.ReadVideo(0xC000));
    }

    /// <summary>Gate Array + CRTC + pamięć 6128 w ustawieniu firmware (40×25, ekran od C000), taktowany mikrosekundami; zlicza przerwania i może dzielić raster.</summary>
    private sealed class CpcRig
    {
        public const int WindowLeft = 64, WindowTop = 36;
        public static readonly int[][] Banks = [[0, 1, 2, 3], [0, 1, 2, 7], [4, 5, 6, 7], [0, 3, 2, 7], [0, 4, 2, 3], [0, 5, 2, 3], [0, 6, 2, 3], [0, 7, 2, 3]];
        public static readonly int[] UniqueCodes = Enumerable.Range(0, 32).Where(static i => Array.IndexOf(CpcGateArray.HardwareColors, CpcGateArray.HardwareColors[i]) == i).ToArray();
        public static readonly int[] SplitColors = [12, 14, 10, 18, 13, 4];

        private bool _vsync;
        private int _irqIndex, _irqsThisFrame;
        private long _tick;

        public CpcRig()
        {
            var rom = new byte[0x8000];
            Array.Fill(rom, (byte)0x11, 0, 0x4000);
            Array.Fill(rom, (byte)0x22, 0x4000, 0x4000);
            Memory = new CpcMemory(rom, 128);
            Crtc = new Crtc6545();
            Gate = new CpcGateArray(Crtc, Memory);
            CpcPictureMode.ProgramFirmwareCrtc(Crtc);
        }

        public CpcMemory Memory { get; }
        public Crtc6545 Crtc { get; }
        public CpcGateArray Gate { get; }
        public bool Split { get; set; }
        public bool LogIrq { get; init; }
        public bool AutoAck { get; init; } = true;
        public List<long> IrqLog { get; } = [];
        public int IrqsLastFrame { get; private set; }
        public byte LastRmr { get; private set; } = 0x81;

        public void ProgramPens(byte[] inks)
        {
            for (var pen = 0; pen < 17; pen++)
            {
                Gate.Write((byte)(pen == 16 ? 0x10 : pen));
                Gate.Write((byte)(0x40 | inks[pen]));
            }
        }

        public void Rmr(int mode, bool lowerRom, bool upperRom)
        {
            LastRmr = (byte)(0x80 | mode | (lowerRom ? 0 : 4) | (upperRom ? 0 : 8));
            Gate.Write(LastRmr);
        }

        public void Advance(long ticks)
        {
            for (var i = 0; i < ticks; i++) Step();
        }

        public void RunUntil(Func<CpcGateArray, bool> condition)
        {
            for (var i = 0; i < 4 * TicksPerFrame && !condition(Gate); i++) Step();
        }

        private void Step()
        {
            Gate.Tick();
            _tick++;
            var vsync = Crtc.VSync;
            if (vsync && !_vsync)
            {
                if (_irqsThisFrame != 0) IrqsLastFrame = _irqsThisFrame;
                _irqsThisFrame = 0;
                _irqIndex = 0;
                if (Split) SetPenZero(SplitColors[0]);
            }

            _vsync = vsync;
            if (!Gate.Irq || !AutoAck) return;
            if (LogIrq) IrqLog.Add(_tick);
            _irqsThisFrame++;
            Gate.AcknowledgeInterrupt();
            if (Split) SetPenZero(SplitColors[++_irqIndex % SplitColors.Length]);
        }

        private void SetPenZero(int code)
        {
            Gate.Write(0x00);
            Gate.Write((byte)(0x40 | code));
        }

        public static void FillScreen(byte[] ram, int mode)
        {
            var pens = mode switch { 0 => 16, 1 => 4, _ => 2 };
            var perByte = mode switch { 0 => 2, 1 => 4, _ => 8 };
            var width = perByte * 80;
            Array.Clear(ram, 0xC000, 0x4000);
            var codes = new Dictionary<int, byte>();
            Span<byte> decoded = stackalloc byte[8];
            for (var value = 0; value < 256; value++)
            {
                var count = CpcGateArray.DecodeByte((byte)value, mode, decoded);
                codes.TryAdd(Key(decoded[..count]), (byte)value);
            }

            Span<byte> group = stackalloc byte[8];
            for (var k = 0; k < 80; k++)
            {
                for (var p = 0; p < perByte; p++) group[p] = (byte)((k * perByte + p) * pens / width);
                var code = codes[Key(group[..perByte])];
                for (var y = 0; y < 200; y++) ram[CpcGateArray.VideoAddress((ushort)(0x3000 + (y >> 3) * 40 + (k >> 1)), y & 7, k & 1)] = code;
            }
        }

        private static int Key(ReadOnlySpan<byte> pens)
        {
            var key = 0;
            foreach (var pen in pens) key = (key * 16) + pen;
            return key;
        }
    }
}
