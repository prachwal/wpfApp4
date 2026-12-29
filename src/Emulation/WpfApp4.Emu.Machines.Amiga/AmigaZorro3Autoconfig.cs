namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaZorro3AutoconfigSnapshot(bool Configured, bool ShutUp, uint BaseAddress, byte LowBaseNibble);

/// <summary>
/// Zorro III Autoconfig controller at $FF000000-$FF00FFFF for a single 32-bit Fast RAM board
/// (16, 32, 64, or 128 MiB). Configured by Kickstart 3.1/3.2 expansion.library without needing
/// a proprietary turbo card boot ROM, and never collides with 24-bit Zorro II / PCMCIA space.
/// </summary>
public sealed class AmigaZorro3Autoconfig
{
    public const uint StartAddress = 0xFF00_0000;
    public const uint EndAddress = 0xFF01_0000;
    private const ushort ManufacturerId = 0x07DB;
    private const byte ProductId = 0x03;

    private readonly uint _sizeBytes;
    private readonly byte _sizeCode;
    private bool _configured;
    private bool _shutUp;
    private uint _baseAddress;
    private byte _lowBaseNibble;

    public AmigaZorro3Autoconfig(uint sizeBytes)
    {
        _sizeBytes = sizeBytes;
        _sizeCode = sizeBytes switch
        {
            16 * 1024 * 1024 => 0x00,  // Z3 extended: 16 MiB
            32 * 1024 * 1024 => 0x01,  // Z3 extended: 32 MiB
            64 * 1024 * 1024 => 0x02,  // Z3 extended: 64 MiB
            128 * 1024 * 1024 => 0x03, // Z3 extended: 128 MiB
            _ => throw new ArgumentOutOfRangeException(nameof(sizeBytes), sizeBytes, "Zorro III Fast RAM must be 16, 32, 64, or 128 MiB.")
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
        // Zorro III places high nibble at +$0000..+$00FF and low nibble at +$0100..+$01FF (even bytes).
        if ((offset & 1) != 0) return 0xFF;
        bool isLow = (offset & 0x100) != 0;
        uint reg = offset & 0xFE;

        byte value = reg switch
        {
            // er_Type: ERT_ZORROIII (0x80) | ERTF_MEMLIST (0x20) | size code (not inverted)
            0x00 => (byte)(0xA0 | _sizeCode),
            // er_Product (inverted)
            0x04 => (byte)(~ProductId & 0xFF),
            // er_Flags (inverted): ERFF_EXTENDED (0x20) | ERFF_ZORRO_III (0x10) -> ~0x30 = 0xCF
            0x08 => (byte)(~0x30 & 0xFF),
            // er_Manufacturer (inverted 16-bit big-endian)
            0x10 => (byte)(~(ManufacturerId >> 8) & 0xFF),
            0x12 => (byte)(~(ManufacturerId & 0xFF) & 0xFF),
            // Serial / reserved / interrupt (inverted 0 -> 0xFF)
            _ => 0xFF
        };

        byte nibble = isLow ? (byte)(value & 0x0F) : (byte)(value >> 4);
        return (byte)((nibble << 4) | 0x0F);
    }

    public void WriteByte(uint address, byte value)
    {
        if (!IsPresentInAutoconfigSpace) return;
        uint offset = address & 0xFFFF;
        switch (offset)
        {
            case 0x46: // Z3 low byte of A31..A16 base (written before $44)
                _lowBaseNibble = value;
                break;
            case 0x44: // Z3 high byte of A31..A16 base (commits configuration)
                _baseAddress = ((uint)value << 24) | ((uint)_lowBaseNibble << 16);
                _configured = true;
                break;
            case 0x4C: // ShutUp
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

    public AmigaZorro3AutoconfigSnapshot Capture() => new(_configured, _shutUp, _baseAddress, _lowBaseNibble);

    public void Restore(AmigaZorro3AutoconfigSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _configured = snapshot.Configured;
        _shutUp = snapshot.ShutUp;
        _baseAddress = snapshot.BaseAddress;
        _lowBaseNibble = snapshot.LowBaseNibble;
    }
}
