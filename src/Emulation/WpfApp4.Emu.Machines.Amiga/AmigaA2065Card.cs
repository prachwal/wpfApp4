using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Commodore A2065 Zorro II Ethernet card (AMD Am7990 LANCE + 32 KiB onboard SRAM).
/// Supports Zorro II Autoconfig, init block loading, TX/RX descriptor rings, and loopback / host frame injection.
/// </summary>
public sealed class AmigaA2065Card
{
    public const ushort ManufacturerId = 0x0202; // Commodore
    public const byte ProductId = 0x70;          // A2065 Rev 2
    public const uint BoardSizeBytes = 64 * 1024;
    public const int RamOffset = 0x8000;
    public const int RamSizeBytes = 32 * 1024;
    public const int RdpOffset = 0x4000;
    public const int RapOffset = 0x4002;

    // Am7990 CSR0 bits
    private const ushort Csr0Err = 0x8000;
    private const ushort Csr0Miss = 0x1000;
    private const ushort Csr0Rint = 0x0400;
    private const ushort Csr0Tint = 0x0200;
    private const ushort Csr0Idon = 0x0100;
    private const ushort Csr0Intr = 0x0080;
    private const ushort Csr0Inea = 0x0040;
    private const ushort Csr0Rxon = 0x0020;
    private const ushort Csr0Txon = 0x0010;
    private const ushort Csr0Tdmd = 0x0008;
    private const ushort Csr0Stop = 0x0004;
    private const ushort Csr0Strt = 0x0002;
    private const ushort Csr0Init = 0x0001;

    private const ushort ModeLoop = 0x0004;
    private const ushort DescOwn = 0x8000;
    private const ushort DescStp = 0x0200;
    private const ushort DescEnp = 0x0100;

    private readonly byte[] _ram = new byte[RamSizeBytes];
    private readonly ushort[] _csr = new ushort[4];
    private readonly byte[] _mac = new byte[6];
    private bool _configured;
    private bool _shutUp;
    private uint _baseAddress;
    private byte _lowBaseNibble;
    private ushort _rap;
    private ushort _mode;
    private int _rxRingOffset;
    private int _rxRingCount;
    private int _rxRingIndex;
    private int _txRingOffset;
    private int _txRingCount;
    private int _txRingIndex;

    public AmigaA2065Card() => Reset();

    public bool IsPresentInAutoconfigSpace => !_configured && !_shutUp;
    public bool Configured => _configured;
    public uint BaseAddress => _baseAddress;
    public ReadOnlySpan<byte> OnboardRam => _ram;
    public ReadOnlySpan<byte> MacAddress => _mac;
    public ushort Csr0 => _csr[0];
    public bool IrqAsserted => (_csr[0] & (Csr0Intr | Csr0Inea)) == (Csr0Intr | Csr0Inea);
    public Action<bool>? IrqChanged { get; set; }
    public Action<byte[]>? FrameTransmitted { get; set; }

    public bool ContainsConfiguredAddress(uint address) =>
        _configured && address >= _baseAddress && address - _baseAddress < BoardSizeBytes;

    public byte ReadAutoconfigByte(uint address)
    {
        if (!IsPresentInAutoconfigSpace) return 0xFF;
        uint offset = address & 0xFFFF;
        if ((offset & 1) != 0) return 0xFF;

        byte nibble = offset switch
        {
            // er_Type: ERT_ZORROII (0xC0) | 64 KiB (0x01) -> 0xC1 (not inverted)
            0x00 => 0x0C,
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

    public byte ReadByte(uint address)
    {
        uint offset = address - _baseAddress;
        if (offset >= RamOffset && offset < BoardSizeBytes)
            return _ram[(int)(offset - RamOffset)];
        if (offset is RdpOffset or RdpOffset + 1)
            return (offset & 1) == 0 ? (byte)(ReadRdp() >> 8) : (byte)ReadRdp();
        if (offset is RapOffset or RapOffset + 1)
            return (offset & 1) == 0 ? (byte)(_rap >> 8) : (byte)_rap;
        return 0xFF;
    }

    public byte PeekByte(uint address) => ReadByte(address);

    public void WriteByte(uint address, byte value)
    {
        uint offset = address - _baseAddress;
        if (offset >= RamOffset && offset < BoardSizeBytes)
        {
            _ram[(int)(offset - RamOffset)] = value;
            return;
        }
        if (offset == RdpOffset) WriteRdp((ushort)((_csr[_rap] & 0x00FF) | (value << 8)));
        else if (offset == RdpOffset + 1) WriteRdp((ushort)((_csr[_rap] & 0xFF00) | value));
        else if (offset == RapOffset) _rap = (ushort)(((_rap & 0x00FF) | (value << 8)) & 3);
        else if (offset == RapOffset + 1) _rap = (ushort)(((_rap & 0xFF00) | value) & 3);
    }

    public ushort ReadWordBigEndian(uint address)
    {
        uint offset = address - _baseAddress;
        if (offset >= RamOffset && offset + 1 < BoardSizeBytes)
            return BinaryPrimitives.ReadUInt16BigEndian(_ram.AsSpan((int)(offset - RamOffset), 2));
        if (offset == RdpOffset) return ReadRdp();
        if (offset == RapOffset) return _rap;
        return (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    }

    public void WriteWordBigEndian(uint address, ushort value)
    {
        uint offset = address - _baseAddress;
        if (offset >= RamOffset && offset + 1 < BoardSizeBytes)
        {
            BinaryPrimitives.WriteUInt16BigEndian(_ram.AsSpan((int)(offset - RamOffset), 2), value);
            return;
        }
        if (offset == RdpOffset) { WriteRdp(value); return; }
        if (offset == RapOffset) { _rap = (ushort)(value & 3); return; }
        WriteByte(address, (byte)(value >> 8));
        WriteByte(address + 1, (byte)value);
    }

    public uint ReadLongBigEndian(uint address) =>
        ((uint)ReadWordBigEndian(address) << 16) | ReadWordBigEndian(address + 2);

    public void WriteLongBigEndian(uint address, uint value)
    {
        WriteWordBigEndian(address, (ushort)(value >> 16));
        WriteWordBigEndian(address + 2, (ushort)value);
    }

    /// <summary>Injects an incoming Ethernet frame into the next owned RX descriptor.</summary>
    public bool InjectRxFrame(ReadOnlySpan<byte> frame)
    {
        if ((_csr[0] & Csr0Rxon) == 0 || _rxRingCount <= 0 || frame.Length == 0)
            return false;

        int descOffset = (_rxRingOffset + _rxRingIndex * 8) & (RamSizeBytes - 1);
        ushort status = ReadRamWord(descOffset + 2);
        if ((status & DescOwn) == 0)
        {
            _csr[0] |= Csr0Miss | Csr0Err | Csr0Intr;
            NotifyIrq();
            return false;
        }

        int bufOffset = (ReadRamWord(descOffset) | ((status & 0xFF) << 16)) & (RamSizeBytes - 1);
        int bufSize = -(short)ReadRamWord(descOffset + 4);
        if (bufSize <= 0) bufSize = frame.Length;
        int copyLen = Math.Min(frame.Length, Math.Min(bufSize, RamSizeBytes - bufOffset));
        frame[..copyLen].CopyTo(_ram.AsSpan(bufOffset, copyLen));

        WriteRamWord(descOffset + 2, (ushort)((status & 0x00FF) | DescStp | DescEnp));
        WriteRamWord(descOffset + 6, (ushort)(copyLen & 0x0FFF));
        _rxRingIndex = (_rxRingIndex + 1) % _rxRingCount;

        _csr[0] |= Csr0Rint | Csr0Intr;
        NotifyIrq();
        return true;
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Array.Clear(_csr);
        Array.Clear(_mac);
        _csr[0] = Csr0Stop;
        _configured = false;
        _shutUp = false;
        _baseAddress = 0;
        _lowBaseNibble = 0;
        _rap = 0;
        _mode = 0;
        _rxRingOffset = _rxRingCount = _rxRingIndex = 0;
        _txRingOffset = _txRingCount = _txRingIndex = 0;
        NotifyIrq();
    }

    private ushort ReadRdp() => _csr[_rap & 3];

    private void WriteRdp(ushort value)
    {
        int reg = _rap & 3;
        if (reg != 0)
        {
            _csr[reg] = value;
            return;
        }

        ushort c = _csr[0];
        // Write-1-to-clear interrupt flags
        if ((value & Csr0Miss) != 0) c &= unchecked((ushort)~Csr0Miss);
        if ((value & Csr0Rint) != 0) c &= unchecked((ushort)~Csr0Rint);
        if ((value & Csr0Tint) != 0) c &= unchecked((ushort)~Csr0Tint);
        if ((value & Csr0Idon) != 0) c &= unchecked((ushort)~Csr0Idon);

        c = (ushort)((c & ~Csr0Inea) | (value & Csr0Inea));

        if ((value & Csr0Stop) != 0)
        {
            c = (ushort)(Csr0Stop | (value & Csr0Inea));
            _csr[0] = c;
            NotifyIrq();
            return;
        }

        if ((value & Csr0Init) != 0)
        {
            LoadInitBlock();
            c &= unchecked((ushort)~Csr0Stop);
            c |= Csr0Idon | Csr0Intr;
        }

        if ((value & Csr0Strt) != 0)
        {
            c &= unchecked((ushort)~Csr0Stop);
            c |= Csr0Rxon | Csr0Txon;
        }

        _csr[0] = UpdateIntrBit(c);

        if ((value & Csr0Tdmd) != 0 && (_csr[0] & Csr0Txon) != 0)
            ProcessTxRing();

        NotifyIrq();
    }

    private void LoadInitBlock()
    {
        int addr = ((_csr[2] & 0xFF) << 16 | _csr[1]) & (RamSizeBytes - 1);
        if (addr + 24 > RamSizeBytes) return;

        _mode = ReadRamWord(addr);
        _ram.AsSpan(addr + 2, 6).CopyTo(_mac);
        ushort rdraLo = ReadRamWord(addr + 16);
        ushort rdraHi = ReadRamWord(addr + 18);
        ushort tdraLo = ReadRamWord(addr + 20);
        ushort tdraHi = ReadRamWord(addr + 22);

        _rxRingOffset = (rdraLo | ((rdraHi & 0xFF) << 16)) & (RamSizeBytes - 1);
        _rxRingCount = 1 << ((rdraHi >> 13) & 0x07);
        _rxRingIndex = 0;

        _txRingOffset = (tdraLo | ((tdraHi & 0xFF) << 16)) & (RamSizeBytes - 1);
        _txRingCount = 1 << ((tdraHi >> 13) & 0x07);
        _txRingIndex = 0;
    }

    private void ProcessTxRing()
    {
        if (_txRingCount <= 0) return;
        for (int i = 0; i < _txRingCount; i++)
        {
            int descOffset = (_txRingOffset + _txRingIndex * 8) & (RamSizeBytes - 1);
            ushort status = ReadRamWord(descOffset + 2);
            if ((status & DescOwn) == 0) break;

            int bufOffset = (ReadRamWord(descOffset) | ((status & 0xFF) << 16)) & (RamSizeBytes - 1);
            int byteCount = -(short)ReadRamWord(descOffset + 4);
            if (byteCount > 0 && bufOffset + byteCount <= RamSizeBytes)
            {
                byte[] frame = _ram.AsSpan(bufOffset, byteCount).ToArray();
                FrameTransmitted?.Invoke(frame);
                if ((_mode & ModeLoop) != 0)
                    InjectRxFrame(frame);
            }

            WriteRamWord(descOffset + 2, (ushort)(status & ~DescOwn));
            _txRingIndex = (_txRingIndex + 1) % _txRingCount;
            _csr[0] |= Csr0Tint | Csr0Intr;
        }
        _csr[0] = UpdateIntrBit(_csr[0]);
    }

    private ushort ReadRamWord(int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(_ram.AsSpan(offset & (RamSizeBytes - 2), 2));

    private void WriteRamWord(int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(_ram.AsSpan(offset & (RamSizeBytes - 2), 2), value);

    private static ushort UpdateIntrBit(ushort csr0)
    {
        const ushort sources = Csr0Err | Csr0Miss | Csr0Rint | Csr0Tint | Csr0Idon;
        return (csr0 & sources) != 0 ? (ushort)(csr0 | Csr0Intr) : (ushort)(csr0 & ~Csr0Intr);
    }

    private void NotifyIrq() => IrqChanged?.Invoke(IrqAsserted);
}
