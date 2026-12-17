namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>Serializable snapshot of a Commodore REU cartridge (registers, DMA state, and RAM buffer).</summary>
public sealed record ReuCartridgeState(
    int Version,
    int SizeKb,
    byte[] Memory,
    byte Status,
    byte Command,
    ushort C64Address,
    ushort ReuAddress,
    byte Bank,
    ushort Length,
    byte Mask,
    byte Control,
    bool WaitingForFf00,
    int DmaCycles)
{
    public const int CurrentVersion = 1;
}
