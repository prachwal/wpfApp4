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
    }

    public Mos6551 Acia { get; }
    public string Name => "Super Serial Card (slot 2)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;

    public byte ReadIo(uint offset) => (offset & 0x0F) switch
    {
        0x01 or 0x02 => 0xFF,
        0x08 => Acia.Read(0),
        0x09 => Acia.Read(1),
        0x0A => Acia.Read(2),
        0x0B => Acia.Read(3),
        _ => 0xFF,
    };

    public void WriteIo(uint offset, byte value)
    {
        switch (offset & 0x0F)
        {
            case 0x08: Acia.Write(0, value); break;
            case 0x09: Acia.Write(1, value); break;
            case 0x0A: Acia.Write(2, value); break;
            case 0x0B: Acia.Write(3, value); break;
        }
    }

    public byte ReadRom(uint offset) => _rom is null ? (byte)0xFF : _rom[0x700 + (offset & 0xFF)];

    public byte ReadExpansionRom(uint offset)
    {
        if (_rom is null) return 0xFF;
        offset &= 0x7FF;
        return _rom[offset < 0x700 ? offset : 0x500 + offset - 0x700];
    }

    public void WriteExpansion(uint offset, byte value) { }
    public void Reset() => Acia.Reset();
    public void Advance(long cycles) => Acia.Advance(cycles);
}
