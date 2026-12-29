using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaChipset
{
    Ocs = 0,
    Ecs = 1,
    Aga = 2
}

public sealed record AmigaPortInfo(string Id, string LabelKey, bool IsAvailable, string? DetailKey = null);

public sealed record AmigaProfile(string Id, string DisplayNameKey, int SlowRamBytes, int CpuClockHz,
    int ChipRamSize = AmigaProfile.ChipRamBytes, AmigaChipset Chipset = AmigaChipset.Ocs, bool HasRtc = false,
    bool HasIde = false, M68kCpuModel CpuModel = M68kCpuModel.Mc68000, bool HasPcmcia = false,
    int BuiltInFloppyDrives = 1, string? DefaultHdfPath = null, int FastRam32Bytes = 0,
    bool HasScsi = false, bool HasRamsey = false, bool HasA2091 = false)
{
    public bool HasHdd => HasIde || HasScsi || HasA2091;
    public const int ChipsetClockHz = 7_093_790;
    public const int ChipRamBytes = 512 * 1024;
    public const int LinesPerFrame = 312;
    public const int LinesPerLongFrame = 313;
    public const int CpuCyclesPerLine = 454;
    /// <summary>HiRes dots; a LoRes pixel fills two of them.</summary>
    public const int Width = 640;
    /// <summary>Frame rows: two per picture line, so an interlaced picture keeps its shape.</summary>
    public const int Height = 512;
    /// <summary>Picture lines of the standard PAL display window ($2C to $12B).</summary>
    public const int PictureLines = 256;
    /// <summary>Beam line of the first picture row: the standard PAL display window starts at $2C.</summary>
    public const int FirstVisibleLine = 0x2C;
    public const int FrameCycles = LinesPerFrame * CpuCyclesPerLine;
    public const int LongFrameCycles = LinesPerLongFrame * CpuCyclesPerLine;
    public int ClockMultiplier => Math.Max(1, CpuClockHz / ChipsetClockHz);
    public int ProfileFrameCycles => FrameCycles * ClockMultiplier;
    public static readonly IReadOnlyList<AmigaProfile> All =
    [
        new("a500-pal-512k", "Amiga_ProfileA500_512K", 0, 7_093_790),
        new("a500-pal-1m", "Amiga_ProfileA500_1M", 512 * 1024, 7_093_790, HasRtc: true),
        new("a1000-pal-512k", "Amiga_ProfileA1000_512K", 0, 7_093_790, 512 * 1024, AmigaChipset.Ocs, HasRtc: false, HasIde: false),
        new("a500plus-pal-1m", "Amiga_ProfileA500Plus_1M", 0, 7_093_790, 1024 * 1024, AmigaChipset.Ecs, HasRtc: true),
        new("a500plus-pal-2m", "Amiga_ProfileA500Plus_2M", 0, 7_093_790, 2048 * 1024, AmigaChipset.Ecs, HasRtc: true),
        new("a600-pal-2m", "Amiga_ProfileA600_2M", 0, 7_093_790, 2048 * 1024, AmigaChipset.Ecs, HasRtc: false, HasIde: true),
        new("a600-pal-2m-hdd", "Amiga_ProfileA600_2M_Hdd", 0, 7_093_790, 2048 * 1024, AmigaChipset.Ecs, HasRtc: false, HasIde: true, DefaultHdfPath: "images/amiga/hdd/workbench-40mb.hdf"),
        new("a1200-pal-2m", "Amiga_ProfileA1200_2M", 0, 14_187_580, 2048 * 1024, AmigaChipset.Aga, HasRtc: false, HasIde: true, CpuModel: M68kCpuModel.Mc68ec020, HasPcmcia: true),
        new("a1200-pal-2m-hdd", "Amiga_ProfileA1200_2M_Hdd", 0, 14_187_580, 2048 * 1024, AmigaChipset.Aga, HasRtc: false, HasIde: true, CpuModel: M68kCpuModel.Mc68ec020, HasPcmcia: true, DefaultHdfPath: "images/amiga/hdd/workbench-40mb.hdf"),
        new("a1200-pal-2m-ec030-32m", "Amiga_ProfileA1200_Ec030_32M", 0, 42_562_740, 2048 * 1024, AmigaChipset.Aga, HasRtc: true, HasIde: true, CpuModel: M68kCpuModel.Mc68ec030, HasPcmcia: true, FastRam32Bytes: 32 * 1024 * 1024),
        new("a1200-pal-2m-030-32m", "Amiga_ProfileA1200_030_32M", 0, 49_656_530, 2048 * 1024, AmigaChipset.Aga, HasRtc: true, HasIde: true, CpuModel: M68kCpuModel.Mc68030, HasPcmcia: true, FastRam32Bytes: 32 * 1024 * 1024),
        new("a500-pal-512k-ec030-16m", "Amiga_ProfileA500_Ec030_16M", 0, 42_562_740, 512 * 1024, AmigaChipset.Ocs, HasRtc: true, HasIde: false, CpuModel: M68kCpuModel.Mc68ec030, FastRam32Bytes: 16 * 1024 * 1024),
        new("a2000a-pal-1m", "Amiga_ProfileA2000A_1M", 512 * 1024, 7_093_790, 512 * 1024, AmigaChipset.Ocs, HasRtc: true, BuiltInFloppyDrives: 2),
        new("a2000-pal-1m", "Amiga_ProfileA2000_1M", 0, 7_093_790, 1024 * 1024, AmigaChipset.Ecs, HasRtc: true, BuiltInFloppyDrives: 2, HasA2091: true),
        new("a2500-20-pal", "Amiga_ProfileA2500_20", 0, 14_187_580, 1024 * 1024, AmigaChipset.Ecs, HasRtc: true, CpuModel: M68kCpuModel.Mc68ec020, BuiltInFloppyDrives: 2, HasA2091: true),
        new("a2500-30-pal", "Amiga_ProfileA2500_30", 0, 28_375_160, 1024 * 1024, AmigaChipset.Ecs, HasRtc: true, CpuModel: M68kCpuModel.Mc68030, BuiltInFloppyDrives: 2, HasA2091: true),
        new("a3000-16-pal-2m", "Amiga_ProfileA3000_16_2M", 0, 14_187_580, 1024 * 1024, AmigaChipset.Ecs, HasRtc: true, CpuModel: M68kCpuModel.Mc68030, BuiltInFloppyDrives: 2, FastRam32Bytes: 1024 * 1024, HasScsi: true, HasRamsey: true),
        new("a3000-25-pal-2m-4m", "Amiga_ProfileA3000_25_6M", 0, 28_375_160, 2048 * 1024, AmigaChipset.Ecs, HasRtc: true, CpuModel: M68kCpuModel.Mc68030, BuiltInFloppyDrives: 2, FastRam32Bytes: 4 * 1024 * 1024, HasScsi: true, HasRamsey: true),
        new("a3000-pal-2m-16m", "Amiga_ProfileA3000_2M_16M", 0, 28_375_160, 2048 * 1024, AmigaChipset.Ecs, HasRtc: true, CpuModel: M68kCpuModel.Mc68030, BuiltInFloppyDrives: 2, FastRam32Bytes: 16 * 1024 * 1024, HasScsi: true, HasRamsey: true)
    ];
    public double FramesPerSecond => (double)CpuClockHz / ProfileFrameCycles;

    public IReadOnlyList<AmigaPortInfo> GetRearPanelPorts()
    {
        bool isA1000 = Id.StartsWith("a1000-", StringComparison.OrdinalIgnoreCase);
        bool isDesktop = isA1000 || BuiltInFloppyDrives >= 2;
        bool hasColorComposite = isA1000 || HasIde; // A1000, A600, A1200 have color composite RCA; A500/A500+/A2000/A3000 are mono.
        List<AmigaPortInfo> ports =
        [
            new("joy1", "Amiga_Port_Joystick1", true, "Amiga_Port_Detail_Db9"),
            new("joy2", "Amiga_Port_Joystick2", true, "Amiga_Port_Detail_Db9"),
            new("audio", "Amiga_Port_Audio", true, "Amiga_Port_Detail_RcaStereo"),
            new("floppy_df0", "Amiga_Port_FloppyDf0", true, "Amiga_Port_Detail_InternalFloppy"),
            new("floppy_ext", "Amiga_Port_FloppyExt", true, "Amiga_Port_Detail_Db23External"),
            new("serial", "Amiga_Port_Serial", true, "Amiga_Port_Detail_Db25Serial"),
            new("parallel", "Amiga_Port_Parallel", true, "Amiga_Port_Detail_Db25Parallel"),
            new("rgb", "Amiga_Port_RgbVideo", true, "Amiga_Port_Detail_Db23Rgb"),
            new("composite", "Amiga_Port_CompositeVideo", true, hasColorComposite ? "Amiga_Port_Detail_RcaColor" : "Amiga_Port_Detail_RcaMono"),
            new("keyboard", "Amiga_Port_Keyboard", isDesktop, isDesktop ? "Amiga_Port_Detail_ExternalKeyboard" : "Amiga_Port_Detail_IntegratedKeyboard")
        ];
        if (BuiltInFloppyDrives >= 2)
            ports.Add(new("floppy_df1", "Amiga_Port_FloppyDf1", true, "Amiga_Port_Detail_InternalFloppy"));
        if (HasIde)
            ports.Add(new("ide", "Amiga_Port_Ide", true, "Amiga_Port_Detail_Ide44"));
        if (HasScsi || HasA2091)
            ports.Add(new("scsi", "Amiga_Port_Scsi", true, "Amiga_Port_Detail_Db25Scsi"));
        if (HasPcmcia)
            ports.Add(new("pcmcia", "Amiga_Port_Pcmcia", true, "Amiga_Port_Detail_Pcmcia"));
        return ports;
    }

    public bool IsTrapdoorModuleAllowed(AmigaTrapdoorModule module) => module switch
    {
        AmigaTrapdoorModule.None => true,
        AmigaTrapdoorModule.Slow512K or AmigaTrapdoorModule.Slow512KWithRtc or AmigaTrapdoorModule.Slow1M => Chipset == AmigaChipset.Ocs,
        AmigaTrapdoorModule.Chip1M => Chipset == AmigaChipset.Ecs && ChipRamSize <= 1024 * 1024,
        AmigaTrapdoorModule.RtcOnly or AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc => Chipset == AmigaChipset.Aga,
        _ => false
    };

    public bool IsPcmciaCardAllowed(AmigaPcmciaCard card) => card switch
    {
        AmigaPcmciaCard.None => true,
        AmigaPcmciaCard.Sram1M or AmigaPcmciaCard.Sram2M or AmigaPcmciaCard.Sram4M => HasPcmcia,
        _ => false
    };

    public void ValidateMemoryConfiguration(AmigaMemoryConfiguration memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (!IsTrapdoorModuleAllowed(memory.Trapdoor))
            throw new ArgumentException($"Trapdoor module {memory.Trapdoor} is not valid for profile {Id} ({Chipset}).", nameof(memory));
        if (memory.SideFastRam is not (AmigaZorroFastRamSize.None or AmigaZorroFastRamSize.Fast2M or AmigaZorroFastRamSize.Fast4M or AmigaZorroFastRamSize.Fast8M))
            throw new ArgumentOutOfRangeException(nameof(memory), memory.SideFastRam, "Unsupported Zorro II Fast RAM size.");
        if (!IsPcmciaCardAllowed(memory.PcmciaCard))
            throw new ArgumentException($"PCMCIA card {memory.PcmciaCard} is not valid for profile {Id}.", nameof(memory));
        if (memory.Trapdoor is AmigaTrapdoorModule.Fast4MWithRtc or AmigaTrapdoorModule.Fast8MWithRtc && memory.SideFastRam != AmigaZorroFastRamSize.None)
            throw new ArgumentException($"Trapdoor module {memory.Trapdoor} cannot be combined with side Fast RAM {memory.SideFastRam}.", nameof(memory));
    }

    internal void ResolveMemory(AmigaMemoryConfiguration? memory, out int chipRamBytes, out int slowRamBytes, out bool hasRtc,
        out AmigaZorroFastRamSize fastRam, out AmigaPcmciaCard pcmciaCard)
    {
        if (memory is null)
        {
            chipRamBytes = ChipRamSize;
            slowRamBytes = SlowRamBytes;
            hasRtc = HasRtc || SlowRamBytes > 0;
            fastRam = AmigaZorroFastRamSize.None;
            pcmciaCard = AmigaPcmciaCard.None;
            return;
        }

        ValidateMemoryConfiguration(memory);
        chipRamBytes = memory.Trapdoor == AmigaTrapdoorModule.Chip1M
            ? Math.Min(2048 * 1024, ChipRamSize + 1024 * 1024)
            : ChipRamSize;
        slowRamBytes = memory.Trapdoor switch
        {
            AmigaTrapdoorModule.Slow512K or AmigaTrapdoorModule.Slow512KWithRtc => 512 * 1024,
            AmigaTrapdoorModule.Slow1M => 1024 * 1024,
            _ => 0
        };
        hasRtc = HasRtc || memory.Trapdoor is AmigaTrapdoorModule.Slow512KWithRtc
            or AmigaTrapdoorModule.RtcOnly
            or AmigaTrapdoorModule.Fast4MWithRtc
            or AmigaTrapdoorModule.Fast8MWithRtc;
        fastRam = memory.Trapdoor switch
        {
            AmigaTrapdoorModule.Fast4MWithRtc => AmigaZorroFastRamSize.Fast4M,
            AmigaTrapdoorModule.Fast8MWithRtc => AmigaZorroFastRamSize.Fast8M,
            _ => memory.SideFastRam
        };
        pcmciaCard = memory.PcmciaCard;
    }
}
