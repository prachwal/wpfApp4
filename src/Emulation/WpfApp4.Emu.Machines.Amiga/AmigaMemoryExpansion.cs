namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaSlotKind
{
    Trapdoor,
    SideExpansion,
    Pcmcia
}

public enum AmigaTrapdoorModule
{
    None = 0,
    Slow512K = 1,
    Slow512KWithRtc = 2,
    Slow1M = 3,
    Chip1M = 4,
    RtcOnly = 5,
    Fast4MWithRtc = 6,
    Fast8MWithRtc = 7
}

public enum AmigaZorroFastRamSize
{
    None = 0,
    Fast2M = 2 * 1024 * 1024,
    Fast4M = 4 * 1024 * 1024,
    Fast8M = 8 * 1024 * 1024
}

public enum AmigaPcmciaCard
{
    None = 0,
    Sram1M = 1 * 1024 * 1024,
    Sram2M = 2 * 1024 * 1024,
    Sram4M = 4 * 1024 * 1024
}

/// <summary>Memory expansion modules fitted into the Amiga physical slots.</summary>
public sealed record AmigaMemoryConfiguration(
    AmigaTrapdoorModule Trapdoor = AmigaTrapdoorModule.None,
    AmigaZorroFastRamSize SideFastRam = AmigaZorroFastRamSize.None,
    AmigaPcmciaCard PcmciaCard = AmigaPcmciaCard.None)
{
    public static AmigaMemoryConfiguration Default { get; } = new();
}
