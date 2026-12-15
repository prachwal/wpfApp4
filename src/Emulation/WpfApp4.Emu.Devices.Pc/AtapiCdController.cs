using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>
/// ATAPI CD-ROM drive (device 0) on the secondary IDE channel: ports 170h-177h and 376h, IRQ 15, PIO transfers only.
/// Sources: SFF-8020i "ATA Packet Interface for CD-ROMs" 2.6 (packet protocol, interrupt reason, command set, sense data) and
/// ATA/ATAPI-4 (T13/1153D) for the register file, SRST, EXECUTE DEVICE DIAGNOSTIC, DEVICE RESET, IDENTIFY PACKET DEVICE and the ATAPI
/// signature; MMC-2 (SFF-8090) for READ TOC format 1 and the mode page 2Ah; SPC-2 for REQUEST SENSE / INQUIRY.
/// Commands: TEST UNIT READY, REQUEST SENSE, INQUIRY, START STOP UNIT, PREVENT/ALLOW MEDIUM REMOVAL, READ CAPACITY, READ(10), READ(12), READ TOC,
/// READ SUB-CHANNEL, MODE SENSE(10), MODE SELECT(10) (parameters taken and ignored), SEEK(10), SYNCHRONIZE CACHE, SEND DIAGNOSTIC.
/// Not modelled: DMA (a PACKET with the DMA bit aborts, as the spec requires of a drive without it), audio, overlapped commands, READ CD,
/// timing (a command finishes at once, BSY is never visible between the packet and its status), a second device on the channel.
/// A disc is read only; the host swaps it with <see cref="SetMedia"/> (also from the UI thread), the guest only locks it (PREVENT) or ejects it (START STOP, LoEj).
/// </summary>
public sealed class AtapiCdController(Action? requestIrq15 = null) : IPortMapped
{
    /// <summary>ATA status register bits (ATA/ATAPI-4 7.15).</summary>
    private const byte Drdy = 0x40, Dsc = 0x10, Drq = 0x08, Err = 0x01, Bsy = 0x80;

    /// <summary>Interrupt reason register (SFF-8020i table 17): bit 0 CoD (1 = command/status), bit 1 IO (1 = to host).</summary>
    private const byte Cod = 0x01, Io = 0x02;

    private const int MaxByteLimit = 0xFFFE;
    private const int IdentifyBytes = 512;

    private readonly byte[] _packet = new byte[12];
    private int _packetLength;
    private byte[] _small = [];
    private int _smallPos;
    private long _readLba;
    private int _readLeft; // bytes of a READ still to send, in whole sectors
    private readonly byte[] _sector = new byte[IOpticalImage.SectorSize];
    private int _sectorPos = IOpticalImage.SectorSize;
    private byte[] _chunk = [];
    private int _chunkPos;
    private int _outLeft; // bytes the host still has to send in a data-out phase (MODE SELECT)
    private int _byteLimit = MaxByteLimit;
    private byte _error, _features, _sectorCount = 1, _sectorNumber = 1, _cylinderLow = 0x14, _cylinderHigh = 0xEB, _driveHead = 0xA0, _status, _control;
    private byte _senseKey, _asc, _ascq;
    private bool _highPending;
    private bool _locked;
    private ushort _lastWord;
    private Phase _phase;
    private long _clock;
    private long _activityAt = long.MinValue / 2;
    private volatile IOpticalImage? _image;
    private volatile bool _attention;

    private enum Phase { Idle, Packet, DataIn, DataOut }

    public string Name => "ATAPI CD-ROM (secondary IDE)";

    public IReadOnlyList<PortRange> Ports { get; } = [new(0x170, 0x177), new(0x376, 0x376)];

    public bool HasMedia => _image is not null;

    public bool CanCaptureState => _image is null or IIdentifiedOpticalImage;

    private string? MediaIdentity()
    {
        var image = _image;
        if (image is null) return null;
        if (image is IIdentifiedOpticalImage identified)
        {
            string identity = identified.GetContentIdentity();
            if (!string.IsNullOrWhiteSpace(identity)) return identity;
        }
        throw new NotSupportedException("Mounted optical image has no content identity.");
    }

    public AtapiCdControllerState CaptureState() => new(MediaIdentity(), (byte[])_packet.Clone(), _packetLength,
        (byte[])_small.Clone(), _smallPos, _readLba, _readLeft, (byte[])_sector.Clone(), _sectorPos,
        (byte[])_chunk.Clone(), _chunkPos, _outLeft, _byteLimit, _error, _features, _sectorCount,
        _sectorNumber, _cylinderLow, _cylinderHigh, _driveHead, _status, _control, _senseKey, _asc,
        _ascq, _highPending, _locked, _lastWord, (int)_phase, _clock, _activityAt, _attention);

    public void ValidateState(AtapiCdControllerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(state.MediaIdentity, MediaIdentity(), StringComparison.Ordinal)
            || state.Packet is not { Length: 12 } || state.PacketLength is < 0 or > 12
            || state.Small is null || state.Small.Length > 512 || state.SmallPos < 0 || state.SmallPos > state.Small.Length
            || state.Sector is not { Length: IOpticalImage.SectorSize } || state.SectorPos is < 0 or > IOpticalImage.SectorSize
            || state.Chunk is null || state.Chunk.Length > MaxByteLimit || state.ChunkPos < 0 || state.ChunkPos > state.Chunk.Length
            || state.ReadLba < 0 || state.ReadLeft < 0 || state.OutLeft < 0 || state.OutLeft > 65535
            || state.ByteLimit is < 2 or > MaxByteLimit || (state.ByteLimit & 1) != 0 || state.Phase is < 0 or > 3
            || (state.Phase == (int)Phase.Packet && state.PacketLength == 12)
            || (state.Phase == (int)Phase.DataIn && state.ChunkPos >= state.Chunk.Length)
            || (state.Phase == (int)Phase.DataOut && state.OutLeft == 0))
            throw new InvalidDataException("ATAPI state or mounted optical image does not match.");
    }

    public void RestoreState(AtapiCdControllerState state)
    {
        ValidateState(state);
        state.Packet.CopyTo(_packet, 0); _packetLength = state.PacketLength;
        _small = (byte[])state.Small.Clone(); _smallPos = state.SmallPos; _readLba = state.ReadLba; _readLeft = state.ReadLeft;
        state.Sector.CopyTo(_sector, 0); _sectorPos = state.SectorPos;
        _chunk = (byte[])state.Chunk.Clone(); _chunkPos = state.ChunkPos; _outLeft = state.OutLeft; _byteLimit = state.ByteLimit;
        _error = state.Error; _features = state.Features; _sectorCount = state.SectorCount; _sectorNumber = state.SectorNumber;
        _cylinderLow = state.CylinderLow; _cylinderHigh = state.CylinderHigh; _driveHead = state.DriveHead;
        _status = state.Status; _control = state.Control; _senseKey = state.SenseKey; _asc = state.Asc; _ascq = state.Ascq;
        _highPending = state.HighPending; _locked = state.Locked; _lastWord = state.LastWord; _phase = (Phase)state.Phase;
        _clock = state.Clock; _activityAt = state.ActivityAt; _attention = state.Attention;
    }

    /// <summary>The guest locked the tray with PREVENT MEDIUM REMOVAL; START STOP UNIT (LoEj) is refused until it allows removal or the drive resets.</summary>
    public bool RemovalPrevented => _locked;

    /// <summary>True for about 0.75 M cycles after a packet command (the drive light).</summary>
    public bool IsActive => _clock - _activityAt < 750_000;

    /// <summary>The guest ejected the disc (START STOP UNIT with LoEj); raised on the emulation thread after the disc is gone.</summary>
    public event Action? MediaEjectedByGuest;

    /// <summary>Puts a disc in (or takes it out, null). The next packet reports UNIT ATTENTION (medium may have changed) or NOT READY (no medium). Also called from the UI thread.</summary>
    public void SetMedia(IOpticalImage? image)
    {
        var old = Interlocked.Exchange(ref _image, image);
        _attention = true;
        if (!ReferenceEquals(old, image)) old?.Dispose();
    }

    public void Advance(long cycles) => _clock += Math.Max(0, cycles);

    private bool SlaveSelected => (_driveHead & 0x10) != 0;

    public byte In(ushort port)
    {
        if (port != 0x376 && SlaveSelected && port != 0x176) return 0; // no device 1 on the channel
        return port switch
        {
            0x170 => ReadDataByte(),
            0x171 => _error,
            0x172 => _sectorCount,
            0x173 => _sectorNumber,
            0x174 => _cylinderLow,
            0x175 => _cylinderHigh,
            0x176 => _driveHead,
            0x177 or 0x376 => SlaveSelected ? (byte)0 : _status,
            _ => 0xFF,
        };
    }

    public void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0x170: WriteDataBytes(value, null); break;
            case 0x171: _features = value; break;
            case 0x172: _sectorCount = value; break;
            case 0x173: _sectorNumber = value; break;
            case 0x174: _cylinderLow = value; break;
            case 0x175: _cylinderHigh = value; break;
            case 0x176: _driveHead = value; break;
            case 0x177: if (!SlaveSelected) ExecuteCommand(value); break;
            case 0x376:
                var wasReset = (_control & 4) != 0;
                _control = value;
                var inReset = (value & 4) != 0;
                if (inReset && !wasReset) { Reset(); _status = Bsy; } // SRST asserted: BSY at once (ATA/ATAPI-4 9.2)
                else if (!inReset && wasReset) _status = 0; // released: diagnostics done, ATAPI signature in the registers, DRDY clear (ATA/ATAPI-4 9.12)
                break;
        }
    }

    public ushort InWord(ushort port)
    {
        if (port != 0x170) return (ushort)(In(port) | (In(unchecked((ushort)(port + 1))) << 8));
        if (SlaveSelected || _phase != Phase.DataIn) return 0;
        return ReadDataWord();
    }

    public void OutWord(ushort port, ushort value)
    {
        if (port == 0x170) { WriteDataBytes((byte)value, (byte)(value >> 8)); return; }
        Out(port, (byte)value);
        Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }

    /// <summary>Device reset (SRST, DEVICE RESET, diagnostics): ATAPI signature 14h/EBh in the cylinder registers, error 01h (passed), prevent state cleared.</summary>
    public void Reset()
    {
        _phase = Phase.Idle;
        _status = 0;
        _error = 0x01;
        _sectorCount = _sectorNumber = 1;
        _cylinderLow = 0x14;
        _cylinderHigh = 0xEB;
        _driveHead = 0xA0;
        _highPending = false;
        _small = [];
        _chunk = [];
        _chunkPos = 0;
        _readLeft = 0;
        _packetLength = 0;
        _outLeft = 0;
        _locked = false;
        _senseKey = _asc = _ascq = 0;
    }

    private void ExecuteCommand(byte command)
    {
        _error = 0;
        switch (command)
        {
            case 0xA0: // PACKET
                if ((_features & 0x01) != 0) { AbortCommand(); break; } // DMA requested: not supported, command aborted (SFF-8020i 8.2.1)
                _byteLimit = _cylinderLow | (_cylinderHigh << 8);
                if (_byteLimit is 0 or 0xFFFF) _byteLimit = MaxByteLimit; // 0 is invalid and FFFFh odd: use the largest even count
                _byteLimit &= ~1;
                _phase = Phase.Packet;
                _packetLength = 0;
                _sectorCount = Cod; // interrupt reason: command packet expected, to the device
                _status = (byte)(Drdy | Dsc | Drq); // DRQ type 0 (IDENTIFY word 0 bits 6-5): no interrupt for the packet DRQ
                break;
            case 0xA1: BeginIdentifyPacket(); break;
            case 0x90: Reset(); RaiseIrq(); break; // EXECUTE DEVICE DIAGNOSTIC: signature and error 01h
            case 0x08: Reset(); RaiseIrq(); break; // DEVICE RESET (ATAPI only)
            case 0xEC: // IDENTIFY DEVICE: not for ATAPI. Aborted with the packet signature, which is how drivers tell ATAPI from ATA (ATA/ATAPI-4 8.12)
                SetSignature();
                AbortCommand();
                break;
            case 0xEF or 0xE1 or 0xE0 or 0xE7 or 0xE5 or 0xA2: // SET FEATURES, IDLE IMMEDIATE, STANDBY IMMEDIATE, FLUSH CACHE, CHECK POWER MODE, SERVICE
                _phase = Phase.Idle;
                _status = (byte)(Drdy | Dsc);
                RaiseIrq();
                break;
            default: AbortCommand(); break;
        }
    }

    private void SetSignature()
    {
        _sectorCount = _sectorNumber = 1;
        _cylinderLow = 0x14;
        _cylinderHigh = 0xEB;
    }

    private void AbortCommand()
    {
        _phase = Phase.Idle;
        _error = 0x04; // ABRT
        _status = (byte)(Drdy | Dsc | Err);
        RaiseIrq();
    }

    private void BeginIdentifyPacket()
    {
        var words = new ushort[256];
        words[0] = 0x8580; // ATAPI (15-14 = 10), CD-ROM device (12-8 = 05h), removable, DRQ within 3 ms (type 0), 12-byte packet
        PutString(words, 10, "WPFAPP0001", 10); // serial number, 20 characters
        PutString(words, 23, "1.0", 4); // firmware revision, 8 characters
        PutString(words, 27, "WPFAPP VIRTUAL CD-ROM", 20); // model number, 40 characters
        words[49] = 0x0A00; // IORDY supported, LBA supported
        words[53] = 0x0002; // words 64-70 valid
        words[64] = 0x0003; // PIO modes 3 and 4
        words[67] = 0x017F; // minimum PIO cycle time without IORDY, 383 ns
        words[68] = 0x0078; // minimum PIO cycle time with IORDY, 120 ns
        words[80] = 0x001E; // ATA/ATAPI-1 to -4
        var bytes = new byte[IdentifyBytes];
        for (var i = 0; i < 256; i++) BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), words[i]);
        _byteLimit = IdentifyBytes;
        StartTransfer(bytes, bytes.Length);
    }

    private static void PutString(ushort[] words, int offset, string text, int wordCount)
    {
        text = text.PadRight(wordCount * 2);
        for (var i = 0; i < wordCount; i++) words[offset + i] = (ushort)((text[i * 2] << 8) | text[(i * 2) + 1]); // first character in the high byte
    }

    private void WriteDataBytes(byte first, byte? second)
    {
        if (_phase == Phase.DataOut)
        {
            _outLeft -= second is null ? 1 : 2;
            if (_outLeft <= 0) CompleteOk();
            return;
        }

        if (_phase != Phase.Packet) return;
        _packet[_packetLength++] = first;
        if (second is { } s && _packetLength < _packet.Length) _packet[_packetLength++] = s;
        if (_packetLength >= _packet.Length)
        {
            _phase = Phase.Idle;
            _status = (byte)(Drdy | Dsc | Bsy);
            ExecutePacket();
        }
    }

    private void ExecutePacket()
    {
        _activityAt = _clock;
        var op = _packet[0];
        if (op == 0x03) { RequestSense(); return; }
        if (op == 0x12) { Inquiry(); return; } // INQUIRY works while a unit attention is pending (SPC-2 7.5)
        var image = _image;
        if (_attention) // the first other command after a disc change reports it (SFF-8020i 4.2): UNIT ATTENTION, or NOT READY when the tray is empty
        {
            _attention = false;
            CheckCondition(0x06, image is null ? (byte)0x3A : (byte)0x28, 0x00);
            return;
        }

        switch (op)
        {
            case 0x00 or 0x2B or 0x35: // TEST UNIT READY, SEEK(10), SYNCHRONIZE CACHE
                if (image is null) CheckCondition(0x02, 0x3A, 0x00); else CompleteOk();
                break;
            case 0x1D: CompleteOk(); break; // SEND DIAGNOSTIC: self test passes
            case 0x1E: // PREVENT/ALLOW MEDIUM REMOVAL works without a disc too
                _locked = (_packet[4] & 0x01) != 0;
                CompleteOk();
                break;
            case 0x1B: StartStop(image); break;
            case 0x25: ReadCapacity(image); break;
            case 0x28: ReadBlocks(image, BinaryPrimitives.ReadUInt32BigEndian(_packet.AsSpan(2)), BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(7))); break;
            case 0xA8: ReadBlocks(image, BinaryPrimitives.ReadUInt32BigEndian(_packet.AsSpan(2)), BinaryPrimitives.ReadUInt32BigEndian(_packet.AsSpan(6))); break;
            case 0x43: ReadToc(image); break;
            case 0x42: ReadSubChannel(image); break;
            case 0x5A: ModeSense(image); break;
            case 0x55: ModeSelect(); break;
            default: CheckCondition(0x05, 0x20, 0x00); break; // ILLEGAL REQUEST: invalid command operation code (also GET EVENT STATUS, GET CONFIGURATION)
        }
    }

    /// <summary>START STOP UNIT (SFF-8020i 6.30): bit 1 LoEj, bit 0 Start. LoEj with Start = 0 ejects, refused while the tray is locked.</summary>
    private void StartStop(IOpticalImage? image)
    {
        var loej = (_packet[4] & 0x02) != 0;
        var start = (_packet[4] & 0x01) != 0;
        if (!loej || start || image is null) { CompleteOk(); return; } // stop, spin up, or load with no mechanism to load from
        if (_locked) { CheckCondition(0x05, 0x53, 0x02); return; } // MEDIA REMOVAL PREVENTED
        var old = Interlocked.Exchange(ref _image, null);
        old?.Dispose();
        CompleteOk();
        MediaEjectedByGuest?.Invoke();
    }

    private void CheckCondition(byte key, byte asc, byte ascq)
    {
        _senseKey = key;
        _asc = asc;
        _ascq = ascq;
        _phase = Phase.Idle;
        _error = (byte)(key << 4); // sense key in bits 7-4 of the error register (SFF-8020i 4.1)
        _sectorCount = Cod | Io;
        _status = (byte)(Drdy | Dsc | Err);
        RaiseIrq();
    }

    private void CompleteOk()
    {
        _senseKey = _asc = _ascq = 0;
        _phase = Phase.Idle;
        _error = 0;
        _sectorCount = Cod | Io;
        _status = (byte)(Drdy | Dsc);
        RaiseIrq();
    }

    /// <summary>REQUEST SENSE: the stored sense data, or a pending unit attention when there is none; reading it clears it (SPC-2 7.20).</summary>
    private void RequestSense()
    {
        var data = new byte[18];
        var (key, asc, ascq) = (_senseKey, _asc, _ascq);
        if (key == 0 && _attention)
        {
            _attention = false;
            (key, asc, ascq) = (0x06, _image is null ? (byte)0x3A : (byte)0x28, (byte)0x00);
        }

        data[0] = 0x70; // current error, fixed format
        data[2] = key;
        data[7] = 10; // additional sense length
        data[12] = asc;
        data[13] = ascq;
        _senseKey = _asc = _ascq = 0;
        StartTransfer(data, _packet[4]);
    }

    private void Inquiry()
    {
        var data = new byte[36];
        data[0] = 0x05; // peripheral device type: CD-ROM
        data[1] = 0x80; // removable medium
        data[3] = 0x21; // ATAPI version 2 (SFF-8020i), response data format 1
        data[4] = 31; // additional length
        Encoding.ASCII.GetBytes("WPFAPP  ").CopyTo(data, 8);
        Encoding.ASCII.GetBytes("VIRTUAL CD-ROM  ").CopyTo(data, 16);
        Encoding.ASCII.GetBytes("1.0 ").CopyTo(data, 32);
        StartTransfer(data, _packet[4]);
    }

    private void ReadCapacity(IOpticalImage? image)
    {
        if (image is null) { CheckCondition(0x02, 0x3A, 0x00); return; }
        var data = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(data, (uint)(image.TotalSectors - 1)); // last LBA, not the count
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), IOpticalImage.SectorSize);
        StartTransfer(data, data.Length);
    }

    private void ReadBlocks(IOpticalImage? image, long lba, long count)
    {
        if (image is null) { CheckCondition(0x02, 0x3A, 0x00); return; }
        if (lba + count > image.TotalSectors) { CheckCondition(0x05, 0x21, 0x00); return; } // LOGICAL BLOCK ADDRESS OUT OF RANGE
        if (count == 0) { CompleteOk(); return; } // a zero transfer length is not an error (SFF-8020i 6.20)
        _readLba = lba;
        _readLeft = (int)Math.Min(count * IOpticalImage.SectorSize, int.MaxValue - IOpticalImage.SectorSize);
        _sectorPos = IOpticalImage.SectorSize;
        _small = [];
        _smallPos = 0;
        NextChunk();
    }

    /// <summary>READ TOC (SFF-8020i 6.23 / MMC-2): format 0 (tracks: one data track 1 from LBA 0, lead-out AAh) and format 1 (sessions). The format is in byte 2 bits 3-0, or bits 7-6 of byte 9 in the older form.</summary>
    private void ReadToc(IOpticalImage? image)
    {
        if (image is null) { CheckCondition(0x02, 0x3A, 0x00); return; }
        var msf = (_packet[1] & 0x02) != 0;
        var track = _packet[6];
        var format = _packet[2] & 0x0F;
        if (format == 0) format = _packet[9] >> 6;
        var allocation = BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(7));
        if (format == 1) // one session: first track 1, address 0 (00:02:00 in MSF)
        {
            var session = new byte[12];
            session[1] = 10;
            session[2] = 1;
            session[3] = 1;
            session[5] = 0x14;
            session[6] = 1;
            if (msf) session[10] = 2;
            StartTransfer(session, allocation);
            return;
        }

        if (format != 0 || (track > 1 && track != 0xAA)) { CheckCondition(0x05, 0x24, 0x00); return; } // INVALID FIELD IN CDB (no full TOC, no such track)
        var data = new byte[4 + (8 * 2)];
        data[1] = (byte)(data.Length - 2);
        data[2] = 1; // first track
        data[3] = 1; // last track
        void Entry(int at, byte number, long lba)
        {
            data[at + 1] = 0x14; // ADR 1, control 4: data track, copy not permitted
            data[at + 2] = number;
            if (msf)
            {
                var abs = lba + 150; // MSF includes the 2 s pregap
                data[at + 5] = (byte)(abs / 4500);
                data[at + 6] = (byte)(abs / 75 % 60);
                data[at + 7] = (byte)(abs % 75);
            }
            else BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at + 4), (uint)lba);
        }

        Entry(4, 1, 0);
        Entry(12, 0xAA, image.TotalSectors);
        if (track == 0xAA) { data = [.. data.AsSpan(0, 4), .. data.AsSpan(12, 8)]; data[1] = 10; }
        StartTransfer(data, allocation);
    }

    private void ReadSubChannel(IOpticalImage? image)
    {
        if (image is null) { CheckCondition(0x02, 0x3A, 0x00); return; }
        var data = new byte[4];
        data[1] = 0x15; // audio status: no current audio status to return (a data disc)
        StartTransfer(data, BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(7)));
    }

    /// <summary>MODE SENSE(10) (SFF-8020i 6.17): header with the medium type (01h 120 mm data, 70h door closed no disc) and the CD capabilities page 2Ah. Other pages: INVALID FIELD.</summary>
    private void ModeSense(IOpticalImage? image)
    {
        var page = _packet[2] & 0x3F;
        if ((_packet[2] >> 6) == 3) { CheckCondition(0x05, 0x39, 0x00); return; } // saved values are not supported
        if (page is not (0x2A or 0x3F)) { CheckCondition(0x05, 0x24, 0x00); return; }
        var data = new byte[8 + 20];
        data[2] = image is null ? (byte)0x70 : (byte)0x01;
        var caps = data.AsSpan(8);
        caps[0] = 0x2A;
        caps[1] = 0x12; // page length
        caps[2] = 0x03; // reads CD-R and CD-RW
        caps[4] = 0x70; // Mode 2 form 1 and 2, multisession; no audio play
        caps[6] = 0x29; // tray loading, eject, can lock
        caps[6] |= (byte)(_locked ? 0x02 : 0); // lock state
        BinaryPrimitives.WriteUInt16BigEndian(caps[8..], 1200); // maximum read speed, kB/s (about 8x)
        BinaryPrimitives.WriteUInt16BigEndian(caps[12..], 2048); // buffer size, kB
        BinaryPrimitives.WriteUInt16BigEndian(caps[14..], 1200); // current read speed
        BinaryPrimitives.WriteUInt16BigEndian(data, (ushort)(data.Length - 2));
        StartTransfer(data, BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(7)));
    }

    /// <summary>MODE SELECT(10): the parameter list is a data-out phase, taken and ignored (a read-only drive with fixed pages).</summary>
    private void ModeSelect()
    {
        var length = BinaryPrimitives.ReadUInt16BigEndian(_packet.AsSpan(7));
        if (length == 0) { CompleteOk(); return; }
        _outLeft = length;
        _phase = Phase.DataOut;
        _sectorCount = 0; // CoD 0, IO 0: data to the device
        _cylinderLow = (byte)length;
        _cylinderHigh = (byte)(length >> 8);
        _status = (byte)(Drdy | Dsc | Drq);
        RaiseIrq();
    }

    /// <summary>Starts a data-in transfer of a small answer, cut to the allocation length of the packet (SFF-8020i 4.1: never more than asked).</summary>
    private void StartTransfer(byte[] data, int allocationLength)
    {
        var length = Math.Min(Math.Max(allocationLength, 0), data.Length);
        _small = length < data.Length ? data[..length] : data;
        _smallPos = 0;
        _readLeft = 0;
        if (_small.Length == 0) { CompleteOk(); return; }
        NextChunk();
    }

    /// <summary>One DRQ block: at most the byte count limit the host set before PACKET, its length in the cylinder registers, IO = 1, interrupt; the last block is followed by the ending status.</summary>
    private void NextChunk()
    {
        var left = _readLeft > 0 ? _readLeft : _small.Length - _smallPos;
        if (left <= 0)
        {
            _small = [];
            _smallPos = 0;
            CompleteOk();
            return;
        }

        var n = Math.Min(Math.Max(_byteLimit, 2), left);
        _chunk = new byte[n];
        if (_readLeft > 0) FillFromImage(_chunk);
        else
        {
            Array.Copy(_small, _smallPos, _chunk, 0, n);
            _smallPos += n;
        }

        _chunkPos = 0;
        _cylinderLow = (byte)n;
        _cylinderHigh = (byte)(n >> 8);
        _sectorCount = Io; // CoD 0, IO 1: data to the host
        _phase = Phase.DataIn;
        _status = (byte)(Drdy | Dsc | Drq);
        RaiseIrq();
    }

    private void FillFromImage(byte[] target)
    {
        var image = _image;
        var filled = 0;
        while (filled < target.Length)
        {
            if (_sectorPos >= IOpticalImage.SectorSize)
            {
                if (image is null) _sector.AsSpan().Clear(); else image.ReadSector(_readLba, _sector);
                _readLba++;
                _sectorPos = 0;
            }

            var take = Math.Min(IOpticalImage.SectorSize - _sectorPos, target.Length - filled);
            Array.Copy(_sector, _sectorPos, target, filled, take);
            _sectorPos += take;
            filled += take;
        }

        _readLeft -= target.Length;
    }

    private ushort ReadDataWord()
    {
        if (_chunkPos >= _chunk.Length) return 0;
        var low = _chunk[_chunkPos++];
        var high = _chunkPos < _chunk.Length ? _chunk[_chunkPos++] : (byte)0;
        _lastWord = (ushort)(low | (high << 8));
        if (_chunkPos >= _chunk.Length) FinishChunk();
        return _lastWord;
    }

    private byte ReadDataByte()
    {
        if (_phase != Phase.DataIn) return 0;
        if (_highPending)
        {
            _highPending = false;
            return (byte)(_lastWord >> 8);
        }

        var word = ReadDataWord();
        _highPending = true;
        return (byte)word;
    }

    private void FinishChunk()
    {
        _chunk = [];
        _chunkPos = 0;
        _phase = Phase.Idle;
        _status = (byte)(Drdy | Dsc);
        NextChunk();
    }

    private void RaiseIrq()
    {
        if ((_control & 2) == 0) requestIrq15?.Invoke(); // nIEN masks INTRQ
    }
}
