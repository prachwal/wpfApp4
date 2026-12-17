namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Orange Micro Grappler+ parallel printer interface card for slot 1 (supports 2 KiB or 4 KiB ROM).</summary>
public sealed class Apple2GrapplerPlusCard : IApple2ExpansionCard
{
    public const int Slot = 1;
    public const int RomLength2K = 2 * 1024;
    public const int RomLength4K = 4 * 1024;

    private readonly Action<byte> _printByte;
    private readonly byte[]? _rom;
    private byte _outputLatch;
    private byte _dipSwitches;

    public Apple2GrapplerPlusCard(Action<byte> printByte, byte[]? rom = null)
    {
        ArgumentNullException.ThrowIfNull(printByte);
        if (rom is not null && rom.Length != RomLength2K && rom.Length != RomLength4K)
            throw new ArgumentException("Grappler+ firmware must be 2 KiB or 4 KiB.", nameof(rom));
        _printByte = printByte;
        _rom = rom?.ToArray();
    }

    public string Name => "Orange Micro Grappler+ (slot 1)";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => _rom is not null;

    public byte ReadIo(uint offset) => (offset & 0x0F) switch
    {
        // Offset 0/1: status/DIP switches (bit 7 = 0 ready/not busy; lower bits = DIP settings).
        0x00 => _outputLatch,
        0x01 or 0x02 => _dipSwitches,
        _ => 0x00
    };

    public void WriteIo(uint offset, byte value)
    {
        switch (offset & 0x0F)
        {
            case 0x00:
                _outputLatch = value;
                _printByte(value);
                break;
            case 0x01:
                _dipSwitches = value;
                break;
            case 0x02:
                _printByte(_outputLatch);
                break;
        }
    }

    public byte ReadRom(uint offset) => _rom is null ? (byte)0xFF : _rom[offset & 0xFF];

    public byte ReadExpansionRom(uint offset)
    {
        if (_rom is null) return 0xFF;
        int masked = (int)(offset & 0x07FF);
        return _rom.Length == RomLength4K ? _rom[0x0800 + masked] : _rom[masked];
    }

    public void WriteExpansion(uint offset, byte value) { }

    public void Reset() => _outputLatch = 0;

    public void Advance(long cycles) { }
}
