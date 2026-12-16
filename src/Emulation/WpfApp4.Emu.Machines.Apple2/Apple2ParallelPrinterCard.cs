using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Apple II Parallel Printer card hardware for slot 1, with an optional 256-byte PROM.</summary>
public sealed class Apple2ParallelPrinterCard : IApple2ExpansionCard
{
    public const int RomLength = 256;
    private readonly Action<byte> _printByte;
    private readonly byte[]? _rom;
    private byte _outputLatch;

    public Apple2ParallelPrinterCard(Action<byte> printByte, byte[]? rom = null)
    {
        ArgumentNullException.ThrowIfNull(printByte);
        if (rom is not null && rom.Length != RomLength)
            throw new ArgumentException("Parallel Printer firmware must be 256 bytes.", nameof(rom));
        _printByte = printByte;
        _rom = rom?.ToArray();
    }

    public string Name => "Apple II Parallel Printer card";
    public bool HasSlotRom => _rom is not null;
    public bool HasExpansionRom => false;

    public byte ReadIo(uint offset) => _rom is not null ? (byte)0x00 : (byte)0xFF;

    public void WriteIo(uint offset, byte value)
    {
        // Apple Parallel Interface Card: offset 0 latches data (and strobes when PROM is installed); offset 2 sends STROBE.
        switch (offset & 0x0F)
        {
            case 0:
                _outputLatch = value;
                if (_rom is not null) _printByte(value);
                break;
            case 2:
                _printByte(_outputLatch);
                break;
        }
    }

    public byte ReadRom(uint offset) => _rom is null ? (byte)0xFF : _rom[offset & 0xFF];
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }
    public void Reset() => _outputLatch = 0;
    public void Advance(long cycles) { }
}
