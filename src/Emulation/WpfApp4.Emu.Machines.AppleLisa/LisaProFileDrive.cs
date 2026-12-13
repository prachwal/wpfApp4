using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.AppleLisa;

public sealed record LisaProFileDriveState(
    int Phase,
    byte[] Buffer,
    int BufferPos,
    int BufferLength,
    byte Command,
    int TargetBlock,
    byte RetryCount,
    byte SpareThreshold,
    long BlocksRead,
    long BlocksWritten);

/// <summary>
/// Apple ProFile (5 MB / 10 MB) and Lisa 2/10 Widget (10 MB) parallel hard drive connected to VIA2 (<see cref="AppleLisaBus.ParallelVia"/>).
/// Implements the 6-byte ProFile command protocol (Read, Write, Write+Verify, Write Spare Table) over Port A and Port B
/// handshake lines (OCD, BSY, CMD, R/W, PSTRB).
/// When no medium is attached, Port B idles high (OCD=1, BSY=1) so the boot ROM's ProFile probe exits immediately.
/// </summary>
public sealed class LisaProFileDrive
{
    public const byte MaskOcd = 0x01;    // PB0: 0 = cable/drive connected, 1 = open/disconnected
    public const byte MaskBsy = 0x02;    // PB1: 0 = drive busy, 1 = drive ready/idle
    public const byte MaskDen = 0x04;    // PB2: data enable (host output)
    public const byte MaskRw = 0x08;     // PB3: 1 = read from drive, 0 = write to drive
    public const byte MaskCmd = 0x10;    // PB4: 0 = host asserts /CMD, 1 = idle
    public const byte MaskParity = 0x20; // PB5: parity error indicator (1 = ok)
    public const byte MaskReset = 0x80;  // PB7: 0 = reset

    public const byte CmdRead = 0x00;
    public const byte CmdWrite = 0x01;
    public const byte CmdWriteVerify = 0x02;
    public const byte CmdWriteSpareTable = 0x03;

    private const byte HandshakeAck = 0x55;
    private const byte RespCmdReady = 0x01;
    private const byte RespReadReady = 0x02;
    private const byte RespWriteReady = 0x03;
    private const byte RespWriteVerifyReady = 0x04;
    private const byte RespStatusReady = 0x06;

    private enum ProtocolPhase
    {
        Idle = 0,
        WaitCmdAck = 1,
        ReceiveCommand = 2,
        WaitDataAck = 3,
        SendStatusAndBlock = 4,
        ReceiveBlock = 5,
        WaitWriteStatusAck = 6,
        SendWriteStatus = 7
    }

    private readonly Via6522 _via;
    private readonly bool _hasWidget;
    private readonly byte[] _buffer = new byte[4 + LisaProFileImage.BlockSize]; // 4-byte status + 532-byte block
    private LisaProFileImage? _image;
    private ProtocolPhase _phase = ProtocolPhase.Idle;
    private int _bufferPos;
    private int _bufferLength;
    private byte _command;
    private int _targetBlock;
    private byte _retryCount;
    private byte _spareThreshold;
    private bool _lastCmdLow;
    private bool _lastCa2;

    public LisaProFileDrive(Via6522 parallelVia, bool hasWidget = false)
    {
        ArgumentNullException.ThrowIfNull(parallelVia);
        _via = parallelVia;
        _hasWidget = hasWidget;
        _via.PortBOutputChanged += OnPortBOutputChanged;
        _via.PortAOutputChanged += OnPortAOutputChanged;
        _via.Ca2OutputChanged += OnCa2OutputChanged;
        UpdatePortBInput();
    }

    public bool IsWidget => _hasWidget;
    public LisaProFileImage? Image => _image;
    public bool DriveAttached => _image is not null;
    public long BlocksRead { get; private set; }
    public long BlocksWritten { get; private set; }

    public bool Insert(LisaProFileImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (_image is not null) return false;
        _image = image;
        ResetProtocol();
        return true;
    }

    public LisaProFileImage? Eject()
    {
        LisaProFileImage? ejected = _image;
        _image = null;
        ResetProtocol();
        return ejected;
    }

    public void Reset()
    {
        ResetProtocol();
    }

    public LisaProFileDriveState Capture() => new(
        (int)_phase,
        (byte[])_buffer.Clone(),
        _bufferPos,
        _bufferLength,
        _command,
        _targetBlock,
        _retryCount,
        _spareThreshold,
        BlocksRead,
        BlocksWritten);

    public void Restore(LisaProFileDriveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Buffer is null || state.Buffer.Length != _buffer.Length || state.Phase is < 0 or > 7)
            throw new ArgumentException("Invalid Lisa ProFile drive state.", nameof(state));
        state.Buffer.CopyTo(_buffer, 0);
        _phase = (ProtocolPhase)state.Phase;
        _bufferPos = Math.Clamp(state.BufferPos, 0, _buffer.Length);
        _bufferLength = Math.Clamp(state.BufferLength, 0, _buffer.Length);
        _command = state.Command;
        _targetBlock = state.TargetBlock;
        _retryCount = state.RetryCount;
        _spareThreshold = state.SpareThreshold;
        BlocksRead = state.BlocksRead;
        BlocksWritten = state.BlocksWritten;
        UpdatePortBInput();
    }

    private void ResetProtocol()
    {
        _phase = ProtocolPhase.Idle;
        _bufferPos = _bufferLength = 0;
        _command = 0;
        _targetBlock = 0;
        _retryCount = _spareThreshold = 0;
        _lastCmdLow = false;
        _lastCa2 = _via.Ca2;
        UpdatePortBInput();
    }

    // perf-reviewed 2026-12-13: only runs on VIA2 Port B writes/changes; when no image is attached it exits after one null check.
    private void OnPortBOutputChanged(byte output) => SyncControlLines();

    public void SyncControlLines()
    {
        if (_image is null) return;
        bool cmdLow = (_via.PortBDirection & MaskCmd) != 0 && (_via.PortBOutput & MaskCmd) == 0;
        if (cmdLow && !_lastCmdLow)
        {
            if (_phase is ProtocolPhase.Idle or ProtocolPhase.SendStatusAndBlock or ProtocolPhase.SendWriteStatus)
            {
                _phase = ProtocolPhase.WaitCmdAck;
                _via.PortAInput = RespCmdReady;
                PulseCa1();
            }
            else if (_phase is ProtocolPhase.WaitDataAck or ProtocolPhase.WaitWriteStatusAck)
            {
                PulseCa1();
            }
        }
        else if (!cmdLow && _lastCmdLow)
        {
            if (_phase == ProtocolPhase.WaitCmdAck) _phase = ProtocolPhase.Idle;
            else if (_phase is ProtocolPhase.ReceiveCommand or ProtocolPhase.SendStatusAndBlock or ProtocolPhase.ReceiveBlock or ProtocolPhase.SendWriteStatus) PulseCa1();
        }
        _lastCmdLow = cmdLow;
        UpdatePortBInput();
    }

    private void OnPortAOutputChanged(byte output)
    {
        if (_image is null || _via.PortADirection != 0xFF) return;
        if (_phase is ProtocolPhase.WaitCmdAck or ProtocolPhase.WaitDataAck or ProtocolPhase.WaitWriteStatusAck)
            HandleHostAck(output);
    }

    private void OnCa2OutputChanged(bool level)
    {
        if (_image is null) { _lastCa2 = level; return; }
        // Falling edge on CA2 (PSTRB) clocks each command/data byte in Receive* (DDRA=$FF) and Send* (DDRA=$00).
        bool falling = _lastCa2 && !level;
        _lastCa2 = level;
        if (!falling) return;

        if (_via.PortADirection == 0xFF)
        {
            if (_phase is ProtocolPhase.ReceiveCommand or ProtocolPhase.ReceiveBlock)
                HandleHostDataByte(_via.PortAOutput);
        }
        else if (_via.PortADirection == 0)
        {
            if (_phase == ProtocolPhase.SendStatusAndBlock)
                AdvanceSendBuffer();
            else if (_phase == ProtocolPhase.SendWriteStatus)
                AdvanceWriteStatus();
        }
    }

    private void HandleHostAck(byte value)
    {
        if (value != HandshakeAck) return;
        switch (_phase)
        {
            case ProtocolPhase.WaitCmdAck:
                _phase = ProtocolPhase.ReceiveCommand;
                _bufferPos = 0;
                _bufferLength = 6;
                break;

            case ProtocolPhase.WaitDataAck:
                if (_command == CmdRead)
                {
                    PrepareReadResponse();
                    _phase = ProtocolPhase.SendStatusAndBlock;
                    _bufferPos = 0;
                    _via.PortAInput = _buffer[0];
                    PulseCa1();
                }
                else
                {
                    _phase = ProtocolPhase.ReceiveBlock;
                    _bufferPos = 0;
                    _bufferLength = LisaProFileImage.BlockSize;
                }
                break;

            case ProtocolPhase.WaitWriteStatusAck:
                _phase = ProtocolPhase.SendWriteStatus;
                _bufferPos = 0;
                _via.PortAInput = _buffer[0];
                PulseCa1();
                break;
        }
        UpdatePortBInput();
    }

    private void HandleHostDataByte(byte value)
    {
        switch (_phase)
        {
            case ProtocolPhase.ReceiveCommand:
                _buffer[_bufferPos++] = value;
                if (_bufferPos == 6)
                {
                    _command = _buffer[0];
                    _targetBlock = (_buffer[1] << 16) | (_buffer[2] << 8) | _buffer[3];
                    _retryCount = _buffer[4];
                    _spareThreshold = _buffer[5];
                    _phase = ProtocolPhase.WaitDataAck;
                    _via.PortAInput = _command switch
                    {
                        CmdWrite => RespWriteReady,
                        CmdWriteVerify => RespWriteVerifyReady,
                        _ => RespReadReady
                    };
                    PulseCa1();
                }
                break;

            case ProtocolPhase.ReceiveBlock:
                _buffer[_bufferPos++] = value;
                if (_bufferPos == LisaProFileImage.BlockSize)
                {
                    ExecuteWrite();
                    _phase = ProtocolPhase.WaitWriteStatusAck;
                    _via.PortAInput = RespStatusReady;
                    PulseCa1();
                }
                break;
        }
        UpdatePortBInput();
    }

    private static int MapBlock(int block) => (block & ~15) | ((block * 13) & 15);

    private void PrepareReadResponse()
    {
        Array.Clear(_buffer, 0, 4);
        if (_image is not null && _targetBlock == 0x00FF_FFFF)
        {
            PrepareIdBlock(_buffer.AsSpan(4, LisaProFileImage.BlockSize), _image.BlockCount, _hasWidget);
            BlocksRead++;
        }
        else if (_image is not null && _image.TryReadBlock(MapBlock(_targetBlock), _buffer.AsSpan(4, LisaProFileImage.BlockSize)))
        {
            BlocksRead++;
        }
        else
        {
            _buffer[0] = 0x01; // operation failed
            _buffer[1] = 0x04; // block out of range
            Array.Clear(_buffer, 4, LisaProFileImage.BlockSize);
        }
        _bufferLength = 4 + LisaProFileImage.BlockSize;
    }

    private static void PrepareIdBlock(Span<byte> block532, int blockCount, bool isWidget)
    {
        block532.Clear();
        Span<byte> data = block532[LisaProFileImage.TagSize..];
        ReadOnlySpan<byte> name = isWidget ? "WIDGET       "u8 : "PROFILE      "u8;
        name.CopyTo(data);
        data[16] = 0x03;
        data[17] = 0x98;
        data[18] = (byte)(blockCount >> 16);
        data[19] = (byte)(blockCount >> 8);
        data[20] = (byte)blockCount;
        data[21] = 0x02; // 532 bytes/sector
        data[22] = 0x14;
        data[23] = 0x20; // 32 spare sectors
    }

    private void ExecuteWrite()
    {
        Array.Clear(_buffer, 0, 4);
        if (_command == CmdWriteSpareTable)
        {
            // Spare-table update is accepted as a no-op status success.
            return;
        }

        if (_image is null || _image.WriteProtected)
        {
            _buffer[0] = 0x01;
            _buffer[1] = 0x20; // write protected / drive unavailable
            return;
        }

        if (_image.TryWriteBlock(MapBlock(_targetBlock), _buffer.AsSpan(0, LisaProFileImage.BlockSize)))
        {
            BlocksWritten++;
        }
        else
        {
            _buffer[0] = 0x01;
            _buffer[1] = 0x04; // block out of range
        }
    }

    private void AdvanceSendBuffer()
    {
        _bufferPos++;
        if (_bufferPos < _bufferLength)
        {
            _via.PortAInput = _buffer[_bufferPos];
        }
        else
        {
            _phase = ProtocolPhase.Idle;
            UpdatePortBInput();
        }
    }

    private void AdvanceWriteStatus()
    {
        _bufferPos++;
        if (_bufferPos < 4)
        {
            _via.PortAInput = _buffer[_bufferPos];
        }
        else
        {
            _phase = ProtocolPhase.Idle;
            UpdatePortBInput();
        }
    }

    private void PulseCa1()
    {
        _via.SetCa1(false);
        _via.SetCa1(true);
    }

    private void UpdatePortBInput()
    {
        if (_image is null)
        {
            // Unattached parallel port idles high (OCD=1, BSY=1) so the ROM's ProFile probe exits immediately.
            _via.PortBInput = 0xFF;
            return;
        }

        byte input = unchecked((byte)~MaskOcd); // OCD=0 (connected); BSY=1 and pull-ups on PB2..PB7 idle high
        if (_lastCmdLow) input &= unchecked((byte)~MaskBsy); // BSY=0 while host asserts /CMD
        _via.PortBInput = input;
    }
}
