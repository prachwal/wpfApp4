using System.Globalization;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Copper (i Blitter) Amigi na prawdziwych klasach <see cref="AmigaCopper"/> i <see cref="AmigaCustomChips"/>, podłączonych do wspólnej pamięci Chip RAM
/// i do <see cref="AmigaDenise"/>. Lista Coppera leży w Chip RAM; układ wykonuje ją dwa razy w linii (przed rysowaniem i po nim), więc zmiana COLOR00 obejmuje całe linie.
/// </summary>
public sealed class AmigaAgnusDemo : ChipDemo
{
    private const int ListAddress = 0x2000;
    private const int SecondListAddress = 0x3000;
    private const ushort Color00 = 0x180;
    private const ushort Wait = 0xFFFE;
    private const int Plane = 0x10000, Stride = 40, SourceA = 0x8000, SourceB = 0x8800;
    private const int SourceWords = 8, SourceRows = 64;
    private static readonly (bool XMajor, bool MajorNegative, bool MinorNegative)[] Octants =
        [(true, false, false), (false, false, false), (false, false, true), (true, true, false), (true, true, true), (false, true, true), (false, true, false), (true, false, true)];
    private static readonly string[] OctantNames =
        ["0: w prawo, lekko w dół", "1: w dół, lekko w prawo", "2: w dół, lekko w lewo", "3: w lewo, lekko w dół", "4: w lewo, lekko w górę", "5: w górę, lekko w lewo", "6: w górę, lekko w prawo", "7: w prawo, lekko w górę"];

    private AmigaRig _rig = new();
    private readonly uint[] _pixels = new uint[AmigaProfile.Width * AmigaProfile.Height];
    private long _version;
    private long _frames;
    private int _listWords;
    private ushort _lastCon0, _lastCon1, _lastSize;

    private bool IsBlitter => ScenarioId?.StartsWith("blitter", StringComparison.Ordinal) == true;

    public override string Id => "amiga.agnus";
    public override string Chip => "Copper / Blitter";
    public override string Group => "Amiga";
    public override string Title => "Amiga — Copper i Blitter: lista Coppera i obraz Denise";
    public override string Description => "Układy graficzne Agnusa na wspólnym Chip RAM: Copper wykonuje listę MOVE, WAIT i SKIP zsynchronizowaną z wiązką i w wybranych liniach zmienia COLOR00, a Denise rysuje wynik. Pasy rastrowe powstają z jednej zmiany koloru na linię.";
    public override long ClockHz => AmigaProfile.All[0].CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Frame | DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("bars", "Liczba pasów", DemoParameterKind.Number, 4, 1, 8),
        new("start", "Linia pierwszego pasa", DemoParameterKind.Number, 0x50, 0x30, 0xB0),
        new("gap", "Odstęp między pasami (linie)", DemoParameterKind.Number, 24, 8, 40),
        new("barheight", "Wysokość pasa (linie)", DemoParameterKind.Number, 16, 2, 32),
        new("bg", "Tło COLOR00 (RGB, 12 bitów)", DemoParameterKind.Number, 0x003, 0, 0xFFF),
        new("animate", "Ruch pasów", DemoParameterKind.Toggle, 1),
        new("minterm", "Minterm (LF, bity 7–0 BLTCON0)", DemoParameterKind.Number, 0xCA, 0, 255),
        new("shift", "Przesunięcie A (ASH)", DemoParameterKind.Number, 0, 0, 15),
        new("fwm", "Maska pierwszego słowa (BLTAFWM)", DemoParameterKind.Number, 0xFFFF, 0, 0xFFFF),
        new("lwm", "Maska ostatniego słowa (BLTALWM)", DemoParameterKind.Number, 0xFFFF, 0, 0xFFFF),
        new("width", "Szerokość (słowa)", DemoParameterKind.Number, 4, 1, SourceWords),
        new("height", "Wysokość (linie)", DemoParameterKind.Number, 32, 1, SourceRows),
        new("destx", "Cel: kolumna (słowo)", DemoParameterKind.Number, 4, 0, 39),
        new("desty", "Cel: linia", DemoParameterKind.Number, 40, 0, 191),
        new("octant", "Oktant linii", DemoParameterKind.Choice, 0, 0, 7, Choices: OctantNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("length", "Długość linii (piksele)", DemoParameterKind.Number, 60, 4, 100),
        new("slope", "Nachylenie (% osi głównej)", DemoParameterKind.Number, 40, 0, 100),
        new("fillmode", "Wypełnianie", DemoParameterKind.Choice, 0, 0, 1, Choices: [new DemoChoice(0, "wyłączające (EFE, bez prawej krawędzi)"), new DemoChoice(1, "włączające (IFE)")]),
        new("carry", "Przeniesienie wejściowe (FCI)", DemoParameterKind.Toggle, 0),
        new("blit", "Uruchom Blittera", DemoParameterKind.Action, 0),
        new("clear", "Odśwież ekran", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("copper-raster", "Copper: pasy rastrowe", "Lista Coppera: WAIT na linię Y, potem MOVE do COLOR00 co linię (rampa jasności), na końcu pasa MOVE przywraca tło, a END (0xFFFF, 0xFFFE) czeka na pozycję, której wiązka nie osiągnie.",
            ParameterKeys: ["bars", "start", "gap", "barheight", "bg", "animate"]),
        new("blitter-copy", "Blitter: kopiowanie z mintermem", "Cztery kanały: A (paski), B (szachownica), C (ekran) i D (wynik). Minterm wybiera funkcję 3 źródeł bit po bicie, ASH przesuwa A w prawo przez granice słów, a BLTAFWM i BLTALWM maskują pierwsze i ostatnie słowo wiersza. BBUSY trwa przez czas blitu, a koniec zgłasza przerwanie BLIT.",
            ParameterKeys: ["minterm", "shift", "fwm", "lwm", "width", "height", "destx", "desty", "blit", "clear"]),
        new("blitter-line", "Blitter: rysowanie linii", "Tryb linii (LINE = 1): Bresenham w sprzęcie, osiem oktantów wybiera para bitów SUD, SUL i AUL w BLTCON1; BLTAPT niesie błąd początkowy 4·mniejsza − 2·większa, BLTAMOD i BLTBMOD kroki, a BLTSIZE długość większej osi + 1.",
            ParameterKeys: ["octant", "length", "slope", "blit", "clear"]),
        new("blitter-fill", "Blitter: wypełnianie obszarów", "Wypełnianie działa w trybie malejącym (od prawej): między dwiema krawędziami w wierszu bity zapala się; wypełnianie wyłączające (EFE) pomija krawędź górną, włączające (IFE) zostawia obie, a FCI zaczyna wiersz już wypełniony. Przeniesienie przechodzi przez granicę słów.",
            ParameterKeys: ["fillmode", "carry", "blit", "clear"]),
        new("copper-blitter", "Copper czeka na Blittera", "WAIT z BFD = 0 czeka także na zakończenie blitu: dopóki BBUSY trwa, Copper nie przechodzi dalej, mimo że wiązka minęła linię; z BFD = 1 nie czeka. Kolor zmienia się dopiero po końcu blitu.",
            ParameterKeys: []),
    ];

    protected override void OnReset()
    {
        _rig = new AmigaRig();
        _frames = 0;
        _lastCon0 = _lastCon1 = _lastSize = 0;
        Array.Clear(_pixels);
        _version++;
        if (IsBlitter)
        {
            PrepareBlitterScreen();
            Record("Blitter", ScenarioId == "blitter-copy" ? "kopiowanie z mintermem" : ScenarioId == "blitter-line" ? "rysowanie linii" : "wypełnianie obszarów");
            return;
        }
        BuildCopperList(0);
        _rig.StartCopper(ListAddress);
        Record("Copper", $"lista {_listWords} słów, {(int)Values["bars"]} pasów od linii 0x{(int)Values["start"]:X2}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (!IsBlitter)
        {
            if (key is "bars" or "start" or "gap" or "barheight" or "bg" or "animate")
            {
                BuildCopperList(Animation());
                Record("Copper", $"lista przebudowana: {_listWords} słów");
            }
            return;
        }

        switch (key)
        {
            case "clear" when value != 0:
                PrepareBlitterScreen();
                break;
            case "blit" when value != 0:
                RunLiveBlit();
                break;
        }
    }

    private void PrepareBlitterScreen()
    {
        var ram = _rig.Bus.ChipRam;
        Array.Clear(ram, Plane, Stride * 256);
        FillSources(ram);
        switch (ScenarioId)
        {
            case "blitter-copy": // tło: pasy 8-liniowe, żeby kanał C było widać w wyniku
                for (var y = 0; y < 256; y++)
                    for (var w = 0; w < Stride / 2; w++) PutWord(ram, Plane + y * Stride + w * 2, (ushort)((y / 8) % 2 == 0 ? 0xF0F0 : 0x0F0F));
                break;
            case "blitter-fill": // źródło: romb zbudowany z samych krawędzi w lewej połowie ekranu
                for (var y = 20; y < 100; y++)
                {
                    var half = Math.Max(1, Math.Min(y - 20, 99 - y));
                    SetPixel(ram, 80 - half, y);
                    SetPixel(ram, 80 + half, y);
                }
                break;
        }
        _rig.Custom.WriteRegister(0x180, 0x003);
        _rig.Custom.WriteRegister(0x182, 0xFFF);
        _rig.Custom.WriteRegister(0x100, 0x1200); // BPLCON0: 1 płaszczyzna, lores
        _rig.Custom.WriteRegister(0x092, 0x38); _rig.Custom.WriteRegister(0x094, 0xD0);
        _rig.Custom.WriteRegister(0x108, 0); _rig.Custom.WriteRegister(0x10A, 0);
        // Wskaźnik płaszczyzny przeładowuje co ramkę Copper (jak w prawdziwej Amidze); inaczej Denise zjechałaby w dół pamięci.
        var at = PutMove(ram, ListAddress, 0x0E0, (ushort)(Plane >> 16));
        at = PutMove(ram, at, 0x0E2, (ushort)(Plane & 0xFFFF));
        PutEnd(ram, at);
        _rig.StartCopper(ListAddress, blitter: true);
        _rig.Custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8100); // BPLEN
        _rig.Custom.WriteRegister(0x09C, 0x0040); // kasuj BLIT
        _version++;
    }

    private void RunLiveBlit()
    {
        var values = Values;
        switch (ScenarioId)
        {
            case "blitter-copy":
                _rig.BlitArea((ushort)((((int)values["shift"]) << 12) | 0x0F00 | (int)values["minterm"]), 0, (ushort)(int)values["fwm"], (ushort)(int)values["lwm"],
                    SourceA, SourceB, DestinationAddress(values), DestinationAddress(values), 0, 0, Stride - 2 * (int)values["width"], Stride - 2 * (int)values["width"], (int)values["width"], (int)values["height"]);
                break;
            case "blitter-line":
                var length = (int)values["length"];
                _rig.BlitLine(Plane, 160, 128, (int)values["octant"], length, length * (int)values["slope"] / 100);
                break;
            default:
                _rig.BlitFill(Plane + 20 * Stride + 18, Plane + 20 * Stride + 38, 80, values["fillmode"] != 0, values["carry"] != 0, 10);
                break;
        }
        _lastCon0 = _rig.LastCon0; _lastCon1 = _rig.LastCon1; _lastSize = _rig.LastSize;
        Record("BLTSIZE", $"BLTCON0 = 0x{_lastCon0:X4}, BLTCON1 = 0x{_lastCon1:X4}, BLTSIZE = 0x{_lastSize:X4}, BBUSY = 1");
    }

    private static int DestinationAddress(IReadOnlyDictionary<string, double> values) => Plane + (int)values["desty"] * Stride + (int)values["destx"] * 2;

    private static void SetPixel(byte[] ram, int x, int y) => ram[Plane + y * Stride + (x >> 3)] |= (byte)(0x80 >> (x & 7));

    /// <summary>Źródło A: pasy 0xFF00 / 0x00FF co 8 linii, źródło B: szachownica 0xAAAA / 0x5555 (8 słów w wierszu, 64 wiersze).</summary>
    private static void FillSources(byte[] ram)
    {
        for (var row = 0; row < SourceRows; row++)
            for (var word = 0; word < SourceWords; word++)
            {
                PutWord(ram, SourceA + (row * SourceWords + word) * 2, (ushort)((row / 8) % 2 == 0 ? 0xFF00 : 0x00FF));
                PutWord(ram, SourceB + (row * SourceWords + word) * 2, (ushort)(((row + word) & 1) == 0 ? 0xAAAA : 0x5555));
            }
    }

    private int Animation() => Values["animate"] != 0 ? (int)(20 * Math.Sin(_frames / 16.0)) : 0;

    protected override void OnStep(long cycles)
    {
        while (cycles > 0)
        {
            var intoFrame = (long)_rig.Clock.Line * AmigaProfile.CpuCyclesPerLine + _rig.Clock.LineCycleRemainder;
            var chunk = Math.Min(cycles, AmigaProfile.FrameCycles - intoFrame);
            cycles -= chunk;
            _rig.Clock.Advance(chunk);
            if (_rig.Clock.Line != 0 || _rig.Clock.LineCycleRemainder != 0) continue;
            _frames++;
            _rig.Custom.Denise.Frame.CopyTo(_pixels);
            _version++;
            if (!IsBlitter && Values["animate"] != 0) BuildCopperList(Animation());
        }
    }

    protected override DemoFrame? ReadFrame() =>
        new(AmigaProfile.Width, AmigaProfile.Height, (uint[])_pixels.Clone(), _version, (4.0 / 3.0) / ((double)AmigaProfile.Width / AmigaProfile.Height), (320, 256));

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        if (IsBlitter)
        {
            var status = _rig.Custom.ReadRegister(0x002);
            return
            [
                new("BLTCON0", 0x040, (byte)(_lastCon0 & 0xFF), $"0x{_lastCon0:X4}"),
                new("BLTCON1", 0x042, (byte)(_lastCon1 & 0xFF), $"0x{_lastCon1:X4}"),
                new("BLTSIZE", 0x058, (byte)(_lastSize & 0xFF), $"0x{_lastSize:X4}"),
                new("DMACONR", 0x002, (byte)((status >> 8) & 0xFF), $"BBUSY = {(status >> 14) & 1}, BZERO = {(status >> 13) & 1}"),
                new("INTREQ", 0x09C, (byte)(_rig.Custom.Intreq & 0xFF), (_rig.Custom.Intreq & 0x40) != 0 ? "BLIT zgłoszone" : "bez przerwania BLIT"),
            ];
        }

        var copper = _rig.Custom.Copper.Capture();
        return
        [
            new("COP1LC", 0x080, (byte)(copper.List1 & 0xFF), $"0x{copper.List1:X6}"),
            new("COPPC", 0x088, (byte)(copper.Pc & 0xFF), $"0x{copper.Pc:X6}{(copper.Stopped ? " (stop)" : "")}"),
            new("COPCON", 0x02E, (byte)(copper.Danger ? 2 : 0), copper.Danger ? "CDANG: Copper może pisać do rejestrów Blittera" : "CDANG wyłączony"),
            new("DMACON", 0x096, (byte)(_rig.Custom.Dmacon & 0xFF), $"0x{_rig.Custom.Dmacon:X4}"),
            new("VPOS", 0x006, (byte)(_rig.Clock.Line & 0xFF), $"linia {_rig.Clock.Line.ToString(CultureInfo.InvariantCulture)}"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "copper-raster" => CopperChecks(),
        "blitter-copy" => CopyChecks(),
        "blitter-line" => LineChecks(),
        "blitter-fill" => FillChecks(),
        "copper-blitter" => CopperBlitterChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    // ---- lista Coppera ----

    private void BuildCopperList(int shift)
    {
        var values = Values;
        var bars = (int)values["bars"];
        var start = (int)values["start"];
        var gap = (int)values["gap"];
        var height = (int)values["barheight"];
        var background = (ushort)(int)values["bg"];
        var ram = _rig.Bus.ChipRam;
        var at = ListAddress;
        _rig.Custom.WriteRegister(Color00, background);
        for (var bar = 0; bar < bars; bar++)
        {
            var top = Math.Clamp(start + shift + bar * gap, 0x2D, 0xF0);
            var hue = 1 + bar % 7;
            for (var line = 0; line < height; line++)
            {
                var level = Math.Min(line, height - 1 - line) * 15 / Math.Max(1, (height - 1) / 2);
                var color = (ushort)((((hue & 1) != 0 ? level : 0) << 8) | (((hue & 2) != 0 ? level : 0) << 4) | ((hue & 4) != 0 ? level : 0));
                at = PutWait(ram, at, top + line);
                at = PutMove(ram, at, Color00, color);
            }
            at = PutWait(ram, at, Math.Min(top + height, 0xF8));
            at = PutMove(ram, at, Color00, background);
        }
        at = PutWord(ram, at, 0xFFFF);
        at = PutWord(ram, at, Wait);
        _listWords = (at - ListAddress) / 2;
    }

    internal static int PutWord(byte[] ram, int at, ushort value)
    {
        ram[at] = (byte)(value >> 8);
        ram[at + 1] = (byte)value;
        return at + 2;
    }

    /// <summary>WAIT: pozycja pionowa w starszym bajcie, pozioma w młodszym, bit 0 = 1; druga część: maska z BFD = 1 (nie czeka na Blitter).</summary>
    internal static int PutWait(byte[] ram, int at, int line, int horizontal = 0, bool waitForBlitter = false)
    {
        at = PutWord(ram, at, (ushort)(((line & 0xFF) << 8) | (horizontal & 0xFE) | 1));
        return PutWord(ram, at, (ushort)(0x7FFE | (waitForBlitter ? 0 : 0x8000)));
    }

    /// <summary>SKIP: jak WAIT, ale bit 0 drugiej części = 1; pomija następną instrukcję, gdy wiązka jest już na pozycji lub za nią.</summary>
    internal static int PutSkip(byte[] ram, int at, int line, int horizontal = 0)
    {
        at = PutWord(ram, at, (ushort)(((line & 0xFF) << 8) | (horizontal & 0xFE) | 1));
        return PutWord(ram, at, 0xFFFF);
    }

    internal static int PutMove(byte[] ram, int at, ushort register, ushort value)
    {
        at = PutWord(ram, at, register);
        return PutWord(ram, at, value);
    }

    internal static int PutEnd(byte[] ram, int at)
    {
        at = PutWord(ram, at, 0xFFFF);
        return PutWord(ram, at, Wait);
    }

    // ---- testy ----

    private static uint Pixel(AmigaRig rig, int beamLine) =>
        rig.Custom.Denise.Frame[2 * (beamLine - AmigaProfile.FirstVisibleLine) * AmigaProfile.Width + 8];

    private static IEnumerable<DemoCheck> CopperChecks()
    {
        const int line = 0x60;
        const uint red = 0xFFFF0000u, black = 0xFF000000u, blue = 0xFF0000FFu;

        var wait = new AmigaRig();
        var at = PutWait(wait.Bus.ChipRam, ListAddress, line);
        at = PutMove(wait.Bus.ChipRam, at, Color00, 0x0F00);
        PutEnd(wait.Bus.ChipRam, at);
        wait.StartCopper(ListAddress);
        wait.RunLines(line + 2);
        var before = Pixel(wait, line - 1); var on = Pixel(wait, line);
        yield return DemoCheck.True("WAIT + MOVE: COLOR00 zmienia się dokładnie w linii WAIT", before == black && on == red, "linia 0x5F czarna, 0x60 czerwona", $"0x5F = 0x{before:X8}, 0x60 = 0x{on:X8}");

        var kept = Pixel(wait, line + 1);
        yield return DemoCheck.True("Kolor zostaje do następnej zmiany (MOVE działa na całe linie)", kept == red, "linia 0x61 nadal czerwona", $"0x{kept:X8}");

        var skipTaken = new AmigaRig();
        at = PutWait(skipTaken.Bus.ChipRam, ListAddress, line);
        at = PutSkip(skipTaken.Bus.ChipRam, at, line);
        at = PutMove(skipTaken.Bus.ChipRam, at, Color00, 0x0F00);
        PutEnd(skipTaken.Bus.ChipRam, at);
        skipTaken.StartCopper(ListAddress);
        skipTaken.RunLines(line + 2);
        var skipNot = new AmigaRig();
        at = PutWait(skipNot.Bus.ChipRam, ListAddress, line);
        at = PutSkip(skipNot.Bus.ChipRam, at, line + 0x30);
        at = PutMove(skipNot.Bus.ChipRam, at, Color00, 0x0F00);
        PutEnd(skipNot.Bus.ChipRam, at);
        skipNot.StartCopper(ListAddress);
        skipNot.RunLines(line + 2);
        var skipped = Pixel(skipTaken, line); var executed = Pixel(skipNot, line);
        yield return DemoCheck.True("SKIP pomija następny MOVE, gdy wiązka jest już na pozycji (a nie, gdy jest przed nią)", skipped == black && executed == red,
            "pozycja osiągnięta: czarny, nieosiągnięta: czerwony", $"osiągnięta 0x{skipped:X8}, nieosiągnięta 0x{executed:X8}");

        var jump = new AmigaRig();
        at = PutWait(jump.Bus.ChipRam, ListAddress, line);
        at = PutMove(jump.Bus.ChipRam, at, 0x08A, 0); // COPJMP2: skok do drugiej listy
        at = PutMove(jump.Bus.ChipRam, at, Color00, 0x0F00); // nie zostanie wykonany
        PutEnd(jump.Bus.ChipRam, at);
        at = PutMove(jump.Bus.ChipRam, SecondListAddress, Color00, 0x000F);
        PutEnd(jump.Bus.ChipRam, at);
        jump.Custom.WriteRegister(0x084, 0); jump.Custom.WriteRegister(0x086, SecondListAddress);
        jump.StartCopper(ListAddress);
        jump.RunLines(line + 2);
        var jumped = Pixel(jump, line);
        yield return DemoCheck.True("COPJMP2 przełącza Coppera na listę z COP2LC", jumped == blue, "niebieski z drugiej listy", $"0x{jumped:X8}");

        var guarded = new AmigaRig();
        at = PutMove(guarded.Bus.ChipRam, ListAddress, 0x040, 0); // BLTCON0 jest poniżej 0x80: tylko z CDANG
        at = PutWait(guarded.Bus.ChipRam, at, line);
        at = PutMove(guarded.Bus.ChipRam, at, Color00, 0x0F00);
        PutEnd(guarded.Bus.ChipRam, at);
        guarded.StartCopper(ListAddress);
        guarded.RunLines(line + 2);
        var blocked = Pixel(guarded, line);
        var danger = new AmigaRig();
        PutMove(danger.Bus.ChipRam, ListAddress, 0x040, 0);
        at = PutWait(danger.Bus.ChipRam, ListAddress + 4, line);
        at = PutMove(danger.Bus.ChipRam, at, Color00, 0x0F00);
        PutEnd(danger.Bus.ChipRam, at);
        danger.Custom.WriteRegister(0x02E, 2); // COPCON: CDANG
        danger.StartCopper(ListAddress);
        danger.RunLines(line + 2);
        var allowed = Pixel(danger, line);
        yield return DemoCheck.True("MOVE do rejestru poniżej 0x80 zatrzymuje Coppera, chyba że COPCON ma CDANG", blocked == black && allowed == red,
            "bez CDANG: czarny (stop), z CDANG: czerwony", $"bez 0x{blocked:X8}, z 0x{allowed:X8}");
    }


    // ---- testy Blittera ----

    private static bool PlanePixel(byte[] ram, int x, int y) => (ram[Plane + y * Stride + (x >> 3)] & (0x80 >> (x & 7))) != 0;

    private static ushort PlaneWord(byte[] ram, int y, int word) => (ushort)((ram[Plane + y * Stride + word * 2] << 8) | ram[Plane + y * Stride + word * 2 + 1]);

    private static AmigaRig BlitterRig()
    {
        var rig = new AmigaRig();
        rig.Custom.WriteRegister(AmigaCustomChips.DmaconOffset, 0x8240); // DMAEN + BLTEN
        FillSources(rig.Bus.ChipRam);
        return rig;
    }

    /// <summary>Jedno słowo trzech źródeł przez Blittera: A, B, C na stałe, wynik D w pierwszym słowie celu.</summary>
    private static ushort OneWord(int minterm, ushort a, ushort b, ushort c)
    {
        var rig = BlitterRig();
        var ram = rig.Bus.ChipRam;
        PutWord(ram, 0x6000, a); PutWord(ram, 0x6002, b); PutWord(ram, 0x6004, c);
        rig.BlitArea((ushort)(0x0F00 | minterm), 0, 0xFFFF, 0xFFFF, 0x6000, 0x6002, 0x6004, 0x6006, 0, 0, 0, 0, 1, 1);
        rig.RunUntilBlitDone();
        return (ushort)((ram[0x6006] << 8) | ram[0x6007]);
    }

    private static ushort Truth(int minterm, ushort a, ushort b, ushort c)
    {
        var d = 0;
        for (var bit = 0; bit < 16; bit++)
        {
            var index = (((a >> bit) & 1) << 2) | (((b >> bit) & 1) << 1) | ((c >> bit) & 1);
            d |= ((minterm >> index) & 1) << bit;
        }
        return (ushort)d;
    }

    private static IEnumerable<DemoCheck> CopyChecks()
    {
        const ushort a = 0xFF00, b = 0xAAAA, c = 0xF0F0;
        var bad = "";
        foreach (var minterm in new[] { 0xF0, 0xCC, 0xAA, 0xCA, 0x96, 0xFC, 0x80, 0x01 })
        {
            var got = OneWord(minterm, a, b, c);
            var want = Truth(minterm, a, b, c);
            if (got != want) bad += $" 0x{minterm:X2}: 0x{got:X4} zamiast 0x{want:X4};";
        }
        yield return DemoCheck.True("Minterm: D = f(A, B, C) bit po bicie dla 8 funkcji (A, B, C, ruchu „ciasteczko”, XOR, OR, AND, NOR)", bad.Length == 0, "tablica prawdy z LF", bad.Length == 0 ? "wszystkie zgodne" : bad);

        var shift = BlitterRig();
        var ram = shift.Bus.ChipRam;
        PutWord(ram, 0x6000, 0xABCD); PutWord(ram, 0x6002, 0x1234);
        shift.BlitArea((ushort)(0x49F0), 0, 0xFFFF, 0xFFFF, 0x6000, 0, 0, 0x6100, 0, 0, 0, 0, 2, 1); // ASH = 4, D = A
        shift.RunUntilBlitDone();
        var d0 = (ushort)((ram[0x6100] << 8) | ram[0x6101]); var d1 = (ushort)((ram[0x6102] << 8) | ram[0x6103]);
        yield return DemoCheck.True("ASH = 4: A przesuwa się w prawo przez granicę słów", d0 == 0x0ABC && d1 == 0xD123, "0x0ABC, 0xD123", $"0x{d0:X4}, 0x{d1:X4}");

        var masks = BlitterRig();
        ram = masks.Bus.ChipRam;
        for (var i = 0; i < 3; i++) PutWord(ram, 0x6000 + i * 2, 0xFFFF);
        masks.BlitArea(0x09F0, 0, 0x00FF, 0xFF00, 0x6000, 0, 0, 0x6100, 0, 0, 0, 0, 3, 1);
        masks.RunUntilBlitDone();
        var m = new[] { (ushort)((ram[0x6100] << 8) | ram[0x6101]), (ushort)((ram[0x6102] << 8) | ram[0x6103]), (ushort)((ram[0x6104] << 8) | ram[0x6105]) };
        yield return DemoCheck.True("BLTAFWM maskuje pierwsze, a BLTALWM ostatnie słowo wiersza", m[0] == 0x00FF && m[1] == 0xFFFF && m[2] == 0xFF00, "0x00FF, 0xFFFF, 0xFF00", $"0x{m[0]:X4}, 0x{m[1]:X4}, 0x{m[2]:X4}");

        var zero = BlitterRig();
        zero.BlitArea(0x0100, 0, 0xFFFF, 0xFFFF, 0, 0, 0, 0x6100, 0, 0, 0, 0, 1, 2); // minterm 0: D zawsze 0
        zero.RunUntilBlitDone();
        var zeroFlag = (zero.Custom.ReadRegister(0x002) & 0x2000) != 0;
        var nonZero = BlitterRig();
        nonZero.BlitArea(0x09F0, 0, 0xFFFF, 0xFFFF, SourceA, 0, 0, 0x6100, 0, 0, 0, 0, 1, 2);
        nonZero.RunUntilBlitDone();
        var nonZeroFlag = (nonZero.Custom.ReadRegister(0x002) & 0x2000) != 0;
        yield return DemoCheck.True("BZERO: ustawiony dla pustego wyniku, wyczyszczony dla niepustego", zeroFlag && !nonZeroFlag, "pusty: 1, niepusty: 0", $"pusty: {(zeroFlag ? 1 : 0)}, niepusty: {(nonZeroFlag ? 1 : 0)}");

        var busy = BlitterRig();
        busy.BlitArea(0x0DFC, 0, 0xFFFF, 0xFFFF, SourceA, SourceB, 0x6000, 0x6000, 0, 0, 0, 0, 4, 16);
        var busyAtStart = (busy.Custom.ReadRegister(0x002) & 0x4000) != 0;
        var interruptEarly = (busy.Custom.Intreq & 0x40) != 0;
        busy.RunLines(2 + 4 * 16 * 8 / AmigaProfile.CpuCyclesPerLine);
        var idle = (busy.Custom.ReadRegister(0x002) & 0x4000) == 0;
        var interrupt = (busy.Custom.Intreq & 0x40) != 0;
        yield return DemoCheck.True("BBUSY trwa po BLTSIZE, a po czasie blitu zgłasza się przerwanie BLIT", busyAtStart && !interruptEarly && idle && interrupt, "zajęty → wolny + INTREQ bit 6", $"zajęty = {busyAtStart}, BLIT przed czasem = {interruptEarly}, wolny = {idle}, BLIT = {interrupt}");
    }

    private static IEnumerable<(int X, int Y)> ExpectedLine(int x0, int y0, int octant, int major, int minor)
    {
        var (xMajor, majorNegative, minorNegative) = Octants[octant];
        int x = x0, y = y0, error = 2 * minor - major;
        for (var i = 0; i <= major; i++)
        {
            yield return (x, y);
            if (error >= 0)
            {
                if (xMajor) y += minorNegative ? -1 : 1; else x += minorNegative ? -1 : 1;
                error += 2 * (minor - major);
            }
            else error += 2 * minor;
            if (xMajor) x += majorNegative ? -1 : 1; else y += majorNegative ? -1 : 1;
        }
    }

    private static IEnumerable<DemoCheck> LineChecks()
    {
        const int major = 40, minor = 17;
        for (var octant = 0; octant < 8; octant++)
        {
            var rig = BlitterRig();
            rig.BlitLine(Plane, 160, 128, octant, major, minor);
            rig.RunUntilBlitDone();
            var expected = ExpectedLine(160, 128, octant, major, minor).ToHashSet();
            var ram = rig.Bus.ChipRam;
            var set = 0;
            for (var y = 60; y < 200; y++)
                for (var x = 100; x < 230; x++)
                    if (PlanePixel(ram, x, y)) set++;
            var missing = expected.Count(point => !PlanePixel(ram, point.X, point.Y));
            var end = ExpectedLine(160, 128, octant, major, minor).Last();
            yield return DemoCheck.True($"Linia w oktancie {octant} ({OctantNames[octant][3..].Trim()}): {major + 1} pikseli, koniec w ({end.X}, {end.Y})", missing == 0 && set == major + 1,
                $"{major + 1} pikseli zgodnych z Bresenhamem", $"brakuje {missing}, zapalonych {set}");
        }

        var rigH = BlitterRig();
        rigH.BlitLine(Plane, 160, 128, 0, 30, 0);
        rigH.RunUntilBlitDone();
        var flat = Enumerable.Range(160, 31).All(x => PlanePixel(rigH.Bus.ChipRam, x, 128));
        yield return DemoCheck.True("Linia pozioma (mniejsza oś = 0): każdy piksel w tym samym wierszu", flat, "31 pikseli w wierszu 128", flat ? "31 pikseli" : "luka");
    }

    private static IEnumerable<DemoCheck> FillChecks()
    {
        ushort Run(ushort word, bool inclusive, bool carry)
        {
            var rig = BlitterRig();
            PutWord(rig.Bus.ChipRam, 0x6000, word);
            rig.BlitFill(0x6000, 0x6100, 1, inclusive, carry, 1);
            rig.RunUntilBlitDone();
            return (ushort)((rig.Bus.ChipRam[0x6100] << 8) | rig.Bus.ChipRam[0x6101]);
        }

        var exclusive = Run(0x0820, false, false);
        yield return DemoCheck.True("Wypełnianie wyłączające: krawędzie bitów 5 i 11 dają bity 5–10", exclusive == 0x07E0, "0x07E0", $"0x{exclusive:X4}");
        var inclusive = Run(0x0820, true, false);
        yield return DemoCheck.True("Wypełnianie włączające: obie krawędzie zostają, bity 5–11", inclusive == 0x0FE0, "0x0FE0", $"0x{inclusive:X4}");
        var carried = Run(0x0820, false, true);
        yield return DemoCheck.True("FCI = 1: wiersz zaczyna się już wypełniony (bity 0–4, 11 i 12–15)", carried == 0xF81F, "0xF81F", $"0x{carried:X4}");

        var rig = BlitterRig();
        PutWord(rig.Bus.ChipRam, 0x6000, 0x0100); PutWord(rig.Bus.ChipRam, 0x6002, 0x0100);
        rig.BlitFill(0x6002, 0x6102, 1, false, false, 2);
        rig.RunUntilBlitDone();
        var left = (ushort)((rig.Bus.ChipRam[0x6100] << 8) | rig.Bus.ChipRam[0x6101]); var right = (ushort)((rig.Bus.ChipRam[0x6102] << 8) | rig.Bus.ChipRam[0x6103]);
        yield return DemoCheck.True("Przeniesienie wypełniania przechodzi z prawego słowa do lewego", right == 0xFF00 && left == 0x00FF, "prawe 0xFF00, lewe 0x00FF", $"prawe 0x{right:X4}, lewe 0x{left:X4}");
    }

    private static IEnumerable<DemoCheck> CopperBlitterChecks()
    {
        const int line = 0x30;
        const uint red = 0xFFFF0000u, black = 0xFF000000u;
        uint Probe(bool waitForBlitter, int probeLine)
        {
            var rig = new AmigaRig();
            var at = PutWait(rig.Bus.ChipRam, ListAddress, line, 0, waitForBlitter);
            at = PutMove(rig.Bus.ChipRam, at, Color00, 0x0F00);
            PutEnd(rig.Bus.ChipRam, at);
            rig.StartCopper(ListAddress, blitter: true);
            FillSources(rig.Bus.ChipRam);
            rig.BlitArea(0x0FFC, 0, 0xFFFF, 0xFFFF, SourceA, SourceB, 0x20000, 0x20000, 0, 0, 0, 0, 20, 200); // 20 × 200 słów × 8 cykli: ok. 70 linii
            rig.RunLines(probeLine + 1);
            return Pixel(rig, probeLine);
        }

        var waiting = Probe(true, line + 5);
        var afterBlit = Probe(true, 0x60);
        var free = Probe(false, line + 5);
        yield return DemoCheck.True("WAIT z BFD = 0: dopóki Blitter jest zajęty, kolor się nie zmienia", waiting == black, "linia 0x35 nadal czarna", $"0x{waiting:X8}");
        yield return DemoCheck.True("WAIT z BFD = 0: po końcu blitu Copper wykonuje MOVE (linia 0x60 czerwona)", afterBlit == red, "czerwona", $"0x{afterBlit:X8}");
        yield return DemoCheck.True("WAIT z BFD = 1 nie czeka na Blittera: kolor zmienia się w linii 0x30", free == red, "czerwona w linii 0x35", $"0x{free:X8}");
    }

    /// <summary>Mini-Amiga z Chip RAM, Copperem, Blitterem i Denise, bez procesora: demo samo zapisuje pamięć i rejestry.</summary>
    internal sealed class AmigaRig
    {
        public AmigaBus Bus { get; }
        public AmigaCustomChips Custom { get; }
        public AmigaMachineClock Clock { get; }

        public AmigaRig()
        {
            Custom = new AmigaCustomChips(new AmigaDenise());
            Bus = new AmigaBus(new byte[256 * 1024], AmigaProfile.All[0], Custom, new AmigaCia8520(), new AmigaCia8520());
            Clock = new AmigaMachineClock(Bus, new Cpu68000(Bus));
            Custom.WriteRegister(0x08E, 0x2C81); // DIWSTRT
            Custom.WriteRegister(0x090, 0x2CC1); // DIWSTOP
            Custom.WriteRegister(0x100, 0x0200); // BPLCON0: kolor, bez płaszczyzn
        }

        /// <summary>COP1LC, DMACON = DMAEN + COPEN (+ BLTEN, gdy blitter ma działać) i skok na początek listy.</summary>
        public void StartCopper(int list, bool blitter = false)
        {
            Custom.WriteRegister(0x080, (ushort)(list >> 16));
            Custom.WriteRegister(0x082, (ushort)list);
            Custom.WriteRegister(AmigaCustomChips.DmaconOffset, (ushort)(0x8280 | (blitter ? 0x0040 : 0)));
            Custom.Copper.Restart();
        }

        public void RunLines(int lines) { for (var i = 0; i < lines; i++) Clock.Advance(AmigaProfile.CpuCyclesPerLine); }

        public void RunUntilBlitDone(int maxLines = 400)
        {
            for (var i = 0; i < maxLines && Custom.Blitter.Busy; i++)
                Clock.Advance(AmigaProfile.CpuCyclesPerLine);
        }

        public ushort LastCon0 { get; private set; }
        public ushort LastCon1 { get; private set; }
        public ushort LastSize { get; private set; }

        private void Pointer(ushort high, int address)
        {
            Custom.WriteRegister(high, (ushort)(address >> 16));
            Custom.WriteRegister((ushort)(high + 2), (ushort)address);
        }

        /// <summary>Blit prostokąta: rejestry w kolejności z podręcznika, BLTSIZE na końcu (zapis uruchamia Blittera, gdy DMA pozwala).</summary>
        public void BlitArea(ushort con0, ushort con1, ushort fwm, ushort lwm, int a, int b, int c, int d, int modA, int modB, int modC, int modD, int width, int height)
        {
            Custom.WriteRegister(0x040, con0); Custom.WriteRegister(0x042, con1);
            Custom.WriteRegister(0x044, fwm); Custom.WriteRegister(0x046, lwm);
            Pointer(0x050, a); Pointer(0x04C, b); Pointer(0x048, c); Pointer(0x054, d);
            Custom.WriteRegister(0x064, (ushort)modA); Custom.WriteRegister(0x062, (ushort)modB);
            Custom.WriteRegister(0x060, (ushort)modC); Custom.WriteRegister(0x066, (ushort)modD);
            LastCon0 = con0; LastCon1 = con1; LastSize = (ushort)((height << 6) | width);
            Custom.WriteRegister(0x058, LastSize);
        }

        /// <summary>Linia Bresenhama w trybie LINE: błąd początkowy w BLTAPT, kroki w BLTAMOD i BLTBMOD, długość większej osi + 1 w BLTSIZE.</summary>
        public void BlitLine(int plane, int x0, int y0, int octant, int major, int minor)
        {
            var (xMajor, majorNegative, minorNegative) = Octants[octant];
            var error = 4 * minor - 2 * major;
            var con1 = 1 | (xMajor ? 0x10 : 0) | (minorNegative ? 0x08 : 0) | (majorNegative ? 0x04 : 0) | (error < 0 ? 0x40 : 0);
            var address = plane + y0 * Stride + ((x0 >> 4) << 1);
            Custom.WriteRegister(0x040, (ushort)(((x0 & 15) << 12) | 0x0BCA));
            Custom.WriteRegister(0x042, (ushort)con1);
            Custom.WriteRegister(0x044, 0xFFFF); Custom.WriteRegister(0x046, 0xFFFF);
            Custom.WriteRegister(0x074, 0x8000); Custom.WriteRegister(0x072, 0xFFFF);
            Pointer(0x050, error & 0xFFFF);
            Pointer(0x048, address); Pointer(0x054, address);
            Custom.WriteRegister(0x064, (ushort)(4 * (minor - major))); Custom.WriteRegister(0x062, (ushort)(4 * minor));
            Custom.WriteRegister(0x060, Stride); Custom.WriteRegister(0x066, Stride);
            LastCon0 = (ushort)(((x0 & 15) << 12) | 0x0BCA); LastCon1 = (ushort)con1; LastSize = (ushort)(((major + 1) << 6) | 2);
            Custom.WriteRegister(0x058, LastSize);
        }

        /// <summary>Wypełnianie w trybie malejącym: wskaźniki na ostatnie słowo wiersza, D = A z wypełnianiem wyłączającym albo włączającym.</summary>
        public void BlitFill(int sourceEnd, int destinationEnd, int rows, bool inclusive, bool carry, int width)
        {
            var mod = Stride - 2 * width;
            var con1 = (ushort)(2 | (inclusive ? 0x08 : 0x10) | (carry ? 0x04 : 0));
            BlitArea(0x09F0, con1, 0xFFFF, 0xFFFF, sourceEnd, 0, 0, destinationEnd, mod, 0, 0, mod, width, rows);
        }

    }
}
