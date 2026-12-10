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

    private AmigaRig _rig = new();
    private readonly uint[] _pixels = new uint[AmigaProfile.Width * AmigaProfile.Height];
    private long _version;
    private long _frames;
    private int _listWords;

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
        new("height", "Wysokość pasa (linie)", DemoParameterKind.Number, 16, 2, 32),
        new("bg", "Tło COLOR00 (RGB, 12 bitów)", DemoParameterKind.Number, 0x003, 0, 0xFFF),
        new("animate", "Ruch pasów", DemoParameterKind.Toggle, 1),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("copper-raster", "Copper: pasy rastrowe", "Lista Coppera: WAIT na linię Y, potem MOVE do COLOR00 co linię (rampa jasności), na końcu pasa MOVE przywraca tło, a END (0xFFFF, 0xFFFE) czeka na pozycję, której wiązka nie osiągnie.",
            ParameterKeys: ["bars", "start", "gap", "height", "bg", "animate"]),
    ];

    protected override void OnReset()
    {
        _rig = new AmigaRig();
        _frames = 0;
        BuildCopperList(0);
        _rig.StartCopper(ListAddress);
        Array.Clear(_pixels);
        _version++;
        Record("Copper", $"lista {_listWords} słów, {(int)Values["bars"]} pasów od linii 0x{(int)Values["start"]:X2}");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        BuildCopperList(Animation());
        Record("Copper", $"lista przebudowana: {_listWords} słów");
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
            if (Values["animate"] != 0) BuildCopperList(Animation());
        }
    }

    protected override DemoFrame? ReadFrame() =>
        new(AmigaProfile.Width, AmigaProfile.Height, (uint[])_pixels.Clone(), _version, (4.0 / 3.0) / ((double)AmigaProfile.Width / AmigaProfile.Height), (320, 256));

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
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
        var height = (int)values["height"];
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

        public void RunLines(int lines) => Clock.Advance((long)lines * AmigaProfile.CpuCyclesPerLine);
    }
}
