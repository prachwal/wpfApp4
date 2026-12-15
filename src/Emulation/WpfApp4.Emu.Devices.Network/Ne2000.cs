using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>
/// NE2000 network card: a 16-bit ISA card with a National DP8390 (NS32490 / DP8390D) Ethernet controller, 16 KiB of buffer RAM (4000h-7FFFh) and a 32-byte
/// address PROM, 32 I/O ports (registers 00h-0Fh, remote DMA data port 10h-17h, reset port 1Fh). Register map, remote DMA, receive ring and
/// loopback follow the DP8390D datasheet (National Semiconductor, 1995) and the NE2000 layout used by the Novell/Linux ne.c drivers; see docs/emulation/ne2000.md.
/// </summary>
// perf-reviewed 2026-12-04: In/Out/Advance allocate nothing (scratch buffers made once, ring copies are Span.CopyTo); while no frame arrives Advance is one
// CanReceiveToRing check and one backend call (net-none returns at once); the card is absent from the bus unless the configuration fits it (AtBus.Ne2000 == null).
public sealed class Ne2000 : IPortMapped, IDisposable
{
    private const int PortCount = 32;
    private const int PromSize = 32;
    private const int SramStart = 0x4000;
    private const int SramSize = 0x4000; // 16 KiB (0x4000..0x7FFF)
    private const int SramEnd = SramStart + SramSize;
    private const int SramMask = SramSize - 1;
    private const int MaxFrameBufferSize = 2048;
    private const int MinEthernetFrameSize = 60;
    private const int FcsSize = 4;
    private const int NicHeaderSize = 4;

    private const byte CrStp = 0x01;
    private const byte CrSta = 0x02;
    private const byte CrTxp = 0x04;
    private const byte CrRdMask = 0x38;
    private const byte CrRdAbort = 0x20;

    private const byte IsrPrx = 0x01;
    private const byte IsrPtx = 0x02;
    private const byte IsrOvw = 0x10;
    private const byte IsrRdc = 0x40;
    private const byte IsrRst = 0x80;

    private const byte TsrPtx = 0x01;

    private const byte RsrPrx = 0x01;
    private const byte RsrPhy = 0x20;

    private const byte RcrAb = 0x04;
    private const byte RcrAm = 0x08;
    private const byte RcrPro = 0x10;
    private const byte RcrMon = 0x20;

    private const byte TcrLoopbackMask = 0x06;
    private const byte DcrWts = 0x01;

    private static ReadOnlySpan<byte> DefaultMac => [0x52, 0x54, 0x00, 0x12, 0x34, 0x56];

    private readonly Action? _raiseIrq;
    private readonly Action? _clearIrq;
    private readonly byte[] _mac = new byte[6];
    private readonly byte[] _prom = new byte[PromSize];
    private readonly byte[] _sram = new byte[SramSize];
    private readonly byte[] _par = new byte[6];
    private readonly byte[] _mar = new byte[8];
    private readonly byte[] _txScratch = new byte[MaxFrameBufferSize];
    private readonly byte[] _rxScratch = new byte[MaxFrameBufferSize];

    private byte _cr;
    private byte _pstart;
    private byte _pstop;
    private byte _bnry;
    private byte _tpsr;
    private byte _tbcr0;
    private byte _tbcr1;
    private byte _isr;
    private ushort _rsar;
    private ushort _rbcr;
    private byte _rcr;
    private byte _tcr;
    private byte _dcr;
    private byte _imr;
    private byte _tsr;
    private byte _rsr;
    private byte _curr;
    private byte _next;
    private byte _cntr2;

    private bool _irqAsserted;
    private int _disposed;

    private long _txPackets;
    private long _rxPackets;
    private long _txBytes;
    private long _rxBytes;
    private long _droppedRxPackets;

    public Ne2000(
        INetworkBackend backend,
        Action? raiseIrq = null,
        Action? clearIrq = null,
        ushort basePort = 0x300,
        int irq = 12,
        ReadOnlySpan<byte> macAddress = default)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(basePort, (ushort)(ushort.MaxValue - (PortCount - 1)));

        if (!macAddress.IsEmpty && macAddress.Length != 6)
            throw new ArgumentException("Adres MAC musi mieć dokładnie 6 bajtów.", nameof(macAddress));

        Backend = backend;
        _raiseIrq = raiseIrq;
        _clearIrq = clearIrq;
        BasePort = basePort;
        Irq = irq;
        Ports = [new(basePort, (ushort)(basePort + (PortCount - 1)))];

        ReadOnlySpan<byte> sourceMac = macAddress.IsEmpty ? DefaultMac : macAddress;
        sourceMac.CopyTo(_mac);

        // PROM NE2000: zdublowane bajty MAC (0..11), zera (12..27) i sygnatura 0x57 (28..31).
        for (int i = 0; i < 6; i++)
        {
            byte b = _mac[i];
            _prom[2 * i] = b;
            _prom[2 * i + 1] = b;
        }

        for (int i = 28; i < PromSize; i++)
            _prom[i] = 0x57;

        ResetDp8390();
    }

    public string Name => "NE2000 (DP8390) Ethernet Adapter";

    public ushort BasePort { get; }

    public int Irq { get; }

    public ReadOnlySpan<byte> MacAddress => _mac;

    public INetworkBackend Backend { get; }

    public IReadOnlyList<PortRange> Ports { get; }

    public Ne2000Stats Stats => new(_txPackets, _rxPackets, _txBytes, _rxBytes, _droppedRxPackets);

    public bool CanCaptureState => Backend is NullNetworkBackend or ConsentGatedBackend && Volatile.Read(ref _disposed) == 0;

    public Ne2000State CaptureState()
    {
        if (!CanCaptureState) throw new NotSupportedException("This network backend cannot be disconnected safely.");
        return new(BasePort, Irq, (byte[])_mac.Clone(), (byte[])_sram.Clone(), (byte[])_par.Clone(), (byte[])_mar.Clone(),
            _cr, _pstart, _pstop, _bnry, _tpsr, _tbcr0, _tbcr1, _isr, _rsar, _rbcr, _rcr, _tcr, _dcr, _imr,
            _tsr, _rsr, _curr, _next, _cntr2, _irqAsserted, Stats);
    }

    public static void ValidateState(Ne2000State state, ushort basePort, int irq, ReadOnlySpan<byte> macAddress)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BasePort != basePort || state.Irq != irq || state.MacAddress is not { Length: 6 }
            || !macAddress.SequenceEqual(state.MacAddress) || state.Sram is not { Length: SramSize }
            || state.PhysicalAddress is not { Length: 6 } || state.MulticastAddress is not { Length: 8 }
            || (state.InterruptMask & 0x80) != 0 || state.IrqAsserted != ((state.InterruptStatus & state.InterruptMask) != 0)
            || state.Stats.TxPackets < 0 || state.Stats.RxPackets < 0 || state.Stats.TxBytes < 0
            || state.Stats.RxBytes < 0 || state.Stats.DroppedRxPackets < 0)
            throw new InvalidDataException("The NE2000 state has an incompatible configuration or invalid data.");
    }

    /// <summary>Restores the card without signaling IRQ callbacks. Restore the interrupt controller with the card.</summary>
    public void RestoreState(Ne2000State state)
    {
        if (!CanCaptureState) throw new NotSupportedException("This network backend cannot be disconnected safely.");
        ValidateState(state, BasePort, Irq, _mac);
        // Host sockets and hub queues cannot be rewound. Closing consent drops the transport
        // before restoring the card; the user can explicitly reconnect it afterwards.
        if (Backend is ConsentGatedBackend gated) gated.Consent.Set(false);
        state.Sram.CopyTo(_sram, 0);
        state.PhysicalAddress.CopyTo(_par, 0);
        state.MulticastAddress.CopyTo(_mar, 0);
        _cr = state.Command;
        _pstart = state.PageStart;
        _pstop = state.PageStop;
        _bnry = state.Boundary;
        _tpsr = state.TransmitPage;
        _tbcr0 = state.TransmitCountLow;
        _tbcr1 = state.TransmitCountHigh;
        _isr = state.InterruptStatus;
        _rsar = state.RemoteAddress;
        _rbcr = state.RemoteCount;
        _rcr = state.ReceiveConfig;
        _tcr = state.TransmitConfig;
        _dcr = state.DataConfig;
        _imr = state.InterruptMask;
        _tsr = state.TransmitStatus;
        _rsr = state.ReceiveStatus;
        _curr = state.CurrentPage;
        _next = state.NextPage;
        _cntr2 = state.Counter2;
        _irqAsserted = state.IrqAsserted;
        _txPackets = state.Stats.TxPackets;
        _rxPackets = state.Stats.RxPackets;
        _txBytes = state.Stats.TxBytes;
        _rxBytes = state.Stats.RxBytes;
        _droppedRxPackets = state.Stats.DroppedRxPackets;
    }

    public static bool TryParseMacAddress(string? text, out byte[] mac)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            mac = [];
            return false;
        }

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        if (span.Length != 17)
        {
            mac = [];
            return false;
        }

        char sep = span[2];
        if (sep is not (':' or '-'))
        {
            mac = [];
            return false;
        }

        for (int i = 5; i <= 14; i += 3)
        {
            if (span[i] != sep)
            {
                mac = [];
                return false;
            }
        }

        byte[] parsed = new byte[6];
        for (int i = 0; i < 6; i++)
        {
            int pos = i * 3;
            if (!TryParseHexByte(span[pos], span[pos + 1], out parsed[i]))
            {
                mac = [];
                return false;
            }
        }

        mac = parsed;
        return true;
    }

    public byte In(ushort port)
    {
        int offset = port - BasePort;
        if ((uint)offset >= PortCount)
            return 0xFF;

        if (offset < 0x10)
            return ReadRegister(offset);

        if (offset <= 0x17)
            return ReadRemoteDmaByte();

        if (offset == 0x1F)
        {
            ResetFromPort();
            return 0xFF;
        }

        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        int offset = port - BasePort;
        if ((uint)offset >= PortCount)
            return;

        if (offset < 0x10)
        {
            WriteRegister(offset, value);
            return;
        }

        if (offset <= 0x17)
        {
            WriteRemoteDmaByte(value);
            return;
        }

        if (offset == 0x1F)
            ResetFromPort();
    }

    public ushort InWord(ushort port)
    {
        int offset = port - BasePort;
        if (offset is >= 0x10 and <= 0x17)
            return ReadRemoteDmaWord();

        return (ushort)(In(port) | (In(unchecked((ushort)(port + 1))) << 8));
    }

    public void OutWord(ushort port, ushort value)
    {
        int offset = port - BasePort;
        if (offset is >= 0x10 and <= 0x17)
        {
            WriteRemoteDmaWord(value);
            return;
        }

        Out(port, (byte)value);
        Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }

    public void Reset()
    {
        ResetDp8390();
        Array.Clear(_sram);
        UpdateIrq();
        Backend.Reset();
    }

    public void Advance(long cycles)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        if (!CanReceiveToRing())
            return;

        while (Backend.TryReceiveFrame(_rxScratch, out int frameLen))
        {
            if (frameLen <= 0)
                continue;

            if (!TryDeliverRxFrame(_rxScratch.AsSpan(0, frameLen)))
                break;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Backend.Dispose();
    }

    private void ResetFromPort()
    {
        ResetDp8390();
        _isr |= IsrRst;
        UpdateIrq();
    }

    private void ResetDp8390()
    {
        _cr = CrRdAbort | CrStp; // 0x21
        _pstart = 0;
        _pstop = 0;
        _bnry = 0;
        _tpsr = 0;
        _tbcr0 = 0;
        _tbcr1 = 0;
        _isr = 0;
        _rsar = 0;
        _rbcr = 0;
        _rcr = 0;
        _tcr = 0;
        _dcr = 0;
        _imr = 0;
        _tsr = 0;
        _rsr = 0;
        _curr = 0;
        _next = 0;
        _cntr2 = 0;
        Array.Clear(_par);
        Array.Clear(_mar);
    }

    private byte ReadRegister(int offset)
    {
        if (offset == 0)
            return _cr;

        int page = (_cr >> 6) & 0x03;
        return page switch
        {
            0 => ReadPage0(offset),
            1 => ReadPage1(offset),
            2 => ReadPage2(offset),
            _ => 0
        };
    }

    private byte ReadPage0(int offset) => offset switch
    {
        0x01 => 0, // CLDA0
        0x02 => _curr, // CLDA1
        0x03 => _bnry,
        0x04 => _tsr,
        0x05 => 0, // NCR
        0x06 => 0, // FIFO
        0x07 => _isr,
        0x08 => (byte)_rsar, // CRDA0
        0x09 => (byte)(_rsar >> 8), // CRDA1
        0x0A => 0,
        0x0B => 0,
        0x0C => _rsr,
        0x0D => 0, // CNTR0
        0x0E => 0, // CNTR1
        0x0F => ReadAndClearCntr2(),
        _ => 0
    };

    private byte ReadAndClearCntr2()
    {
        byte value = _cntr2;
        _cntr2 = 0;
        return value;
    }

    private byte ReadPage1(int offset) => offset switch
    {
        >= 0x01 and <= 0x06 => _par[offset - 1],
        0x07 => _curr,
        >= 0x08 and <= 0x0F => _mar[offset - 8],
        _ => 0
    };

    private byte ReadPage2(int offset) => offset switch
    {
        0x01 => _pstart,
        0x02 => _pstop,
        0x03 => _next,
        0x04 => _tpsr,
        0x0C => _rcr,
        0x0D => _tcr,
        0x0E => _dcr,
        0x0F => _imr,
        _ => 0
    };

    private void WriteRegister(int offset, byte value)
    {
        if (offset == 0)
        {
            _cr = value;
            if ((value & CrStp) != 0)
                _isr |= IsrRst; // DP8390D: RST is set when the NIC enters the reset state (Stop command)...
            else if ((value & CrSta) != 0)
                _isr &= unchecked((byte)~IsrRst); // ...and cleared by the Start command
            if ((_cr & CrTxp) != 0 && (_cr & CrStp) == 0)
                TransmitPacket();
            return;
        }

        int page = (_cr >> 6) & 0x03;
        switch (page)
        {
            case 0:
                WritePage0(offset, value);
                break;
            case 1:
                WritePage1(offset, value);
                break;
            case 2:
                if (offset == 0x03)
                    _next = value;
                break;
        }
    }

    private void WritePage0(int offset, byte value)
    {
        switch (offset)
        {
            case 0x01: _pstart = value; break;
            case 0x02: _pstop = value; break;
            case 0x03: _bnry = value; break;
            case 0x04: _tpsr = value; break;
            case 0x05: _tbcr0 = value; break;
            case 0x06: _tbcr1 = value; break;
            case 0x07:
                _isr &= (byte)~(value & ~IsrRst); // RST is cleared by the Start command only (DP8390D: ISR bit 7, writes have no effect)
                UpdateIrq();
                break;
            case 0x08: _rsar = (ushort)((_rsar & 0xFF00) | value); break;
            case 0x09: _rsar = (ushort)((_rsar & 0x00FF) | (value << 8)); break;
            case 0x0A: _rbcr = (ushort)((_rbcr & 0xFF00) | value); break;
            case 0x0B: _rbcr = (ushort)((_rbcr & 0x00FF) | (value << 8)); break;
            case 0x0C: _rcr = value; break;
            case 0x0D: _tcr = value; break;
            case 0x0E: _dcr = value; break;
            case 0x0F:
                _imr = (byte)(value & 0x7F); // IMR has no bit 7: Reset Status never raises an interrupt
                UpdateIrq();
                break;
        }
    }

    private void WritePage1(int offset, byte value)
    {
        switch (offset)
        {
            case >= 0x01 and <= 0x06:
                _par[offset - 1] = value;
                break;
            case 0x07:
                _curr = value;
                break;
            case >= 0x08 and <= 0x0F:
                _mar[offset - 8] = value;
                break;
        }
    }

    private byte ReadRemoteDmaByte()
    {
        byte value = ReadCardByte(_rsar);
        int step = (_dcr & DcrWts) != 0 ? 2 : 1;
        _rsar = unchecked((ushort)(_rsar + step));
        DecrementRbcr(step);
        return value;
    }

    private void WriteRemoteDmaByte(byte value)
    {
        WriteCardByte(_rsar, value);
        int step = (_dcr & DcrWts) != 0 ? 2 : 1;
        _rsar = unchecked((ushort)(_rsar + step));
        DecrementRbcr(step);
    }

    private ushort ReadRemoteDmaWord()
    {
        byte lo = ReadCardByte(_rsar);
        byte hi = ReadCardByte(unchecked((ushort)(_rsar + 1)));
        _rsar = unchecked((ushort)(_rsar + 2));
        DecrementRbcr(2);
        return (ushort)(lo | (hi << 8));
    }

    private void WriteRemoteDmaWord(ushort value)
    {
        WriteCardByte(_rsar, (byte)value);
        WriteCardByte(unchecked((ushort)(_rsar + 1)), (byte)(value >> 8));
        _rsar = unchecked((ushort)(_rsar + 2));
        DecrementRbcr(2);
    }

    private void DecrementRbcr(int count)
    {
        if (_rbcr == 0)
            return;

        _rbcr = _rbcr > count ? (ushort)(_rbcr - count) : (ushort)0;
        if (_rbcr == 0)
        {
            _isr |= IsrRdc;
            _cr = (byte)((_cr & ~CrRdMask) | CrRdAbort);
            UpdateIrq();
        }
    }

    private byte ReadCardByte(ushort addr)
    {
        if (addr < PromSize)
            return _prom[addr];

        if (addr is >= SramStart and < SramEnd)
            return _sram[addr - SramStart];

        return 0xFF;
    }

    private void WriteCardByte(ushort addr, byte value)
    {
        if (addr is >= SramStart and < SramEnd)
            _sram[addr - SramStart] = value;
    }

    private void TransmitPacket()
    {
        int tbcr = _tbcr0 | (_tbcr1 << 8);
        if (tbcr <= 0)
        {
            _cr &= unchecked((byte)~CrTxp);
            return;
        }

        int rawLen = Math.Min(tbcr, _txScratch.Length);
        int startOffset = ((_tpsr << 8) - SramStart) & SramMask;
        for (int i = 0; i < rawLen; i++)
            _txScratch[i] = _sram[(startOffset + i) & SramMask];

        int sendLen = rawLen;
        if (sendLen < MinEthernetFrameSize)
        {
            Array.Clear(_txScratch, sendLen, MinEthernetFrameSize - sendLen);
            sendLen = MinEthernetFrameSize;
        }

        var frame = _txScratch.AsSpan(0, sendLen);
        if ((_tcr & TcrLoopbackMask) != 0)
        {
            if (CanReceiveToRing())
                TryDeliverRxFrame(frame);
        }
        else
        {
            Backend.SendFrame(frame);
        }

        _txPackets++;
        _txBytes += sendLen;
        _tsr = TsrPtx;
        _isr |= IsrPtx;
        _cr &= unchecked((byte)~CrTxp);
        UpdateIrq();
    }

    private bool CanReceiveToRing() =>
        (_cr & CrStp) == 0
        && _pstart >= 0x40
        && _pstop <= 0x80
        && _pstart < _pstop
        && _curr >= _pstart
        && _curr < _pstop
        && _bnry >= _pstart
        && _bnry < _pstop;

    private bool TryDeliverRxFrame(ReadOnlySpan<byte> frame)
    {
        if (!AcceptsFrame(frame, out bool isMulticastOrBroadcast))
            return true;

        // Tryb monitora: sprawdza adres, nie zapisuje ramki do pierścienia SRAM.
        if ((_rcr & RcrMon) != 0)
            return true;

        int paddedLen = Math.Max(MinEthernetFrameSize, frame.Length);
        int totalLen = paddedLen + FcsSize;
        int totalBytesInRing = NicHeaderSize + totalLen;
        int neededPages = (totalBytesInRing + 255) >> 8;

        int ringPages = _pstop - _pstart;
        int usedPages = _curr >= _bnry
            ? _curr - _bnry
            : ringPages - (_bnry - _curr);
        int freePages = ringPages - usedPages;

        if (neededPages >= freePages)
        {
            _isr |= IsrOvw;
            _droppedRxPackets++;
            if (_cntr2 < byte.MaxValue)
                _cntr2++;
            UpdateIrq();
            return false;
        }

        int nextPage = _curr + neededPages;
        if (nextPage >= _pstop)
            nextPage -= ringPages;

        byte rsr = (byte)(RsrPrx | (isMulticastOrBroadcast ? RsrPhy : 0));
        int addr = _curr << 8;
        int ringStart = _pstart << 8;
        int ringEnd = _pstop << 8;

        Span<byte> header =
        [
            rsr,
            (byte)nextPage,
            (byte)totalLen,
            (byte)(totalLen >> 8)
        ];

        WriteRingBytes(ref addr, ringStart, ringEnd, header);
        WriteRingBytes(ref addr, ringStart, ringEnd, frame);

        int zeroCount = (paddedLen - frame.Length) + FcsSize;
        if (zeroCount > 0)
            ClearRingBytes(ref addr, ringStart, ringEnd, zeroCount);

        _curr = (byte)nextPage;
        _rsr = rsr;
        _isr |= IsrPrx;
        _rxPackets++;
        _rxBytes += frame.Length;
        UpdateIrq();
        return true;
    }

    private bool AcceptsFrame(ReadOnlySpan<byte> frame, out bool isMulticastOrBroadcast)
    {
        if (frame.Length < 6)
        {
            isMulticastOrBroadcast = false;
            return false;
        }

        bool isMulticast = (frame[0] & 0x01) != 0;
        isMulticastOrBroadcast = isMulticast;

        if ((_rcr & RcrPro) != 0)
            return true;

        if (IsBroadcast(frame))
            return (_rcr & RcrAb) != 0;

        if (isMulticast)
        {
            if ((_rcr & RcrAm) == 0)
                return false;

            int hashIdx = ComputeMulticastHash(frame[..6]);
            return (_mar[hashIdx >> 3] & (1 << (hashIdx & 7))) != 0;
        }

        return frame[0] == _par[0]
            && frame[1] == _par[1]
            && frame[2] == _par[2]
            && frame[3] == _par[3]
            && frame[4] == _par[4]
            && frame[5] == _par[5];
    }

    private void WriteRingBytes(ref int addr, int ringStart, int ringEnd, ReadOnlySpan<byte> data)
    {
        int offset = 0;
        while (offset < data.Length)
        {
            int chunk = Math.Min(data.Length - offset, ringEnd - addr);
            data.Slice(offset, chunk).CopyTo(_sram.AsSpan(addr - SramStart, chunk));
            offset += chunk;
            addr += chunk;
            if (addr >= ringEnd)
                addr = ringStart;
        }
    }

    private void ClearRingBytes(ref int addr, int ringStart, int ringEnd, int count)
    {
        int remaining = count;
        while (remaining > 0)
        {
            int chunk = Math.Min(remaining, ringEnd - addr);
            _sram.AsSpan(addr - SramStart, chunk).Clear();
            remaining -= chunk;
            addr += chunk;
            if (addr >= ringEnd)
                addr = ringStart;
        }
    }

    private void UpdateIrq()
    {
        bool active = (_isr & _imr) != 0;
        if (active == _irqAsserted)
            return;

        _irqAsserted = active;
        if (active)
            _raiseIrq?.Invoke();
        else
            _clearIrq?.Invoke();
    }

    private static bool IsBroadcast(ReadOnlySpan<byte> dst) =>
        dst[0] == 0xFF
        && dst[1] == 0xFF
        && dst[2] == 0xFF
        && dst[3] == 0xFF
        && dst[4] == 0xFF
        && dst[5] == 0xFF;

    private static int ComputeMulticastHash(ReadOnlySpan<byte> mac)
    {
        uint crc = 0xFFFF_FFFF;
        for (int i = 0; i < 6; i++)
        {
            byte b = mac[i];
            for (int bit = 0; bit < 8; bit++)
            {
                bool carry = (((crc >> 31) ^ b) & 0x01) != 0;
                crc <<= 1;
                b >>= 1;
                if (carry)
                    crc ^= 0x04C1_1DB7;
            }
        }

        return (int)(crc >> 26);
    }

    private static bool TryParseHexByte(char hi, char lo, out byte value)
    {
        int hiVal = HexVal(hi);
        int loVal = HexVal(lo);
        if (hiVal < 0 || loVal < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((hiVal << 4) | loVal);
        return true;
    }

    private static int HexVal(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1
    };
}
