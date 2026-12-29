namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Commodore A2091 / A590 Zorro II SCSI controller card (DMAC-01 + WD33C93A + 16 KiB interleaved Boot ROM).
/// Wraps <see cref="AmigaWd33c93Scsi"/> by translating DMAC-01 register offsets to SDMAC-02 offsets.
/// </summary>
public sealed class AmigaA2091Card
{
    public const ushort ManufacturerId = 0x0202; // Commodore
    public const byte ProductId = 0x03;          // A590 / A2091
    public const uint BoardSizeBytes = 64 * 1024;
    public const ushort DiagVectorOffset = 0x2000;

    private readonly byte[] _rom;
    private bool _configured;
    private bool _shutUp;
    private uint _baseAddress;
    private byte _lowBaseNibble;
    private ushort _dmac01Cntr;

    public AmigaA2091Card(byte[] interleavedRom)
    {
        ArgumentNullException.ThrowIfNull(interleavedRom);
        _rom = interleavedRom;
        Scsi = new AmigaWd33c93Scsi();
    }

    public AmigaWd33c93Scsi Scsi { get; }
    public AmigaHardDisk Disk => Scsi.Disk;
    public bool IsPresentInAutoconfigSpace => !_configured && !_shutUp;
    public bool Configured => _configured;
    public uint BaseAddress => _baseAddress;

    public bool ContainsConfiguredAddress(uint address) =>
        _configured && address >= _baseAddress && address - _baseAddress < BoardSizeBytes;

    public static byte[] InterleaveU13U12(ReadOnlySpan<byte> u13Even, ReadOnlySpan<byte> u12Odd)
    {
        int len = Math.Min(u13Even.Length, u12Odd.Length);
        var rom = new byte[len * 2];
        for (int i = 0; i < len; i++)
        {
            rom[i * 2] = u13Even[i];
            rom[i * 2 + 1] = u12Odd[i];
        }
        return rom;
    }

    public byte ReadAutoconfigByte(uint address)
    {
        if (!IsPresentInAutoconfigSpace) return 0xFF;
        uint offset = address & 0xFFFF;
        if ((offset & 1) != 0) return 0xFF;

        byte nibble = offset switch
        {
            // er_Type: ERT_ZORROII (0xC0) | ERTF_DIAGVALID (0x10) | 64 KiB (0x01) -> 0xD1 (not inverted)
            0x00 => 0x0D,
            0x02 => 0x01,
            // er_Product (inverted)
            0x04 => (byte)(~(ProductId >> 4) & 0x0F),
            0x06 => (byte)(~ProductId & 0x0F),
            // er_Flags (inverted): 0x00 -> 0xFF
            0x08 or 0x0A => 0x0F,
            // er_Manufacturer (inverted 16-bit)
            0x10 => (byte)(~(ManufacturerId >> 12) & 0x0F),
            0x12 => (byte)(~(ManufacturerId >> 8) & 0x0F),
            0x14 => (byte)(~(ManufacturerId >> 4) & 0x0F),
            0x16 => (byte)(~ManufacturerId & 0x0F),
            // er_InitDiagVec = $2000 (inverted)
            0x28 => (byte)(~((DiagVectorOffset >> 12) & 0x0F) & 0x0F),
            0x2A => (byte)(~((DiagVectorOffset >> 8) & 0x0F) & 0x0F),
            0x2C => (byte)(~((DiagVectorOffset >> 4) & 0x0F) & 0x0F),
            0x2E => (byte)(~(DiagVectorOffset & 0x0F) & 0x0F),
            _ => 0x0F
        };
        return (byte)((nibble << 4) | 0x0F);
    }

    public void WriteAutoconfigByte(uint address, byte value)
    {
        if (!IsPresentInAutoconfigSpace) return;
        uint offset = address & 0xFFFF;
        byte highNibble = (byte)((value >> 4) & 0x0F);
        switch (offset)
        {
            case 0x4A: _lowBaseNibble = highNibble; break;
            case 0x48:
                _baseAddress = (uint)((highNibble << 20) | (_lowBaseNibble << 16));
                _configured = true;
                break;
            case 0x4C: _shutUp = true; break;
        }
    }

    public byte ReadByte(uint address) => ReadOrPeekByte(address, sideEffects: true);
    public byte PeekByte(uint address) => ReadOrPeekByte(address, sideEffects: false);

    private bool TryReadRom(uint offset, out byte value)
    {
        if (_rom.Length > 0 && offset >= DiagVectorOffset && offset < 0xA000)
        {
            value = _rom[(int)(offset & (uint)(_rom.Length - 1))];
            return true;
        }
        value = 0xFF;
        return false;
    }

    private byte ReadOrPeekByte(uint address, bool sideEffects)
    {
        uint offset = address - _baseAddress;
        if (TryReadRom(offset, out byte romByte))
            return romByte;
        if (offset == 0x42) return (byte)(_dmac01Cntr >> 8);
        if (offset == 0x43) return (byte)_dmac01Cntr;
        if (TryMapOffset(offset, out uint mapped))
            return sideEffects ? Scsi.ReadByte(mapped) : Scsi.PeekByte(mapped);
        return 0xFF;
    }

    public void WriteByte(uint address, byte value)
    {
        uint offset = address - _baseAddress;
        if (offset == 0x42)
        {
            _dmac01Cntr = (ushort)((_dmac01Cntr & 0x00FF) | (value << 8));
            Scsi.WriteByte(AmigaWd33c93Scsi.StartAddress + 0x0Au, 0);
            return;
        }
        if (offset == 0x43)
        {
            _dmac01Cntr = (ushort)((_dmac01Cntr & 0xFF00) | value);
            Scsi.WriteByte(AmigaWd33c93Scsi.StartAddress + 0x0Bu, TranslateCntrToSdmac02(value));
            return;
        }
        if (TryMapOffset(offset, out uint mapped))
            Scsi.WriteByte(mapped, value);
    }

    public ushort ReadWordBigEndian(uint address)
    {
        uint offset = address - _baseAddress;
        if (TryReadRom(offset, out byte hi) && TryReadRom(offset + 1, out byte lo))
            return (ushort)((hi << 8) | lo);
        if (offset == 0x42) return _dmac01Cntr;
        if (TryMapOffset(offset, out uint mapped))
            return Scsi.ReadWordBigEndian(mapped);
        return (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    }

    public void WriteWordBigEndian(uint address, ushort value)
    {
        uint offset = address - _baseAddress;
        if (offset == 0x42)
        {
            _dmac01Cntr = value;
            Scsi.WriteWordBigEndian(AmigaWd33c93Scsi.StartAddress + 0x0Au, TranslateCntrToSdmac02((byte)value));
            return;
        }
        if (TryMapOffset(offset, out uint mapped)) { Scsi.WriteWordBigEndian(mapped, value); return; }
        WriteByte(address, (byte)(value >> 8));
        WriteByte(address + 1, (byte)value);
    }

    public uint ReadLongBigEndian(uint address)
    {
        uint offset = address - _baseAddress;
        if (TryMapOffset(offset, out uint mapped))
            return Scsi.ReadLongBigEndian(mapped);
        return ((uint)ReadWordBigEndian(address) << 16) | ReadWordBigEndian(address + 2);
    }

    public void WriteLongBigEndian(uint address, uint value)
    {
        uint offset = address - _baseAddress;
        if (TryMapOffset(offset, out uint mapped)) { Scsi.WriteLongBigEndian(mapped, value); return; }
        WriteWordBigEndian(address, (ushort)(value >> 16));
        WriteWordBigEndian(address + 2, (ushort)value);
    }

    public void Reset()
    {
        _configured = false;
        _shutUp = false;
        _baseAddress = 0;
        _lowBaseNibble = 0;
        _dmac01Cntr = 0;
        Scsi.Reset();
    }

    private static byte TranslateCntrToSdmac02(byte dmac01)
    {
        byte sdmac = 0;
        if ((dmac01 & 0x10) != 0) sdmac |= 0x04; // DMAC-01 INTEN -> SDMAC-02 INTEN
        if ((dmac01 & 0x08) != 0) sdmac |= 0x02; // DMAC-01 DDIR  -> SDMAC-02 DDIR
        return sdmac;
    }

    private static bool TryMapOffset(uint dmac01Offset, out uint sdmac02Address)
    {
        uint baseAddr = AmigaWd33c93Scsi.StartAddress;
        switch (dmac01Offset)
        {
            case 0x40: case 0x41: sdmac02Address = baseAddr + (dmac01Offset == 0x40 ? 0x1Eu : 0x1Fu); return true; // ISTR
            case 0x42: case 0x43: sdmac02Address = baseAddr + (dmac01Offset == 0x42 ? 0x0Au : 0x0Bu); return true; // CNTR
            case >= 0x80 and <= 0x83: sdmac02Address = baseAddr + 0x04u + (dmac01Offset - 0x80u); return true;     // WTC
            case >= 0x84 and <= 0x87: sdmac02Address = baseAddr + 0x0Cu + (dmac01Offset - 0x84u); return true;     // ACR
            case 0x8E: case 0x8F: sdmac02Address = baseAddr + 0x03u; return true;                                  // DAWR
            case 0x91: sdmac02Address = baseAddr + 0x41u; return true;                                             // SASR
            case 0x93: sdmac02Address = baseAddr + 0x43u; return true;                                             // SCMD
            case 0xE0: case 0xE1: sdmac02Address = baseAddr + 0x12u; return true;                                  // ST_DMA
            case 0xE2: case 0xE3: sdmac02Address = baseAddr + 0x3Eu; return true;                                  // SP_DMA
            case 0xE4: case 0xE5: sdmac02Address = baseAddr + 0x1Au; return true;                                  // CINT
            case 0xE8: case 0xE9: sdmac02Address = baseAddr + 0x16u; return true;                                  // FLUSH
            default: sdmac02Address = 0; return false;
        }
    }
}
