using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Segmentowe MMU Apple Lisy na prawdziwej klasie <see cref="LisaMmu"/>: cztery konteksty po 128 segmentów po 128 KiB. Segment ma dwa rejestry: SOR (początek w pamięci
/// fizycznej w blokach po 512 B, 12 bitów) i SLR (bity 11–8 to typ, bity 7–0 to limit). Bieżący kontekst to dwubitowy numer z przerzutników SEG1 i SEG2: nadzorca zawsze
/// używa kontekstu 0, a program i dane użytkownika tego samego kontekstu (SEG2, SEG1); w trybie SETUP wszystko idzie przez kontekst 0.
/// </summary>
public sealed class LisaMmuDemo : ChipDemo
{
    private static readonly string[] TypeNames =
    [
        "0 — nieużywany (błąd szyny)", "4 — stos, tylko odczyt", "5 — pamięć, tylko odczyt", "6 — stos, odczyt i zapis", "7 — pamięć, odczyt i zapis",
    ];
    private static readonly int[] TypeValues = [0, 4, 5, 6, 7];
    private static readonly string[] FunctionNames = ["dane użytkownika", "program użytkownika", "dane nadzorcy", "program nadzorcy"];
    private static readonly M68kFunctionCode[] FunctionCodes = [M68kFunctionCode.UserData, M68kFunctionCode.UserProgram, M68kFunctionCode.SupervisorData, M68kFunctionCode.SupervisorProgram];

    private LisaMmu _mmu = new();
    private string _lastResult = "—";

    public override string Id => "lisa.mmu";
    public override string Chip => "Lisa MMU";
    public override string Group => "Apple Lisa";
    public override string Title => "Apple Lisa — MMU: segmenty, konteksty i prawa dostępu";
    public override string Description => "Segmentowa jednostka zarządzania pamięcią Lisy: 4 konteksty po 128 segmentów po 128 KiB. SOR wskazuje początek segmentu w pamięci fizycznej (bloki 512 B), SLR niesie typ w bitach 11–8 (odczyt/zapis, stos, I/O, przestrzeń specjalna, błąd szyny) i limit długości w bitach 7–0. Bieżący kontekst to dwubitowy numer (SEG2, SEG1): nadzorca zawsze używa kontekstu 0, a oba dostępy użytkownika tego samego kontekstu; w trybie SETUP wszystko idzie przez kontekst 0. MMU tłumaczy każdy adres, a przestrzeń specjalną (ROM i rejestry SOR/SLR) wybiera segment typu 15.";
    public override long ClockHz => AppleLisaProfile.CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("context", "Kontekst do edycji", DemoParameterKind.Choice, 0, 0, 3, Choices: [new DemoChoice(0, "kontekst 0"), new DemoChoice(1, "kontekst 1"), new DemoChoice(2, "kontekst 2"), new DemoChoice(3, "kontekst 3")]),
        new("segment", "Segment (0–127)", DemoParameterKind.Number, 1, 0, 127),
        new("sor", "SOR (bloki po 512 B, 12 bitów)", DemoParameterKind.Number, 0x100, 0, 0xFFF),
        new("type", "Typ segmentu (SLR bity 11–8)", DemoParameterKind.Choice, 4, 0, 4, Choices: TypeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("limit", "Limit (SLR bity 7–0)", DemoParameterKind.Number, 0, 0, 255),
        new("setseg", "Zapisz SOR i SLR segmentu", DemoParameterKind.Action, 0),
        new("setup", "Tryb SETUP (zawsze kontekst 0)", DemoParameterKind.Toggle, 0),
        new("seg1", "Przerzutnik SEG1 (bit 0 kontekstu)", DemoParameterKind.Number, 0, 0, 1),
        new("seg2", "Przerzutnik SEG2 (bit 1 kontekstu)", DemoParameterKind.Number, 0, 0, 1),
        new("function", "Kod funkcji procesora", DemoParameterKind.Choice, 3, 0, 3, Choices: FunctionNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("write", "Zapis (zamiast odczytu)", DemoParameterKind.Toggle, 0),
        new("address", "Adres logiczny (24 bity)", DemoParameterKind.Number, 0x24000, 0, 0xFFFFFF),
        new("translate", "Przetłumacz adres", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("segments", "Segmenty i SOR", "Adres fizyczny to SOR × 512 + przesunięcie w segmencie (17 bitów), bity 15–12 SOR są ignorowane; każdy z 4 × 128 segmentów ma własną parę rejestrów.",
            ParameterKeys: ["context", "segment", "sor", "type", "limit", "setseg", "address", "translate"]),
        new("access", "Prawa dostępu", "Typ 7 pozwala na odczyt i zapis, 5 tylko na odczyt, a zapis do niego kończy się błędem szyny; typ 0 i inne nieznane typy dają błąd szyny. Typ 9 kieruje segment do przestrzeni wejścia/wyjścia, a 15 do przestrzeni specjalnej (ROM i rejestry deskryptorów).",
            ParameterKeys: ["type", "write", "address", "translate"]),
        new("limits", "Limit segmentu i stos", "Segment zwykły mieści (256 − limit) × 512 bajtów od początku; segment stosu rośnie w dół, więc ważne są przesunięcia od (255 − limit) × 512 do końca segmentu.",
            ParameterKeys: ["type", "limit", "address", "translate"]),
        new("contexts", "Konteksty i SETUP", "Nadzorca zawsze używa kontekstu 0, a program i dane użytkownika tego samego, dwubitowego kontekstu z przerzutników SEG1 (bit 0) i SEG2 (bit 1); w trybie SETUP wszystkie kody funkcji idą przez kontekst 0.",
            ParameterKeys: ["setup", "seg1", "seg2", "function", "address", "translate"]),
    ];

    protected override void OnReset()
    {
        _mmu = new LisaMmu();
        _mmu.SetSetup(Values["setup"] != 0);
        _mmu.SetSegment1Context((byte)(int)Values["seg1"]);
        _mmu.SetSegment2Context((byte)(int)Values["seg2"]);
        _lastResult = "—";
    }

    protected override void OnStep(long cycles)
    {
        // MMU jest układem kombinacyjnym: nic nie zależy od czasu.
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var values = Values;
        switch (key)
        {
            case "setup":
                _mmu.SetSetup(value != 0);
                Record("SETUP", value != 0 ? "włączony: wszystko przez kontekst 0" : "wyłączony: kontekst z kodu funkcji");
                break;
            case "seg1":
                _mmu.SetSegment1Context((byte)(int)value);
                Record("SEG1", $"bit 0 kontekstu = {_mmu.Segment1Context}, kontekst {_mmu.Context}");
                break;
            case "seg2":
                _mmu.SetSegment2Context((byte)(int)value);
                Record("SEG2", $"bit 1 kontekstu = {_mmu.Segment2Context}, kontekst {_mmu.Context}");
                break;
            case "setseg" when value != 0:
                var context = (int)values["context"];
                var segment = (int)values["segment"];
                var sor = (ushort)(int)values["sor"];
                var slr = (ushort)((TypeValues[(int)values["type"]] << 8) | (int)values["limit"]);
                _mmu.SetSegment(context, segment, sor, slr);
                Record("SOR/SLR", $"kontekst {context}, segment {segment}: SOR = 0x{sor:X3}, SLR = 0x{slr:X4}");
                break;
            case "translate" when value != 0:
                var logical = (uint)(int)values["address"];
                var function = FunctionCodes[(int)values["function"]];
                var write = values["write"] != 0;
                var result = _mmu.Translate(logical, function, write);
                _lastResult = Describe(result);
                Record("MMU", $"{(write ? "zapis" : "odczyt")} 0x{logical:X6} ({FunctionNames[(int)values["function"]]}): {_lastResult}");
                break;
        }
    }

    private static string Describe(LisaTranslation result) =>
        result.BusError ? "błąd szyny" : result.Valid ? $"adres fizyczny 0x{result.PhysicalAddress:X6}" : "przestrzeń specjalna (poza MMU)";

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var values = Values;
        var segment = _mmu.GetSegment((int)values["context"], (int)values["segment"]);
        return
        [
            new("SOR", 0x00, (byte)(segment.Sor & 0xFF), $"0x{segment.Sor:X4}"),
            new("SLR", 0x02, (byte)(segment.Slr & 0xFF), $"0x{segment.Slr:X4}"),
            new("SEG1", 0x08, _mmu.Segment1Context, $"bit 0 → kontekst {_mmu.Context}"),
            new("SEG2", 0x0C, _mmu.Segment2Context, $"bit 1 → kontekst {_mmu.Context}"),
            new("SETUP", 0x10, (byte)(_mmu.Setup ? 1 : 0), _mmu.Setup ? "włączony" : "wyłączony"),
            new("WYNIK", 0x20, 0, _lastResult),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "segments" => SegmentChecks(),
        "access" => AccessChecks(),
        "limits" => LimitChecks(),
        "contexts" => ContextChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static ushort Slr(int type, int limit) => (ushort)((type << 8) | limit);

    private static uint Logical(int segment, uint offset) => ((uint)segment << 17) | offset;

    private static string Show(LisaTranslation t) => t.BusError ? "błąd szyny" : t.Valid ? $"0x{t.PhysicalAddress:X6}" : "poza MMU";

    private static LisaMmu UserMmu(int context)
    {
        var mmu = new LisaMmu();
        mmu.SetSetup(false);
        SelectContext(mmu, context);
        return mmu;
    }

    private static void SelectContext(LisaMmu mmu, int context)
    {
        mmu.SetSegment1Context((byte)(context & 1));
        mmu.SetSegment2Context((byte)(context >> 1));
    }

    private static IEnumerable<DemoCheck> SegmentChecks()
    {
        var mmu = UserMmu(0);
        mmu.SetSegment(0, 5, 0x123, Slr(7, 0));
        var t = mmu.Translate(Logical(5, 0x4010), M68kFunctionCode.SupervisorData, write: false);
        yield return DemoCheck.True("Adres fizyczny = SOR × 512 + przesunięcie w segmencie", t.Valid && t.PhysicalAddress == (0x123u << 9) + 0x4010, $"0x{(0x123u << 9) + 0x4010:X6}", Show(t));

        mmu.SetSegment(0, 6, 0xF123, Slr(7, 0));
        var masked = mmu.Translate(Logical(6, 0x4010), M68kFunctionCode.SupervisorData, write: false);
        yield return DemoCheck.True("SOR ma 12 bitów: bity 15–12 są ignorowane", masked.Valid && masked.PhysicalAddress == t.PhysicalAddress, Show(t), Show(masked));

        var allSegments = true;
        string bad = "wszystkie 128 segmentów zgodne";
        for (var s = 0; s < 128 && allSegments; s++) mmu.SetSegment(0, s, (ushort)(s * 4), Slr(7, 0));
        for (var s = 0; s < 128 && allSegments; s++)
        {
            var r = mmu.Translate(Logical(s, 0x4000), M68kFunctionCode.SupervisorData, write: false);
            if (!r.Valid || r.PhysicalAddress != (uint)(s * 4 * 512 + 0x4000)) { allSegments = false; bad = $"segment {s}: {Show(r)}"; }
        }
        yield return DemoCheck.True("128 segmentów ma niezależne rejestry (adres = bity 23–17)", allSegments, "SOR = 4 × numer segmentu", bad);

        var contexts = new LisaMmu();
        contexts.SetSetup(false);
        for (var c = 0; c < 4; c++) contexts.SetSegment(c, 9, (ushort)((c + 1) * 0x100), Slr(7, 0));
        var seen = new List<uint>();
        for (var c = 0; c < 4; c++)
        {
            SelectContext(contexts, c);
            seen.Add(contexts.Translate(Logical(9, 0x4000), M68kFunctionCode.UserProgram, write: false).PhysicalAddress);
        }
        yield return DemoCheck.True("4 konteksty mają osobne tablice segmentów", seen.SequenceEqual([0x20000u + 0x4000, 0x40000u + 0x4000, 0x60000u + 0x4000, 0x80000u + 0x4000]),
            "0x024000, 0x044000, 0x064000, 0x084000", string.Join(", ", seen.Select(static a => $"0x{a:X6}")));
    }

    private static IEnumerable<DemoCheck> AccessChecks()
    {
        var mmu = UserMmu(0);
        mmu.SetSegment(0, 1, 0x10, Slr(7, 0));
        mmu.SetSegment(0, 2, 0x20, Slr(5, 0));
        mmu.SetSegment(0, 3, 0x30, Slr(0, 0));
        mmu.SetSegment(0, 4, 0x40, Slr(8, 0));
        var fc = M68kFunctionCode.SupervisorData;
        var rwRead = mmu.Translate(Logical(1, 0x4000), fc, false);
        var rwWrite = mmu.Translate(Logical(1, 0x4000), fc, true);
        yield return DemoCheck.True("Typ 7: odczyt i zapis dozwolone", rwRead.Valid && rwWrite.Valid, "oba przetłumaczone", $"odczyt {Show(rwRead)}, zapis {Show(rwWrite)}");

        var roRead = mmu.Translate(Logical(2, 0x4000), fc, false);
        var roWrite = mmu.Translate(Logical(2, 0x4000), fc, true);
        yield return DemoCheck.True("Typ 5 (tylko odczyt): odczyt przechodzi, zapis daje błąd szyny", roRead.Valid && roWrite.BusError, "odczyt OK, zapis błąd szyny", $"odczyt {Show(roRead)}, zapis {Show(roWrite)}");

        var unusedRead = mmu.Translate(Logical(3, 0x4000), fc, false);
        var unknown = mmu.Translate(Logical(4, 0x4000), fc, false);
        yield return DemoCheck.True("Typ 0 (nieużywany) i nieznany typ 8 dają błąd szyny", unusedRead.BusError && unknown.BusError, "błąd szyny w obu", $"typ 0: {Show(unusedRead)}, typ 8: {Show(unknown)}");

        mmu.SetSegment(0, 5, 0x500, Slr(15, 0));
        var special = mmu.Translate(Logical(5, 0x3FFF), fc, false);
        yield return DemoCheck.True("Typ 15 (SPECIAL) kieruje segment do przestrzeni specjalnej: ROM i rejestry deskryptorów", special.Valid && special.Space == LisaSpace.Special, "SPECIAL", $"{Show(special)}, przestrzeń {special.Space}");
    }

    private static IEnumerable<DemoCheck> LimitChecks()
    {
        var mmu = UserMmu(0);
        var fc = M68kFunctionCode.SupervisorData;
        mmu.SetSegment(0, 1, 0x100, Slr(7, 0x80)); // zwykły: ważne przesunięcia < (256 − 128) × 512 = 0x10000
        var last = mmu.Translate(Logical(1, 0xFFFF), fc, false);
        var beyond = mmu.Translate(Logical(1, 0x14000), fc, false);
        yield return DemoCheck.True("Segment zwykły, limit 0x80: ważne przesunięcia poniżej 0x10000", last.Valid && beyond.BusError, "0xFFFF OK, 0x14000 błąd szyny", $"0xFFFF: {Show(last)}, 0x14000: {Show(beyond)}");

        mmu.SetSegment(0, 2, 0x200, Slr(7, 0));
        var full = mmu.Translate(Logical(2, 0x1C000), fc, false);
        yield return DemoCheck.True("Limit 0: cały segment 128 KiB jest dostępny", full.Valid, "0x1C000 przetłumaczony", Show(full));

        mmu.SetSegment(0, 3, 0x300, Slr(6, 0x80)); // stos: ważne przesunięcia od (255 − 128) × 512 = 0xFE00
        var inside = mmu.Translate(Logical(3, 0xFFFF), fc, true);
        var below = mmu.Translate(Logical(3, 0x7FFF), fc, true);
        yield return DemoCheck.True("Segment stosu (typ 6), limit 0x80: ważne przesunięcia od 0xFE00 w górę", inside.Valid && below.BusError, "0xFFFF OK, 0x7FFF błąd szyny", $"0xFFFF: {Show(inside)}, 0x7FFF: {Show(below)}");

        mmu.SetSegment(0, 4, 0x400, Slr(4, 0x80));
        var stackRead = mmu.Translate(Logical(4, 0xFFFF), fc, false);
        var stackWrite = mmu.Translate(Logical(4, 0xFFFF), fc, true);
        yield return DemoCheck.True("Stos tylko do odczytu (typ 4): zapis daje błąd szyny", stackRead.Valid && stackWrite.BusError, "odczyt OK, zapis błąd szyny", $"odczyt {Show(stackRead)}, zapis {Show(stackWrite)}");
    }

    private static IEnumerable<DemoCheck> ContextChecks()
    {
        var mmu = new LisaMmu();
        mmu.SetSetup(false);
        for (var c = 0; c < 4; c++) mmu.SetSegment(c, 7, (ushort)((c + 1) * 0x100), Slr(7, 0));
        uint Physical(M68kFunctionCode fc) => mmu.Translate(Logical(7, 0x4000), fc, false).PhysicalAddress;

        SelectContext(mmu, 3);
        yield return DemoCheck.True("Nadzorca (dane i program) używa kontekstu 0 mimo ustawionego kontekstu 3",
            Physical(M68kFunctionCode.SupervisorData) == 0x24000 && Physical(M68kFunctionCode.SupervisorProgram) == 0x24000,
            "0x024000 w obu", $"{Physical(M68kFunctionCode.SupervisorData):X6}, {Physical(M68kFunctionCode.SupervisorProgram):X6}");
        yield return DemoCheck.True("Program i dane użytkownika używają tego samego kontekstu (SEG2, SEG1) = 3",
            Physical(M68kFunctionCode.UserProgram) == 0x84000 && Physical(M68kFunctionCode.UserData) == 0x84000,
            "0x084000 w obu", $"{Physical(M68kFunctionCode.UserProgram):X6}, {Physical(M68kFunctionCode.UserData):X6}");

        SelectContext(mmu, 1);
        yield return DemoCheck.True("SEG1 = 1 i SEG2 = 0 to kontekst 1", Physical(M68kFunctionCode.UserData) == 0x44000,
            "0x044000", $"{Physical(M68kFunctionCode.UserData):X6}");
        SelectContext(mmu, 2);
        yield return DemoCheck.True("SEG1 = 0 i SEG2 = 1 to kontekst 2", Physical(M68kFunctionCode.UserData) == 0x64000,
            "0x064000", $"{Physical(M68kFunctionCode.UserData):X6}");

        mmu.SetSetup(true);
        yield return DemoCheck.True("Tryb SETUP: wszystkie kody funkcji idą przez kontekst 0",
            Physical(M68kFunctionCode.UserProgram) == 0x24000 && Physical(M68kFunctionCode.UserData) == 0x24000,
            "0x024000 dla użytkownika", $"{Physical(M68kFunctionCode.UserProgram):X6}, {Physical(M68kFunctionCode.UserData):X6}");

        mmu.SetSegment1Context(7);
        mmu.SetSegment2Context(0xFD);
        yield return DemoCheck.True("Każdy przerzutnik ma jeden bit (7 → 1, 0xFD → 1), więc kontekst to 3",
            mmu.Segment1Context == 1 && mmu.Segment2Context == 1 && mmu.Context == 3, "3",
            $"{mmu.Segment1Context.ToString(CultureInfo.InvariantCulture)} i {mmu.Segment2Context.ToString(CultureInfo.InvariantCulture)}, kontekst {mmu.Context}");
    }
}
