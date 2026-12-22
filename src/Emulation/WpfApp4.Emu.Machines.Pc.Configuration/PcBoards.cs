using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>
/// Płyty IBM PC/XT/AT, PS/2 i generic 386: sekcja <c>board</c> z <c>machines/pc/*/machine.json</c> (wpf-app), przepisana do kodu
/// (bez pliku JSON). Nazwy wyświetlane to literały (nazwy własne), klucze parametrów i opcji to klucze resx <c>Pc_Param_*</c> / <c>Pc_Opt_*</c>.
/// </summary>
public static class PcBoards
{
    public const string Ibm5150Key = "ibm-pc-5150";
    public const string Ibm5160Key = "ibm-pc-5160";
    public const string Ibm5170Key = "ibm-pc-5170";
    public const string Atlas286Bios = "atlas286";
    public const string Generic386Key = "generic-pc-386";
    public const string Generic486Key = "generic-pc-486";
    public const string Ps2Model25Key = "ibm-ps2-25";
    public const string Ps2Model30Key = "ibm-ps2-30";
    public const string Ps2Model30286Key = "ibm-ps2-30-286";
    public const string Ps2Model50Key = "ibm-ps2-50";
    public const string Ps2Model60Key = "ibm-ps2-60";

    public static readonly BoardSpec Ibm5150 = new("ibm-pc-5150", "IBM PC 5150",
        [new("slot1", SlotBus.Isa8, "Gniazdo 1"), new("slot2", SlotBus.Isa8, "Gniazdo 2"), new("slot3", SlotBus.Isa8, "Gniazdo 3"), new("slot4", SlotBus.Isa8, "Gniazdo 4"), new("slot5", SlotBus.Isa8, "Gniazdo 5")],
        [64, 128, 192, 256, 320, 384, 448, 512, 576, 640], 640, [4772727, 6000000, 7159090, 8000000, 10000000, 12000000], 4772727L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("8088", "Pc_Opt_Cpu8088"), new("8086", "Pc_Opt_Cpu8086")], "8088", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosGlabios")], "", Group: "advanced", Files: new("ibm-pc-5150", "*.rom", 8192))
        ],
        Planar: [],
        Timing: new(ExactPrefetch: true, DramRefresh: new(Enabled: true, StealClocks: 4), CgaWaitStates: new("slots", 5.8125)),
        Onboard: ["coprocessor", "virtmouse", "cassette", "exacttiming"]);

    public static readonly BoardSpec Ibm5160 = new("ibm-pc-5160", "IBM PC/XT 5160",
        [new("slot1", SlotBus.Isa8, "Gniazdo 1"), new("slot2", SlotBus.Isa8, "Gniazdo 2"), new("slot3", SlotBus.Isa8, "Gniazdo 3"), new("slot4", SlotBus.Isa8, "Gniazdo 4"), new("slot5", SlotBus.Isa8, "Gniazdo 5"), new("slot6", SlotBus.Isa8, "Gniazdo 6"), new("slot7", SlotBus.Isa8, "Gniazdo 7"), new("slot8", SlotBus.Isa8, "Gniazdo 8")],
        [64, 128, 192, 256, 320, 384, 448, 512, 576, 640], 640, [4772727], 4772727L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("8088", "Pc_Opt_Cpu8088"), new("8086", "Pc_Opt_Cpu8086")], "8088", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosGlabios")], "", Group: "advanced", Files: new("ibm-pc-5150", "*.rom", 8192))
        ],
        Planar: [],
        Timing: new(ExactPrefetch: true, DramRefresh: new(Enabled: true, StealClocks: 4), CgaWaitStates: new("slots", 5.8125)),
        Onboard: ["coprocessor", "virtmouse", "cassette", "exacttiming"]);

    public static readonly BoardSpec Ibm5170 = new("ibm-pc-5170", "IBM PC/AT 5170",
        [new("slot1", SlotBus.Isa16, "Gniazdo 1"), new("slot2", SlotBus.Isa16, "Gniazdo 2"), new("slot3", SlotBus.Isa16, "Gniazdo 3"), new("slot4", SlotBus.Isa16, "Gniazdo 4"), new("slot5", SlotBus.Isa16, "Gniazdo 5"), new("slot6", SlotBus.Isa16, "Gniazdo 6"), new("slot7", SlotBus.Isa8, "Gniazdo 7"), new("slot8", SlotBus.Isa8, "Gniazdo 8")],
        [512, 640, 1024, 2048, 3072, 4096, 8192, 16384], 2048, [6000000, 8000000], 6000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80286", "Pc_Opt_Cpu80286")], "80286", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosAt5170"), new(Atlas286Bios, "Pc_Opt_BiosAtlas286")], "", Group: "advanced", Files: new("ibm-pc-at-5170", "*.rom", 65536))
        ],
        Planar: [],
        Timing: new(ExactPrefetch: false, DramRefresh: new(Enabled: false, StealClocks: 4), CgaWaitStates: new("off", 0)),
        Onboard: ["coprocessor", "ps2mouse", "virtmouse", "cassette", "exacttiming"]);

    public static readonly BoardSpec Generic386 = new("generic-pc-386", "Generic PC 386",
        [new("slot1", SlotBus.Isa16, "Gniazdo ISA 16-bit 1"), new("slot2", SlotBus.Isa16, "Gniazdo ISA 16-bit 2"), new("slot3", SlotBus.Isa16, "Gniazdo ISA 16-bit 3"), new("slot4", SlotBus.Isa16, "Gniazdo ISA 16-bit 4"), new("slot5", SlotBus.Isa16, "Gniazdo ISA 16-bit 5"), new("slot6", SlotBus.Isa16, "Gniazdo ISA 16-bit 6"), new("slot7", SlotBus.Isa16, "Gniazdo ISA 16-bit 7"), new("slot8", SlotBus.Isa16, "Gniazdo ISA 16-bit 8")],
        [1024, 4096, 8192, 16384, 32768, 65536], 16384, [20000000], 20000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80386", "Pc_Opt_Cpu80386")], "80386"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosBochs386")], "", Files: new("ibm-pc-386", "BIOS-bochs-legacy.bin", 65536))
        ],
        Planar: [],
        Timing: null,
        Onboard: ["coprocessor", "ps2mouse", "virtmouse"]);

    public static readonly BoardSpec Generic486 = Generic386 with
    {
        Key = Generic486Key,
        DisplayName = "Generic PC 486",
        RamKb = [4096, 8192, 16384, 32768, 65536],
        DefaultRamKb = 16384,
        ClocksHz = [25000000, 33000000, 50000000, 66000000],
        DefaultClockHz = 33000000L,
        Parameters = [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80486dx", "Pc_Opt_Cpu80486Dx"), new("80486sx", "Pc_Opt_Cpu80486Sx"), new("80486dx2", "Pc_Opt_Cpu80486Dx2")], "80486dx"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosBochs386")], "", Files: new("ibm-pc-386", "BIOS-bochs-legacy.bin", 65536))
        ]
    };

    public static readonly BoardSpec Ps2Model25 = new("ibm-ps2-25", "IBM PS/2 Model 25 (8525)",
        [new("slot1", SlotBus.Isa8, "Gniazdo 1"), new("slot2", SlotBus.Isa8, "Gniazdo 2")],
        [512, 640], 640, [8000000], 8000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("8086", "Pc_Opt_Cpu8086")], "8086", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosGlabios")], "", Group: "advanced", Files: new("ibm-pc-5150", "*.rom", 8192))
        ],
        Planar: ["mcga", "planar-fdc", "planar-hdc", "planar-serial", "planar-parallel"],
        Timing: new(ExactPrefetch: true, DramRefresh: new(Enabled: true, StealClocks: 4), CgaWaitStates: new("off", 0)),
        Onboard: ["coprocessor", "virtmouse"]);

    public static readonly BoardSpec Ps2Model30 = new("ibm-ps2-30", "IBM PS/2 Model 30 (8530)",
        [new("slot1", SlotBus.Isa8, "Gniazdo 1"), new("slot2", SlotBus.Isa8, "Gniazdo 2"), new("slot3", SlotBus.Isa8, "Gniazdo 3")],
        [512, 640], 640, [8000000], 8000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("8086", "Pc_Opt_Cpu8086")], "8086", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosGlabios")], "", Group: "advanced", Files: new("ibm-pc-5150", "*.rom", 8192))
        ],
        Planar: ["mcga", "planar-fdc", "planar-hdc", "planar-serial", "planar-parallel"],
        Timing: new(ExactPrefetch: true, DramRefresh: new(Enabled: true, StealClocks: 4), CgaWaitStates: new("off", 0)),
        Onboard: ["coprocessor", "virtmouse"]);

    public static readonly BoardSpec Ps2Model30286 = new("ibm-ps2-30-286", "IBM PS/2 Model 30 286 (8530)",
        [new("slot1", SlotBus.Isa16, "Gniazdo 1"), new("slot2", SlotBus.Isa16, "Gniazdo 2"), new("slot3", SlotBus.Isa16, "Gniazdo 3")],
        [512, 1024, 2048, 3072, 4096], 1024, [10000000], 10000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80286", "Pc_Opt_Cpu80286")], "80286", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosAt")], "", Group: "advanced", Files: new("ibm-pc-at-5170", "*.rom", 65536))
        ],
        Planar: ["planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
        Timing: null,
        Onboard: ["coprocessor", "virtmouse"]);

    public static readonly BoardSpec Ps2Model50 = new("ibm-ps2-50", "IBM PS/2 Model 50 (8550)",
        [new("slot1", SlotBus.Mca, "Gniazdo MCA 1"), new("slot2", SlotBus.Mca, "Gniazdo MCA 2"), new("slot3", SlotBus.Mca, "Gniazdo MCA 3"), new("slot4", SlotBus.Mca, "Gniazdo MCA 4")],
        [1024, 2048, 3072, 4096, 5120, 6144, 7168], 1024, [10000000], 10000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80286", "Pc_Opt_Cpu80286")], "80286", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosAt")], "", Group: "advanced", Files: new("ibm-pc-at-5170", "*.rom", 65536))
        ],
        Planar: ["planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
        Timing: null,
        Onboard: ["coprocessor", "virtmouse"]);

    public static readonly BoardSpec Ps2Model60 = new("ibm-ps2-60", "IBM PS/2 Model 60 (8560)",
        [new("slot1", SlotBus.Mca, "Gniazdo MCA 1"), new("slot2", SlotBus.Mca, "Gniazdo MCA 2"), new("slot3", SlotBus.Mca, "Gniazdo MCA 3"), new("slot4", SlotBus.Mca, "Gniazdo MCA 4"), new("slot5", SlotBus.Mca, "Gniazdo MCA 5"), new("slot6", SlotBus.Mca, "Gniazdo MCA 6"), new("slot7", SlotBus.Mca, "Gniazdo MCA 7"), new("slot8", SlotBus.Mca, "Gniazdo MCA 8")],
        [1024, 2048, 3072, 4096, 5120, 6144, 7168, 8192, 12288, 15360], 1024, [10000000], 10000000L,
        Parameters: [
            new("cpu", "Pc_Param_Cpu", ParameterKind.Model, [new("80286", "Pc_Opt_Cpu80286")], "80286", Group: "general"),
            new("bios", "Pc_Param_Bios", ParameterKind.Choice, [new("", "Pc_Opt_BiosAt")], "", Group: "advanced", Files: new("ibm-pc-at-5170", "*.rom", 65536))
        ],
        Planar: ["planar-vga", "planar-fdc-144", "planar-hdc-at", "planar-serial", "planar-parallel"],
        Timing: null,
        Onboard: ["coprocessor", "virtmouse"]);

    /// <summary>Płyty z magistralą ISA (XT, AT, generic 386): karty ISA 8-bit i 16-bit.</summary>
    public static readonly IReadOnlyList<string> IsaBoards = [Ibm5150Key, Ibm5160Key, Ibm5170Key, Generic386Key, Generic486Key];

    public static readonly IReadOnlyList<string> XtBoards = [Ibm5150Key, Ibm5160Key];

    public static readonly IReadOnlyList<string> XtAtBoards = [Ibm5150Key, Ibm5160Key, Ibm5170Key];

    public static readonly IReadOnlyList<string> AtAndGenericBoards = [Ibm5170Key, Generic386Key, Generic486Key];

    /// <summary>PS/2 model 25 i 30 (płyta XT): planar MCGA i kontrolery 720 KB, bez wyjątków ISA.</summary>
    public static readonly IReadOnlyList<string> Ps2XtBoards = [Ps2Model25Key, Ps2Model30Key];

    /// <summary>PS/2 model 30 286, 50 i 60 (płyta AT): planar VGA i kontrolery 1,44 MB.</summary>
    public static readonly IReadOnlyList<string> Ps2AtBoards = [Ps2Model30286Key, Ps2Model50Key, Ps2Model60Key];

    /// <summary>PS/2 z gniazdami ISA (25, 30, 30 286): karty dźwięku z ISA.</summary>
    public static readonly IReadOnlyList<string> Ps2IsaBoards = [Ps2Model25Key, Ps2Model30Key, Ps2Model30286Key];

    public static readonly IReadOnlyList<string> Ps2Boards = [Ps2Model25Key, Ps2Model30Key, Ps2Model30286Key, Ps2Model50Key, Ps2Model60Key];

    public static IReadOnlyList<BoardSpec> All { get; } = [Ibm5150, Ibm5160, Ibm5170, Generic386, Generic486, Ps2Model25, Ps2Model30, Ps2Model30286, Ps2Model50, Ps2Model60];
}
