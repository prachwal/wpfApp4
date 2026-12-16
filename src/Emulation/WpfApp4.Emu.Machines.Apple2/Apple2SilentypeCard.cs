using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Apple Silentype synchronous printer card for slot 1.</summary>
public sealed class Apple2SilentypeCard : IApple2ExpansionCard
{
    public const int Slot = 1;
    public const int RomLength = 2 * 1024;
    private readonly byte[] _rom;

    public Apple2SilentypeCard(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Silentype firmware must be 2 KiB.", nameof(rom));
        _rom = rom.ToArray();
    }

    public string Name => "Apple Silentype interface card (slot 1)";
    public bool HasSlotRom => true;
    public bool HasExpansionRom => true;

    public byte ReadIo(uint offset) => 0xFF;
    public void WriteIo(uint offset, byte value) { }
    public byte ReadRom(uint offset) => _rom[0x700 + (offset & 0xFF)];

    public byte ReadExpansionRom(uint offset) => _rom[offset & 0x7FF];

    public void WriteExpansion(uint offset, byte value) { }
    public void Reset() { }
    public void Advance(long cycles) { }
}
