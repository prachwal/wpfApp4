using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.CosmacVip;

public sealed record CosmacVipBusSnapshot(byte[] Ram, bool RomAtZero);

/// <summary>
/// COSMAC VIP memory bus supporting 32 KiB RAM
/// and 512 B VIP ROM / CHIP-8 interpreter stub at $8000 with OUT 4 boot ROM toggle.
/// </summary>
public sealed class CosmacVipBus : IBus
{
    public const int RamSize = 32 * 1024;
    public const int RomSize = 512;

    private readonly byte[] _ram = new byte[RamSize];
    private readonly byte[] _rom = new byte[RomSize];
    private bool _romAtZero = true; // Boot toggle: ROM mapped at $0000 on reset

    public CosmacVipBus()
    {
        // Initialize default CHIP-8 / VIP interpreter stub in ROM (0x00 = IDL)
        Array.Fill(_rom, (byte)0x00);
    }

    public bool RomAtZero => _romAtZero;

    public void SetRomAtZero(bool romAtZero) => _romAtZero = romAtZero;

    public byte Read(uint address) => Read(unchecked((ushort)(address & 0xFFFF)));

    public byte Read(ushort address)
    {
        if (_romAtZero && address < RomSize)
        {
            return _rom[address % _rom.Length];
        }

        if (address is >= 0x8000 and < 0x8200)
        {
            return _rom[address - 0x8000];
        }

        if (address < _ram.Length)
        {
            return _ram[address];
        }

        return 0;
    }

    public void Write(uint address, byte value) => Write(unchecked((ushort)(address & 0xFFFF)), value);

    public void Write(ushort address, byte value)
    {
        if (address < _ram.Length)
        {
            _ram[address] = value;
        }
    }

    public ReadOnlySpan<byte> GetSpan(ushort address, ushort length)
    {
        byte[] copy = new byte[length];
        for (int i = 0; i < length; i++)
        {
            copy[i] = Read(unchecked((ushort)(address + i)));
        }

        return copy;
    }

    public void WriteBlock(ushort address, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length && (address + i) < _ram.Length; i++)
        {
            _ram[address + i] = data[i];
        }
    }

    public void Reset() => _romAtZero = true;

    public CosmacVipBusSnapshot CaptureState() => new((byte[])_ram.Clone(), _romAtZero);

    public void RestoreState(CosmacVipBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is not { Length: RamSize })
        {
            throw new ArgumentException($"COSMAC VIP bus snapshot must contain {RamSize} bytes of RAM.", nameof(snapshot));
        }

        snapshot.Ram.CopyTo(_ram, 0);
        _romAtZero = snapshot.RomAtZero;
    }
}
