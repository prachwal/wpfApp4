namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaAutoconfigSnapshot(bool Configured, bool ShutUp, uint BaseAddress, byte LowBaseNibble);

/// <summary>
/// Zorro II Autoconfig controller at $E80000-$E8FFFF for a single Fast RAM board (2, 4, or 8 MiB).
/// Follows the Amiga AutoConfig specification: high nibbles sit on even bytes; every read nibble except
/// er_Type ($00/$02) is inverted (active-low). Writing $48 configures the base address and hides the ROM.
/// </summary>
public sealed class AmigaAutoconfig
{
    public const uint StartAddress = 0xE80000;
    public const uint EndAddress = 0xE90000;
    private const ushort ManufacturerId = 0x07DB; // generic expansion ID
    private const byte ProductId = 0x01;

    private readonly uint _sizeBytes;
    private readonly byte _sizeCode;
    private bool _configured;
    private bool _shutUp;
    private uint _baseAddress;
    private byte _lowBaseNibble;

    public AmigaAutoconfig(AmigaZorroFastRamSize size)
    {
        _sizeBytes = (uint)size;
        _sizeCode = size switch
        {
            AmigaZorroFastRamSize.Fast2M => 0x06,
            AmigaZorroFastRamSize.Fast4M => 0x07,
            AmigaZorroFastRamSize.Fast8M => 0x00,
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, "Autoconfig requires 2, 4, or 8 MiB Fast RAM.")
        };
    }

    public bool IsPresentInAutoconfigSpace => _sizeBytes != 0 && !_configured && !_shutUp;
    public bool Configured => _configured;
    public bool ShutUp => _shutUp;
    public uint BaseAddress => _baseAddress;
    public uint SizeBytes => _sizeBytes;

    public bool ContainsConfiguredAddress(uint address) =>
        _configured && address >= _baseAddress && address - _baseAddress < _sizeBytes;

    public byte ReadByte(uint address)
    {
        if (!IsPresentInAutoconfigSpace) return 0xFF;
        uint offset = address & 0xFFFF;
        if ((offset & 1) != 0) return 0xFF;

        byte nibble = offset switch
        {
            // er_Type: ERT_ZORROII (0xC0) | ERTF_MEMLIST (0x20) | size code (not inverted).
            0x00 => 0x0E,
            0x02 => _sizeCode,
            // er_Product (inverted)
            0x04 => (byte)(~(ProductId >> 4) & 0x0F),
            0x06 => (byte)(~ProductId & 0x0F),
            // er_Flags (inverted): bit 7 (ERFF_MEMSPACE) = 0, normal 2/4/8 MiB Zorro II space
            0x08 => 0x0F,
            0x0A => 0x0F,
            // er_Manufacturer (inverted 16-bit)
            0x10 => (byte)(~(ManufacturerId >> 12) & 0x0F),
            0x12 => (byte)(~(ManufacturerId >> 8) & 0x0F),
            0x14 => (byte)(~(ManufacturerId >> 4) & 0x0F),
            0x16 => (byte)(~ManufacturerId & 0x0F),
            // er_SerialNumber = 0 (inverted = 0xF)
            0x18 or 0x1A or 0x1C or 0x1E or 0x20 or 0x22 or 0x24 or 0x26 => 0x0F,
            // ec_Interrupt / reserved = 0 (inverted = 0xF)
            _ => 0x0F
        };
        return (byte)((nibble << 4) | 0x0F);
    }

    public void WriteByte(uint address, byte value)
    {
        if (!IsPresentInAutoconfigSpace) return;
        uint offset = address & 0xFFFF;
        byte highNibble = (byte)((value >> 4) & 0x0F);
        switch (offset)
        {
            case 0x4A: // low nibble of A23..A16 base address (written first by Kickstart)
                _lowBaseNibble = highNibble;
                break;
            case 0x48: // high nibble of A23..A16 base address (commits configuration)
                _baseAddress = (uint)((highNibble << 20) | (_lowBaseNibble << 16));
                _configured = true;
                break;
            case 0x4C: // ShutUp: hide board until next reset
                _shutUp = true;
                break;
        }
    }

    public void Reset()
    {
        _configured = false;
        _shutUp = false;
        _baseAddress = 0;
        _lowBaseNibble = 0;
    }

    public AmigaAutoconfigSnapshot Capture() => new(_configured, _shutUp, _baseAddress, _lowBaseNibble);

    public void Restore(AmigaAutoconfigSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _configured = snapshot.Configured;
        _shutUp = snapshot.ShutUp;
        _baseAddress = snapshot.BaseAddress;
        _lowBaseNibble = snapshot.LowBaseNibble;
    }
}
