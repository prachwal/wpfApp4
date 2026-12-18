using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Apple II Super Serial Card for slot 2.</summary>
public sealed class Apple2SuperSerialCard : IApple2ExpansionCard
{
    public const int Slot = 2;
    public const int RomLength = 2 * 1024;
    private readonly byte[]? _rom;

    public Apple2SuperSerialCard(SerialHostEndpoint endpoint, byte[]? rom = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (rom is not null && rom.Length != RomLength)
            throw new ArgumentException("Super Serial Card firmware must be 2 KiB.", nameof(rom));
        _rom = rom?.ToArray();
        Acia = new Mos6551(endpoint, Apple2Machine.ClockHz);
        // Hardware reset clears the command register. SSC firmware uses zero
        // to detect the first initialization (Rockwell R6551 data sheet).
        Acia.Write(2, 0);
    }

    public Mos6551 Acia { get; }
    public string Name => "Super Serial Card (slot 2)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;

    public byte ReadIo(uint offset) => (offset & 8) != 0 ? Acia.Read(offset & 3) : ReadDips(offset);

    private static byte ReadDips(uint offset)
    {
        // Communications mode, 9600 baud, 8N1. The two DIP banks share
        // address lines and are ANDed when both are selected (MAME a2ssc).
        int value = 0xFF;
        if ((offset & 2) == 0) value &= 0xEC;
        if ((offset & 1) == 0) value &= 0x53;
        return (byte)value;
    }

    public void WriteIo(uint offset, byte value)
    {
        if ((offset & 8) != 0) Acia.Write(offset & 3, value);
    }

    public byte ReadRom(uint offset) => _rom is null ? (byte)0xFF : _rom[0x700 + (offset & 0xFF)];

    public byte ReadExpansionRom(uint offset)
    {
        if (_rom is null) return 0xFF;
        return _rom[offset & 0x7FF];
    }

    public void WriteExpansion(uint offset, byte value) { }
    public void Reset()
    {
        Acia.Reset();
        Acia.Write(2, 0);
    }
    public void Advance(long cycles) => Acia.Advance(cycles);
}
