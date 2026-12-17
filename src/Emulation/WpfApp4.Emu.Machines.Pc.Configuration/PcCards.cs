using System.Globalization;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Configuration;

/// <summary>
/// Katalog kart i elementów płyty PC (z wpf-app <c>ComponentCatalog.cs:64-252</c>). Dane, bez CPU i ROM-ów.
/// <c>Caption</c>, <c>Description</c> i <c>JumperSpec.Label</c> to klucze resx (<c>Pc_*</c>); <c>OriginalName</c>, kody i id to literały.
/// <c>Boards</c> to jawne listy zgodne z tabelą wykluczeń wpf-app (test <c>CompatibleWith_MatchesWpfAppExclusionTable</c>).
/// Zworki dokładają zasoby wybranej opcji (<see cref="PlacedSettings.Claims"/>); stałe zasoby są w <c>Resources</c>.
/// </summary>
public static class PcCards
{
    private static readonly IReadOnlyList<string> Everywhere = [.. PcBoards.All.Select(board => board.Key)];
    private static readonly IReadOnlyList<string> IsaAndPs2Isa = [.. PcBoards.IsaBoards, .. PcBoards.Ps2IsaBoards];

    private static readonly IReadOnlyList<AttachmentPointSpec> FloppyPoints =
        [new("driveA", AttachmentKinds.Floppy, "Stacja A:"), new("driveB", AttachmentKinds.Floppy, "Stacja B:")];

    /// <summary>Kontroler GLaDISK przyjmuje tylko stacje 3,5 cala 1,44 MB.</summary>
    private static readonly IReadOnlyList<AttachmentPointSpec> GlaDiskFloppyPoints =
    [
        new("driveA", AttachmentKinds.Floppy, "Stacja A:", [AttachmentIds.Floppy35144]),
        new("driveB", AttachmentKinds.Floppy, "Stacja B:", [AttachmentIds.Floppy35144]),
    ];

    /// <summary>Wbudowany kontroler PS/2 (1 MB): stacje 3,5 cala 720 KB.</summary>
    private static readonly IReadOnlyList<AttachmentPointSpec> PlanarFloppy35720Points =
    [
        new("driveA", AttachmentKinds.Floppy, "Stacja A:", [AttachmentIds.Floppy35720]),
        new("driveB", AttachmentKinds.Floppy, "Stacja B:", [AttachmentIds.Floppy35720]),
    ];

    /// <summary>Wbudowany kontroler PS/2 (1,44 MB): stacje 3,5 cala 720 KB i 1,44 MB.</summary>
    private static readonly IReadOnlyList<AttachmentPointSpec> PlanarFloppy35144Points =
    [
        new("driveA", AttachmentKinds.Floppy, "Stacja A:", [AttachmentIds.Floppy35144, AttachmentIds.Floppy35720]),
        new("driveB", AttachmentKinds.Floppy, "Stacja B:", [AttachmentIds.Floppy35144, AttachmentIds.Floppy35720]),
    ];

    private static JumperOption Port(int address, string label, int ioEnd, int irq) =>
        new($"0x{address:X}", label, new(Io: [new(address, ioEnd)], Irq: irq));

    private static JumperOption IoOnly(int address, string label, int ioEnd) =>
        new($"0x{address:X}", label, new(Io: [new(address, ioEnd)]));

    private static JumperOption Irq(int line) =>
        new(line.ToString(CultureInfo.InvariantCulture), $"IRQ {line}", new(Irq: line));

    private static JumperOption Dma(int channel) =>
        new(channel.ToString(CultureInfo.InvariantCulture), $"DMA {channel}", new(Dma: channel));

    /// <summary>Okno option ROM-u dysku XT-IDE: 8 KiB od adresu.</summary>
    private static JumperOption RomWindow(int address) =>
        new($"0x{address:X}", $"{address:X5}h", new(Memory: [new(address, address + 0x1FFF)]));

    public static readonly ComponentDescriptor Coprocessor = new(
        Id: "coprocessor", Category: ComponentCategory.Coprocessor, Code: "8087",
        Caption: "Pc_Card_Coprocessor", Description: "Pc_Card_Coprocessor_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: Everywhere, Requires: []);

    public static readonly ComponentDescriptor Ps2Mouse = new(
        Id: "ps2mouse", Category: ComponentCategory.Misc, Code: "PS/2",
        Caption: "Pc_Card_Ps2Mouse", Description: "Pc_Card_Ps2Mouse_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: [PcBoards.Generic386Key, PcBoards.Generic486Key, PcBoards.Ibm5170Key], Requires: [],
        Resources: new(Irq: 12), OriginalName: "PS/2 Mouse (8042 auxiliary port)");

    public static readonly ComponentDescriptor VirtMouse = new(
        Id: PcTileIds.VirtMouse, Category: ComponentCategory.Misc, Code: "VMOUSE",
        Caption: "Pc_Card_VirtMouse", Description: "Pc_Card_VirtMouse_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: Everywhere, Requires: [],
        Resources: new(Io: [new(0x310, 0x317)], Irq: 12), OriginalName: "Virtual Absolute Mouse (310h, IRQ 12)");

    public static readonly ComponentDescriptor Cassette = new(
        Id: "cassette", Category: ComponentCategory.Storage, Code: "CAS",
        Caption: "Pc_Card_Cassette", Description: "Pc_Card_Cassette_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: []);

    public static readonly ComponentDescriptor ExactTiming = new(
        Id: "exacttiming", Category: ComponentCategory.Timing, Code: "8088+",
        Caption: "Pc_Card_ExactTiming", Description: "Pc_Card_ExactTiming_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: []);

    public static readonly ComponentDescriptor Cga = new(
        Id: CardIds.Cga, Category: ComponentCategory.Video, Code: "CGA",
        Caption: "Pc_Card_Cga", Description: "Pc_Card_Cga_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: "video", Boards: PcBoards.IsaBoards, Requires: [],
        Resources: new(Io: [new(0x3D0, 0x3DF)], Memory: [new(0xB8000, 0xBFFFF)]), OriginalName: "IBM Color/Graphics Monitor Adapter");

    public static readonly ComponentDescriptor Mda = new(
        Id: CardIds.Mda, Category: ComponentCategory.Video, Code: "MDA",
        Caption: "Pc_Card_Mda", Description: "Pc_Card_Mda_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: "video", Boards: PcBoards.XtAtBoards, Requires: [],
        Resources: new(Io: [new(0x3B0, 0x3BF)], Memory: [new(0xB0000, 0xB0FFF)]), OriginalName: "IBM Monochrome Display Adapter");

    public static readonly ComponentDescriptor Hercules = new(
        Id: CardIds.Hercules, Category: ComponentCategory.Video, Code: "HGC",
        Caption: "Pc_Card_Hercules", Description: "Pc_Card_Hercules_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: "video", Boards: PcBoards.XtAtBoards, Requires: [],
        Resources: new(Io: [new(0x3B0, 0x3BF)], Memory: [new(0xB0000, 0xB7FFF)]), OriginalName: "Hercules Graphics Card");

    public static readonly ComponentDescriptor Ega = new(
        Id: CardIds.Ega, Category: ComponentCategory.Video, Code: "EGA",
        Caption: "Pc_Card_Ega", Description: "Pc_Card_Ega_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: "video", Boards: PcBoards.IsaBoards, Requires: [],
        Resources: new(
            Io: [new(0x3C0, 0x3CF), new(0x3B4, 0x3B5), new(0x3BA, 0x3BA), new(0x3D4, 0x3D5), new(0x3DA, 0x3DA)],
            Memory: [new(0xA0000, 0xBFFFF), new(0xC0000, 0xC3FFF)]),
        OriginalName: "IBM Enhanced Graphics Adapter");

    public static readonly ComponentDescriptor Vga = new(
        Id: CardIds.Vga, Category: ComponentCategory.Video, Code: "VGA",
        Caption: "Pc_Card_Vga", Description: "Pc_Card_Vga_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: "video", Boards: PcBoards.IsaBoards, Requires: [],
        Resources: new(Io: [new(0x3B0, 0x3DF)], Memory: [new(0xA0000, 0xBFFFF), new(0xC0000, 0xC95FF)]),
        OriginalName: "IBM Video Graphics Array");

    public static readonly ComponentDescriptor AdLib = new(
        Id: CardIds.AdLib, Category: ComponentCategory.Sound, Code: "ADL",
        Caption: "Pc_Card_AdLib", Description: "Pc_Card_AdLib_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: IsaAndPs2Isa, Requires: [],
        Resources: new(Io: [new(0x388, 0x389)]), OriginalName: "AdLib Music Synthesizer Card");

    public static readonly ComponentDescriptor SoundBlaster = new(
        Id: CardIds.SoundBlaster, Category: ComponentCategory.Sound, Code: "SB",
        Caption: "Pc_Card_Sb", Description: "Pc_Card_Sb_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: IsaAndPs2Isa, Requires: [],
        OriginalName: "Sound Blaster 2.0",
        // Zworki jak na karcie (domyślnie 220h, IRQ 7, DMA 1): wpf-app ComponentCatalog.cs:236-241.
        Jumpers:
        [
            new("port", "Pc_Jumper_Port", [IoOnly(0x220, "220h", 0x22F), IoOnly(0x240, "240h", 0x24F)], "0x220"),
            new("irq", "Pc_Jumper_Irq", [Irq(2), Irq(3), Irq(5), Irq(7)], "7"),
            new("dma", "Pc_Jumper_Dma", [Dma(0), Dma(1), Dma(3)], "1"),
        ]);

    public static readonly ComponentDescriptor SoundBlaster16 = new(
        Id: CardIds.SoundBlaster16, Category: ComponentCategory.Sound, Code: "SB16",
        Caption: "Pc_Card_Sb16", Description: "Pc_Card_Sb16_Desc",
        RequiredBus: SlotBus.Isa16, ExclusiveGroup: null,
        Boards: [.. PcBoards.AtAndGenericBoards, PcBoards.Ps2Model30286Key], Requires: [],
        OriginalName: "Sound Blaster 16",
        Jumpers:
        [
            new("port", "Pc_Jumper_Port", [IoOnly(0x220, "220h", 0x22F), IoOnly(0x240, "240h", 0x24F)], "0x220"),
            new("irq", "Pc_Jumper_Irq", [Irq(2), Irq(5), Irq(7), Irq(10)], "7"),
            new("dma", "Pc_Jumper_Dma", [Dma(0), Dma(1), Dma(3)], "1"),
            new("dma16", "Pc_Jumper_Dma16", [Dma(5), Dma(6), Dma(7)], "5"),
        ]);

    public static readonly ComponentDescriptor Fdc = new(
        Id: CardIds.Fdc, Category: ComponentCategory.Floppy, Code: "FDC",
        Caption: "Pc_Card_Fdc", Description: "Pc_Card_Fdc_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.XtBoards, Requires: [],
        AttachmentPoints: FloppyPoints, Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        OriginalName: "IBM Diskette Drive Adapter");

    public static readonly ComponentDescriptor FdcAt = new(
        Id: CardIds.FdcAt, Category: ComponentCategory.Floppy, Code: "AT FD",
        Caption: "Pc_Card_FdcAt", Description: "Pc_Card_FdcAt_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.XtAtBoards, Requires: [],
        AttachmentPoints: FloppyPoints, Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        OriginalName: "Kontroler dyskietek zgodny z AT");

    public static readonly ComponentDescriptor FdcGlaDisk = new(
        Id: CardIds.FdcGlaDisk, Category: ComponentCategory.Floppy, Code: "GLaD",
        Caption: "Pc_Card_GlaDisk", Description: "Pc_Card_GlaDisk_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.XtBoards, Requires: [],
        AttachmentPoints: GlaDiskFloppyPoints, Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        OriginalName: "GLaDISK");

    public static readonly ComponentDescriptor Hdc = new(
        Id: CardIds.Hdc, Category: ComponentCategory.Storage, Code: "XT-IDE",
        Caption: "Pc_Card_Hdc", Description: "Pc_Card_Hdc_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.XtBoards, Requires: [],
        AttachmentPoints: [new("hd0", AttachmentKinds.HardDisk, "C:"), new("hd1", AttachmentKinds.HardDisk, "D:")],
        // Porty 300h-30Fh i 506h (rejestr sterujący) jak w schemacie wpf-app; okno option ROM-u to zworka "rom" (8 KiB); domyślnie CA000h, bo BIOS VGA zajmuje C0000-C95FF (C8000h dawało memory-overlap).
        Resources: new(Io: [new(0x300, 0x30F), new(0x506, 0x506)]),
        Jumpers:
        [
            new("rom", "Pc_Jumper_Rom",
                [RomWindow(0xC8000), RomWindow(0xCA000), RomWindow(0xCC000), RomWindow(0xCE000), RomWindow(0xD0000), RomWindow(0xE0000)],
                "0xCA000"),
        ],
        OriginalName: "Fixed Disk Controller (XT-IDE)");

    public static readonly ComponentDescriptor FdcHdcAt = new(
        Id: CardIds.FdcHdcAt, Category: ComponentCategory.Storage, Code: "AT HD",
        Caption: "Pc_Card_FdcHdcAt", Description: "Pc_Card_FdcHdcAt_Desc",
        RequiredBus: SlotBus.Isa16, ExclusiveGroup: null, Boards: PcBoards.AtAndGenericBoards, Requires: [],
        AttachmentPoints:
        [
            new("driveA", AttachmentKinds.Floppy, "Stacja A:"), new("driveB", AttachmentKinds.Floppy, "Stacja B:"),
            new("hd0", AttachmentKinds.HardDisk, "C:"), new("hd1", AttachmentKinds.HardDisk, "D:"), new("cd0", AttachmentKinds.CdRom, "CD:"),
        ],
        Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        Jumpers:
        [
            new("hdc-irq", "Pc_Jumper_HdcIrq",
                [new("14", "IRQ14, porty 1F0h–1F7h i 3F6h (stałe)", new(Io: [new(0x1F0, 0x1F7), new(0x3F6, 0x3F6)], Irq: 14))], "14"),
        ],
        OriginalName: "IBM Fixed Disk and Diskette Drive Adapter");

    public static readonly ComponentDescriptor Serial = new(
        Id: CardIds.Serial, Category: ComponentCategory.Serial, Code: "COM",
        Caption: "Pc_Card_Serial", Description: "Pc_Card_Serial_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: [],
        AttachmentPoints: [new("port", AttachmentKinds.Serial, "COM")],
        Jumpers:
        [
            new("port", "Pc_Jumper_Address",
                [Port(0x3F8, "COM1 (3F8h, IRQ4)", 0x3FF, 4), Port(0x2F8, "COM2 (2F8h, IRQ3)", 0x2FF, 3),
                 Port(0x3E8, "COM3 (3E8h, IRQ4)", 0x3EF, 4), Port(0x2E8, "COM4 (2E8h, IRQ3)", 0x2EF, 3)], "0x3F8"),
        ],
        OriginalName: "IBM Asynchronous Communications Adapter",
        MaxInstances: 2);

    public static readonly ComponentDescriptor Parallel = new(
        Id: CardIds.Parallel, Category: ComponentCategory.Parallel, Code: "LPT",
        Caption: "Pc_Card_Parallel", Description: "Pc_Card_Parallel_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: [],
        AttachmentPoints: [new("port", AttachmentKinds.Parallel, "LPT")],
        Jumpers:
        [
            new("port", "Pc_Jumper_Address",
                [Port(0x378, "LPT1 (378h, IRQ7)", 0x37A, 7), Port(0x278, "LPT2 (278h, IRQ5)", 0x27A, 5)], "0x378"),
        ],
        OriginalName: "IBM Printer Adapter");

    public static readonly ComponentDescriptor MultiIo = new(
        Id: CardIds.MultiIo, Category: ComponentCategory.Misc, Code: "I/O",
        Caption: "Pc_Card_MultiIo", Description: "Pc_Card_MultiIo_Desc",
        RequiredBus: SlotBus.Isa8, ExclusiveGroup: null, Boards: PcBoards.IsaBoards, Requires: [],
        AttachmentPoints:
        [
            new("com", AttachmentKinds.Serial, "COM"), new("lpt", AttachmentKinds.Parallel, "LPT"), new("game", AttachmentKinds.Game, "Gry"),
        ],
        Resources: new(Io: [new(0x200, 0x207)]),
        Jumpers:
        [
            new("com.port", "Pc_Jumper_ComPort",
                [Port(0x3F8, "COM1 (3F8h, IRQ4)", 0x3FF, 4), Port(0x2F8, "COM2 (2F8h, IRQ3)", 0x2FF, 3)], "0x3F8"),
            new("lpt.port", "Pc_Jumper_LptPort",
                [Port(0x378, "LPT1 (378h, IRQ7)", 0x37A, 7), Port(0x278, "LPT2 (278h, IRQ5)", 0x27A, 5)], "0x378"),
        ],
        OriginalName: "Karta wielofunkcyjna");

    public static readonly ComponentDescriptor Ne2000 = new(
        Id: CardIds.Ne2000, Category: ComponentCategory.Network, Code: "ETH",
        Caption: "Pc_Card_Ne2000", Description: "Pc_Card_Ne2000_Desc",
        RequiredBus: SlotBus.Isa16, ExclusiveGroup: null,
        Boards: [PcBoards.Ibm5170Key, PcBoards.Generic386Key, PcBoards.Generic486Key, PcBoards.Ps2Model30286Key], Requires: [],
        AttachmentPoints: [new("lan", AttachmentKinds.Network, "Sieć")],
        Jumpers:
        [
            new("port", "Pc_Jumper_BaseIo",
                [IoOnly(0x300, "300h–31Fh", 0x31F), IoOnly(0x320, "320h–33Fh", 0x33F), IoOnly(0x340, "340h–35Fh", 0x35F), IoOnly(0x360, "360h–37Fh", 0x37F)],
                "0x300"),
            new("irq", "Pc_Jumper_Irq", [Irq(3), Irq(9), Irq(10), Irq(11), Irq(12)], "10"),
        ],
        OriginalName: "Novell / Eagle NE2000 (16-bit ISA Ethernet)");

    // Elementy wbudowane PS/2: bez gniazda, tylko na wskazanych płytach.

    public static readonly ComponentDescriptor Mcga = new(
        Id: CardIds.Mcga, Category: ComponentCategory.Video, Code: "MCGA",
        Caption: "Pc_Card_Mcga", Description: "Pc_Card_Mcga_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2XtBoards, Requires: [],
        Resources: new(Io: [new(0x3C6, 0x3C9), new(0x3D0, 0x3DF)], Memory: [new(0xA0000, 0xAFFFF), new(0xB8000, 0xBFFFF), new(0xC0000, 0xC1FFF)]),
        OriginalName: "MCGA (na płycie)");

    public static readonly ComponentDescriptor PlanarFdc = new(
        Id: CardIds.PlanarFdc, Category: ComponentCategory.Floppy, Code: "FDC",
        Caption: "Pc_Card_PlanarFdc", Description: "Pc_Card_PlanarFdc_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2XtBoards, Requires: [],
        AttachmentPoints: PlanarFloppy35720Points, Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        OriginalName: "Kontroler dyskietek 3,5\" (planar)");

    public static readonly ComponentDescriptor PlanarHdc = new(
        Id: CardIds.PlanarHdc, Category: ComponentCategory.Storage, Code: "HDC",
        Caption: "Pc_Card_PlanarHdc", Description: "Pc_Card_PlanarHdc_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2XtBoards, Requires: [],
        AttachmentPoints: [new("hd0", AttachmentKinds.HardDisk, "C:")], Resources: new(Io: [new(0x300, 0x30F)]),
        OriginalName: "Kontroler dysku (planar, XT-IDE)");

    public static readonly ComponentDescriptor PlanarVga = new(
        Id: CardIds.PlanarVga, Category: ComponentCategory.Video, Code: "VGA",
        Caption: "Pc_Card_PlanarVga", Description: "Pc_Card_PlanarVga_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2AtBoards, Requires: [],
        Resources: new(Io: [new(0x3B0, 0x3DF)], Memory: [new(0xA0000, 0xBFFFF), new(0xC0000, 0xC95FF)]),
        OriginalName: "VGA (na płycie)");

    public static readonly ComponentDescriptor PlanarFdc144 = new(
        Id: CardIds.PlanarFdc144, Category: ComponentCategory.Floppy, Code: "FDC",
        Caption: "Pc_Card_PlanarFdc144", Description: "Pc_Card_PlanarFdc144_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2AtBoards, Requires: [],
        AttachmentPoints: PlanarFloppy35144Points, Resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
        OriginalName: "Kontroler dyskietek 3,5\" 1,44 MB (planar)");

    public static readonly ComponentDescriptor PlanarHdcAt = new(
        Id: CardIds.PlanarHdcAt, Category: ComponentCategory.Storage, Code: "HDC",
        Caption: "Pc_Card_PlanarHdcAt", Description: "Pc_Card_PlanarHdcAt_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2AtBoards, Requires: [],
        AttachmentPoints: [new("hd0", AttachmentKinds.HardDisk, "C:")], Resources: new(Io: [new(0x1F0, 0x1F7)], Irq: 14),
        OriginalName: "Kontroler dysku AT (planar)");

    public static readonly ComponentDescriptor PlanarSerial = new(
        Id: CardIds.PlanarSerial, Category: ComponentCategory.Serial, Code: "COM1",
        Caption: "Pc_Card_PlanarSerial", Description: "Pc_Card_PlanarSerial_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2Boards, Requires: [],
        AttachmentPoints: [new("port", AttachmentKinds.Serial, "COM1")], Resources: new(Io: [new(0x3F8, 0x3FF)], Irq: 4),
        OriginalName: "Port szeregowy COM1 (planar)");

    public static readonly ComponentDescriptor PlanarParallel = new(
        Id: CardIds.PlanarParallel, Category: ComponentCategory.Parallel, Code: "LPT1",
        Caption: "Pc_Card_PlanarParallel", Description: "Pc_Card_PlanarParallel_Desc",
        RequiredBus: null, ExclusiveGroup: null, Boards: PcBoards.Ps2Boards, Requires: [],
        AttachmentPoints: [new("port", AttachmentKinds.Parallel, "LPT1")], Resources: new(Io: [new(0x378, 0x37A)], Irq: 7),
        OriginalName: "Port równoległy LPT1 (planar)");

    /// <summary>Wszystkie elementy katalogu (karty i planar) w kolejności wpf-app.</summary>
    public static IReadOnlyList<ComponentDescriptor> All { get; } =
    [
        Coprocessor, Ps2Mouse, VirtMouse, Cassette, ExactTiming, Cga, Mda, Hercules, Ega, Vga, AdLib, SoundBlaster, SoundBlaster16, Fdc, FdcAt, FdcGlaDisk, Hdc,
        FdcHdcAt, Serial, Parallel, MultiIo, Ne2000, Mcga, PlanarFdc, PlanarHdc, PlanarVga, PlanarFdc144, PlanarHdcAt, PlanarSerial,
        PlanarParallel,
    ];
}
