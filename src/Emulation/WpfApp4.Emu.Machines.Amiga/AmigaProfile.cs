using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaChipset
{
    Ocs = 0,
    Ecs = 1,
    Aga = 2
}

public sealed record AmigaProfile(string Id, string DisplayNameKey, int SlowRamBytes, int CpuClockHz,
    int ChipRamSize = AmigaProfile.ChipRamBytes, AmigaChipset Chipset = AmigaChipset.Ocs, bool HasRtc = false,
    bool HasIde = false, M68kCpuModel CpuModel = M68kCpuModel.Mc68000)
{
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
        new("a1200-pal-2m", "Amiga_ProfileA1200_2M", 0, 14_187_580, 2048 * 1024, AmigaChipset.Aga, HasRtc: false, HasIde: true, CpuModel: M68kCpuModel.Mc68ec020)
    ];
    public double FramesPerSecond => (double)CpuClockHz / ProfileFrameCycles;

    public bool IsTrapdoorModuleAllowed(AmigaTrapdoorModule module) => module switch
    {
        AmigaTrapdoorModule.None => true,
        AmigaTrapdoorModule.Slow512K or AmigaTrapdoorModule.Slow512KWithRtc or AmigaTrapdoorModule.Slow1M => Chipset == AmigaChipset.Ocs,
        AmigaTrapdoorModule.Chip1M => Chipset == AmigaChipset.Ecs && ChipRamSize <= 1024 * 1024,
        _ => false
    };

    public void ValidateMemoryConfiguration(AmigaMemoryConfiguration memory)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (!IsTrapdoorModuleAllowed(memory.Trapdoor))
            throw new ArgumentException($"Trapdoor module {memory.Trapdoor} is not valid for profile {Id} ({Chipset}).", nameof(memory));
        if (memory.SideFastRam is not (AmigaZorroFastRamSize.None or AmigaZorroFastRamSize.Fast2M or AmigaZorroFastRamSize.Fast4M or AmigaZorroFastRamSize.Fast8M))
            throw new ArgumentOutOfRangeException(nameof(memory), memory.SideFastRam, "Unsupported Zorro II Fast RAM size.");
    }

    internal void ResolveMemory(AmigaMemoryConfiguration? memory, out int chipRamBytes, out int slowRamBytes, out bool hasRtc, out AmigaZorroFastRamSize fastRam)
    {
        if (memory is null)
        {
            chipRamBytes = ChipRamSize;
            slowRamBytes = SlowRamBytes;
            hasRtc = HasRtc || SlowRamBytes > 0;
            fastRam = AmigaZorroFastRamSize.None;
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
        hasRtc = HasRtc || memory.Trapdoor == AmigaTrapdoorModule.Slow512KWithRtc;
        fastRam = memory.SideFastRam;
    }
}
