namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaPcmciaSnapshot(byte StatusControl, byte IntReq, byte IntEna, byte Config, byte[]? Sram = null);

/// <summary>
/// Amiga 1200 Gayle PCMCIA slot ($600000-$9FFFFF common memory, $A00000-$A5FFFF control spaces,
/// and bits 6..0 of the shared Gayle registers at $DA8000-$DABFFF).
/// </summary>
public sealed class AmigaPcmciaSlot
{
    public const uint CommonMemoryStart = 0x600000;
    public const uint CommonMemoryEnd = 0xA00000;
    public const uint AttributeMemoryStart = 0xA00000;
    public const uint AttributeMemoryEnd = 0xA20000;
    public const uint IoSpaceStart = 0xA20000;
    public const uint IoSpaceEnd = 0xA40000;
    public const uint ResetSpaceStart = 0xA40000;
    public const uint ResetSpaceEnd = 0xA60000;

    private readonly byte[] _sram;
    private readonly byte _cisSizeByte;
    private byte _statusControl;
    private byte _intReq;
    private byte _intEna;
    private byte _config;

    public AmigaPcmciaSlot(AmigaPcmciaCard card, bool suppressedByFastRam)
    {
        Card = card;
        IsSuppressedByFastRam = suppressedByFastRam;
        _sram = card is AmigaPcmciaCard.None || suppressedByFastRam ? [] : new byte[(int)card];
        _cisSizeByte = card switch
        {
            AmigaPcmciaCard.Sram1M => 0x0D,
            AmigaPcmciaCard.Sram2M => 0x06,
            AmigaPcmciaCard.Sram4M => 0x0E,
            _ => 0x00
        };
    }

    public AmigaPcmciaCard Card { get; }
    public bool IsSuppressedByFastRam { get; }
    public bool IsCardActive => Card != AmigaPcmciaCard.None && !IsSuppressedByFastRam;
    public bool IsMemoryMapped => IsCardActive && (_statusControl & 0x01) == 0;
    public int SramBytes => IsCardActive ? _sram.Length : 0;
    public bool WriteProtected { get; set; }
    public byte IntReq => _intReq;
    public byte IntEna => _intEna;
    public bool IrqAsserted => (_intReq & _intEna & 0x7C) != 0;
    public Action<bool>? IrqChanged { get; set; }

    public byte ReadGayleStatus()
    {
        byte status = (byte)(_statusControl & 0x03);
        if (IsCardActive)
        {
            status |= 0x40; // Card detect
            if (WriteProtected) status |= 0x08;
        }
        return (byte)(status & 0x7F);
    }

    public void WriteGayleStatus(byte value) => _statusControl = (byte)(value & 0x7F);

    public void WriteGayleIntReq(byte value)
    {
        _intReq = (byte)(_intReq & value & 0x7F);
        NotifyIrq();
    }

    public void WriteGayleIntEna(byte value)
    {
        _intEna = (byte)(value & 0x7F);
        NotifyIrq();
    }

    public byte ReadGayleConfig() => _config;
    public void WriteGayleConfig(byte value) => _config = value;

    public void RaiseCardIrq(byte bits)
    {
        _intReq = (byte)(_intReq | (bits & 0x7C));
        NotifyIrq();
    }

    public byte ReadMemoryByte(uint address)
    {
        if (!IsMemoryMapped || address < CommonMemoryStart || address >= CommonMemoryEnd)
            return 0xFF;
        uint offset = address - CommonMemoryStart;
        return offset < (uint)_sram.Length ? _sram[offset] : (byte)0xFF;
    }

    public void WriteMemoryByte(uint address, byte value)
    {
        if (!IsMemoryMapped || WriteProtected || address < CommonMemoryStart || address >= CommonMemoryEnd)
            return;
        uint offset = address - CommonMemoryStart;
        if (offset < (uint)_sram.Length)
            _sram[offset] = value;
    }

    public byte ReadControlSpaceByte(uint address)
    {
        if (address >= AttributeMemoryStart && address < AttributeMemoryEnd)
        {
            if (!IsCardActive || (address & 1) != 0)
                return 0xFF;
            uint index = (address - AttributeMemoryStart) >> 1;
            return index switch
            {
                0 => 0x01, // CISTPL_DEVICE
                1 => 0x03, // link length
                2 => 0x63, // SRAM device type + speed
                3 => _cisSizeByte,
                4 => 0xFF, // device tuple terminator
                5 => 0xFF, // CISTPL_END
                _ => 0xFF
            };
        }
        if (address >= IoSpaceStart && address < IoSpaceEnd)
            return 0xFF;
        if (address >= ResetSpaceStart && address < ResetSpaceEnd)
            return IsCardActive ? (byte)0x00 : (byte)0xFF;
        return 0xFF;
    }

    public void WriteControlSpaceByte(uint address, byte value)
    {
        if (address >= ResetSpaceStart && address < ResetSpaceEnd && IsCardActive)
        {
            _intReq = (byte)(_intReq & ~0x3C); // clear pending card IRQ bits 5..2
            NotifyIrq();
        }
    }

    public void Reset()
    {
        Array.Clear(_sram);
        ResetRegisters();
    }

    public void ResetRegisters()
    {
        _statusControl = 0;
        _intReq = 0;
        _intEna = 0;
        _config = 0;
        NotifyIrq();
    }

    public AmigaPcmciaSnapshot Capture() => new(
        _statusControl, _intReq, _intEna, _config,
        _sram.Length > 0 ? (byte[])_sram.Clone() : null);

    public void Restore(AmigaPcmciaSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            ResetRegisters();
            return;
        }
        _statusControl = snapshot.StatusControl;
        _intReq = (byte)(snapshot.IntReq & 0x7F);
        _intEna = (byte)(snapshot.IntEna & 0x7F);
        _config = snapshot.Config;
        if (_sram.Length > 0 && snapshot.Sram is { Length: > 0 } saved && saved.Length == _sram.Length)
            saved.CopyTo(_sram, 0);
        NotifyIrq();
    }

    private void NotifyIrq() => IrqChanged?.Invoke(IrqAsserted);
}
