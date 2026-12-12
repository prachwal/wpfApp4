namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// An empty cartridge slot: nothing answers on the cartridge side of either bus, so the CPU reads the open bus (the last value
/// on the data bus) and the PPU sees no pattern or nametable memory (reads 0, writes go nowhere).
/// </summary>
public sealed class NullMapper : INesMapper
{
    public bool CpuRead(ushort address, out byte value)
    {
        value = 0;
        return false;
    }

    public void CpuWrite(ushort address, byte value)
    {
    }

    public byte PpuRead(ushort address) => 0;

    public void PpuWrite(ushort address, byte value)
    {
    }

    public byte[]? BatteryRam => null;

    public byte[] CaptureState() => [];

    public void RestoreState(byte[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Length != 0)
        {
            throw new ArgumentException("An empty slot has no state.", nameof(state));
        }
    }
}
