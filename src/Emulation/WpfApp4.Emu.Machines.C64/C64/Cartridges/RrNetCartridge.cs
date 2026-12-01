using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>RR-Net MK3 na clockporcie z rejestrami CS8900A używanymi przez ip65.</summary>
public sealed class RrNetCartridge : IC64Cartridge, IDisposable
{
    private static readonly VirtualEthernetSwitch DefaultNetwork = new();
    private readonly VirtualEthernetSwitch.Port link;
    private readonly byte[] _assignedAddress = new byte[6];
    private readonly byte[] _page = new byte[4096];
    private ushort _pointer;
    private ushort _txLength;
    private ushort _txCommand;
    private bool _txBidError;
    private byte[]? _transmit;
    private int _txOffset;
    private byte[]? _receive;
    private int _rxOffset;
    private int _rxReadMask;
    private int _eventReadMask;
    private ushort _rxStatus;
    private bool _enabled;
    private long _sentFrames;
    private long _receivedFrames;
    private long _rejectedFrames;

    internal RrNetCartridge(VirtualEthernetSwitch.Port link)
    {
        this.link = link;
        _assignedAddress[0] = 0x02;
        BinaryPrimitives.WriteUInt16BigEndian(_assignedAddress.AsSpan(4), link.Id);
        _assignedAddress.CopyTo(_page, 0x158);
    }

    /// <summary>Łączy kartę z domyślną wewnętrzną siecią emulatora.</summary>
    public static RrNetCartridge ConnectDefault() => new(DefaultNetwork.Connect());

    /// <summary>Przenosi kartę do przebudowanej maszyny, zachowując jej adres.</summary>
    public RrNetCartridge Reconnect() => new(link.Reconnect());

    public string Name => "RR-Net";
    public int HardwareType => -1;
    public int SizeKb => 0;
    public bool Game => false;
    public bool Exrom => false;
    public long SentFrames => Interlocked.Read(ref _sentFrames);
    public long ReceivedFrames => Interlocked.Read(ref _receivedFrames);
    public long DroppedFrames => Interlocked.Read(ref _rejectedFrames) + link.Dropped;
    public string MacAddress => string.Join(":", _page.AsSpan(0x158, 6).ToArray().Select(value => value.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
    public byte ReadRoml(ushort offset) => 0xFF;
    public byte ReadRomh(ushort offset) => 0xFF;

    public byte ReadIo1(byte offset)
    {
        if (offset == 1) return (byte)(_enabled ? 1 : 0);
        if (!_enabled || offset > 15) return 0xFF;
        return offset switch
        {
            2 => (byte)_pointer,
            3 => (byte)(_pointer >> 8),
            >= 4 and <= 7 => ReadPage(offset & 1),
            >= 8 and <= 11 => ReadFrame(offset & 1),
            12 => _assignedAddress[4],
            13 => _assignedAddress[5],
            14 => Mk3Checksum,
            15 => (byte)((_assignedAddress[4] + _assignedAddress[5] + Mk3Checksum) ^ 0xAA),
            _ => 0xFF
        };
    }

    private byte Mk3Checksum => (byte)(_assignedAddress[4] ^ _assignedAddress[5] ^ 0x55);

    public void WriteIo1(byte offset, byte value)
    {
        if (offset == 1) { _enabled = (value & 1) != 0; return; }
        if (!_enabled || offset > 15) return;
        switch (offset)
        {
            case 2: _pointer = (ushort)((_pointer & 0xFF00) | value); break;
            case 3: _pointer = (ushort)((_pointer & 0xFF) | value << 8); break;
            case >= 4 and <= 7: WritePage(offset & 1, value); break;
            case >= 8 and <= 11: WriteFrame(value); break;
            case 12: _txCommand = (ushort)((_txCommand & 0xFF00) | value); break;
            case 13: _txCommand = (ushort)((_txCommand & 0xFF) | value << 8); break;
            case 14: _txLength = (ushort)((_txLength & 0xFF00) | value); break;
            case 15:
                _txLength = (ushort)((_txLength & 0xFF) | value << 8);
                int maxLength = (_txCommand & 0x1000) != 0 ? 1518 : 1514;
                _txBidError = _txLength < 4 || _txLength > maxLength;
                _transmit = _txBidError ? null : new byte[_txLength];
                _txOffset = 0;
                break;
        }
    }

    private int PageAddress(int high)
    {
        int address = (_pointer & 0x0FFE) + high;
        if ((_pointer & 0x8000) != 0)
            _pointer = (ushort)((_pointer & 0xF000) | ((_pointer + 1) & 0x0FFF));
        return address;
    }

    private byte ReadPage(int high)
    {
        int address = PageAddress(high);
        if (address == 0) return 0x0E;
        if (address == 1) return 0x63;
        if (address is 0x124 or 0x125)
        {
            LoadFrame();
            int mask = 1 << high;
            ushort status = _receive is not null && (_eventReadMask & mask) == 0 ? _rxStatus : (ushort)4;
            _eventReadMask |= mask;
            return (byte)(status >> (high * 8));
        }
        if (address == 0x138) return (byte)(_txBidError ? 0x98 : 0x18);
        if (address == 0x139) return _transmit is not null && _txOffset < _transmit.Length ? (byte)1 : (byte)0;
        return _page[address];
    }

    private void WritePage(int high, byte value)
    {
        int address = PageAddress(high);
        if (address is 0 or 1 or 0x124 or 0x125 or 0x138 or 0x139) return;
        if (address == 0x112 && ((_page[address] ^ value) & 0x40) != 0)
        {
            _receive = null;
            while (link.TryReceive(out _)) Interlocked.Increment(ref _rejectedFrames);
        }
        _page[address] = value;
        if (address == 0x114 && (value & 0x40) != 0) { ResetChip(); return; }
        if (address == 0x102 && (value & 0x40) != 0)
        {
            LoadFrame();
            _receive = null;
            _rxOffset = 0;
            _rxReadMask = 0;
            _page[address] &= 0xBF;
        }
        if (address == 0x112) TryTransmit();
    }

    private void LoadFrame()
    {
        if (_receive is not null) return;
        while (link.TryReceive(out byte[]? frame) && frame is not null)
        {
            bool runt = frame.Length < 60;
            if ((_page[0x112] & 0x40) == 0 || frame.Length < 6 || frame.Length > 1514)
            {
                Interlocked.Increment(ref _rejectedFrames);
                continue;
            }
            bool broadcast = frame.AsSpan(0, 6).SequenceEqual(new byte[] { 255, 255, 255, 255, 255, 255 });
            bool individual = frame.AsSpan(0, 6).SequenceEqual(_page.AsSpan(0x158, 6));
            bool multicast = (frame[0] & 1) != 0;
            int hash = AddressHash(frame.AsSpan(0, 6));
            bool hashEnabled = multicast ? (_page[0x105] & 0x02) != 0 : (_page[0x104] & 0x40) != 0;
            bool hashed = !broadcast && hashEnabled && (_page[0x150 + (hash >> 3)] & (1 << (hash & 7))) != 0;
            // Tabela 26 CS8900A: jeden szczególny zestaw filtrów zgłasza broadcast także jako Hashed.
            bool hashedBroadcast = broadcast && (_page[0x104] & 0xC0) == 0x40 && _page[0x105] == 0x0F &&
                BinaryPrimitives.ReadUInt64LittleEndian(_page.AsSpan(0x150)) == (1UL << 47);
            bool accept = (_page[0x104] & 0x80) != 0 ||
                (broadcast && (_page[0x105] & 0x08) != 0) ||
                (individual && !broadcast && (_page[0x105] & 0x04) != 0) || hashed;
            if (!accept || (_page[0x105] & (runt ? 0x20 : 1)) == 0)
            {
                Interlocked.Increment(ref _rejectedFrames);
                continue;
            }
            Interlocked.Increment(ref _receivedFrames);
            _rxStatus = hashed && !runt
                ? (ushort)(0x0304 | (hash << 10) | (multicast ? 0 : 0x40))
                : (ushort)((runt ? 0x2004 : 0x0104) | (broadcast ? (hashedBroadcast ? 0x0A00 : 0x0800) : individual ? 0x0400 : 0));
            _eventReadMask = 0;
            _receive = new byte[4 + ((frame.Length + 1) & ~1)];
            _receive[0] = (byte)_rxStatus;
            _receive[1] = (byte)(_rxStatus >> 8);
            _receive[2] = (byte)frame.Length;
            _receive[3] = (byte)(frame.Length >> 8);
            frame.CopyTo(_receive, 4);
            _rxOffset = 0;
            _rxReadMask = 0;
            return;
        }
    }

    private static int AddressHash(ReadOnlySpan<byte> address)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in address)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
        }
        return (int)(crc >> 26);
    }

    private byte ReadFrame(int high)
    {
        LoadFrame();
        if (_receive is null) return 0;
        byte result = _receive[_rxOffset + high];
        _rxReadMask |= 1 << high;
        if (_rxReadMask == 3)
        {
            _rxReadMask = 0;
            _rxOffset += 2;
            if (_rxOffset >= _receive.Length) { _receive = null; _rxOffset = 0; }
        }
        return result;
    }

    private void WriteFrame(byte value)
    {
        if (_transmit is null || _txOffset >= _transmit.Length) return;
        _transmit[_txOffset++] = value;
        TryTransmit();
    }

    private void TryTransmit()
    {
        if (_transmit is not null && _txOffset == _transmit.Length && (_page[0x112] & 0x80) != 0)
        {
            if ((_txCommand & 0x2000) == 0 && _transmit.Length < 60)
            {
                var padded = new byte[60];
                _transmit.CopyTo(padded, 0);
                link.Send(padded);
            }
            else link.Send(_transmit);
            Interlocked.Increment(ref _sentFrames);
            _transmit = null;
        }
    }

    private void ResetChip()
    {
        while (link.TryReceive(out _)) { }
        Array.Clear(_page);
        _assignedAddress.CopyTo(_page, 0x158);
        _transmit = null;
        _receive = null;
        _txLength = 0;
        _txCommand = 0;
        _txBidError = false;
        _txOffset = 0;
        _rxOffset = 0;
        _rxReadMask = 0;
    }

    public void Reset() { _enabled = false; _pointer = 0; ResetChip(); }
    public void Dispose() => link.Dispose();
}
