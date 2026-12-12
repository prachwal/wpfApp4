namespace WpfApp4.Emu.Devices.Nes;

/// <summary>Cartridge mapper: decodes CPU and PPU bus accesses for one board type.</summary>
public interface INesMapper
{
    /// <summary>Returns false when the mapper does not drive the bus (open bus).</summary>
    bool CpuRead(ushort address, out byte value);

    void CpuWrite(ushort address, byte value);

    /// <summary>
    /// Read without side effects, for <c>NesBus.Peek</c> (debugger, tests). Mappers whose reads change state (MMC1 serial port,
    /// MMC3 IRQ counter) override it; the default is <see cref="CpuRead"/>, which is correct while the reads have no effects.
    /// </summary>
    bool CpuPeek(ushort address, out byte value) => CpuRead(address, out value);

    /// <summary>PPU address space $0000-$3EFF: pattern tables and nametables.</summary>
    byte PpuRead(ushort address);

    void PpuWrite(ushort address, byte value);

    /// <summary>Called on every PPU address bus change (A12 clocking, stage 2); only when <see cref="NeedsPpuAddress"/> is true.</summary>
    void PpuAddressChanged(ushort address) { }

    /// <summary>
    /// True when the mapper watches the PPU address bus (A12 counters); false lets the PPU skip the call on every fetch.
    /// The PPU reads this once in its constructor, so a mapper cannot change it later.
    /// Stage 2 note: the address of a $2007 access is not announced, only the address after the increment (and the new v after
    /// a $2006 write); an MMC3 counting A12 edges has to allow for that.
    /// </summary>
    bool NeedsPpuAddress => false;

    bool NeedsCpuClock => false;

    void CpuClock() { }

    bool IrqLine => false;

    float ExpansionAudio() => 0f;

    /// <summary>Battery-backed RAM to save to disk, or null when the header has no battery.</summary>
    byte[]? BatteryRam { get; }

    /// <summary>
    /// True once battery RAM was written since the last <see cref="ClearBatteryDirty"/>. Save protocol: the session polls this
    /// (each frame); when it sees true it keeps its own timestamp, and once 2 s have passed since that timestamp it saves
    /// <see cref="BatteryRam"/> and calls <see cref="ClearBatteryDirty"/>. The mapper does not report when a write happened.
    /// </summary>
    bool BatteryDirty => false;

    void ClearBatteryDirty() { }

    byte[] CaptureState();

    void RestoreState(byte[] state);
}
