using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>ZX8302 RTC/IPC/Microdrive register HLE and latched interrupt sources.</summary>
public sealed class Zx8302Peripheral : IDevice
{
    public const uint BaseAddress = 0x18000;
    public const long CyclesPerFrame = 150_000;
    private readonly Zx8301Video _video;
    private readonly Action<int> _setInterruptLevel;
    private long _cycleRemainder;
    private long _rtcCycles;
    private uint _rtcSeconds;
    private byte _pending;
    private byte _mask;
    private byte _videoMode;
    private byte _control;
    private byte _transmitControl;
    private byte _microdriveData;
    private byte _microdriveStatus;
    private long _microdriveCycleRemainder;
    private readonly QlMicrodriveImage?[] _drives = new QlMicrodriveImage?[2];
    private readonly bool[] _driveWritable = new bool[2];
    private readonly bool[] _driveDirty = new bool[2];
    private readonly int[] _drivePosition = new int[2];
    private byte _driveData;
    public int InterruptLevel { get; private set; }

    public Zx8302Peripheral(Zx8301Video video, Action<int> setInterruptLevel, uint rtcSeconds = 0)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _setInterruptLevel = setInterruptLevel ?? throw new ArgumentNullException(nameof(setInterruptLevel));
        _rtcSeconds = rtcSeconds;
        Ipc = new QlIpcHle();
    }

    public string Name => "Sinclair QL ZX8302";
    public QlIpcHle Ipc { get; }
    public byte VideoMode => _videoMode;
    public byte PendingInterrupts => _pending;
    public byte InterruptMask => _mask;
    public byte Control => _control;
    public byte MicrodriveData => _microdriveData;
    public uint RtcSeconds => _rtcSeconds;
    public long CyclesIntoFrame => _cycleRemainder;
    public bool IsMicrodriveReady(int index) => _drives[index] is not null;
    public QlMicrodriveImage? GetMicrodriveImage(int index) => _drives[index];
    public bool IsMicrodriveWriteProtected(int index) => _drives[index] is not null && !_driveWritable[index];
    public bool IsMicrodriveMotorOn => (_transmitControl & 0x18) == 0x10;
    public void SetMicrodriveWritable(int index, bool writable) { if (_drives[index] is not null) _driveWritable[index] = writable; }
    public bool ConsumeDriveDirty(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 2u);
        bool dirty = _driveDirty[index];
        _driveDirty[index] = false;
        return dirty;
    }

    public void SignalInterrupt(byte sources)
    {
        _pending |= (byte)(sources & 0x1F);
        UpdateInterrupt();
    }

    public void InsertMicrodrive(int index, QlMicrodriveImage image, bool writable)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 2u);
        ArgumentNullException.ThrowIfNull(image);
        _drives[index] = image;
        _driveWritable[index] = writable;
        _driveDirty[index] = false;
        _drivePosition[index] = 0;
    }

    public QlMicrodriveImage? EjectMicrodrive(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 2u);
        QlMicrodriveImage? image = _drives[index];
        _drives[index] = null;
        _driveWritable[index] = false;
        _driveDirty[index] = false;
        _drivePosition[index] = 0;
        return image;
    }

    public byte Read(uint address)
    {
        uint offset = address & 0xFF;
        if (offset <= 3) return (byte)(_rtcSeconds >> ((3 - (int)offset) * 8));
        return offset switch
        {
            0x20 => ReadControlStatus(),
            0x21 => (byte)(_pending | _mask),
            0x22 => ReadDriveData(),
            0x23 => ReadDriveData(),
            _ => 0xFF
        };
    }

    public void Write(uint address, byte value)
    {
        uint offset = address & 0xFF;
        switch (offset)
        {
            case 0x02: _transmitControl = value; break;
            case 0x03: Ipc.WriteNibble(value); break;
            case 0x20: _control = value; break;
            case 0x21:
                _mask = (byte)(value & 0xE0);
                break;
            case 0x22: case 0x23: _microdriveData = value; _driveData = value; _pending |= 0x04; break;
            case 0x63: _videoMode = value; break;
        }
        UpdateInterrupt();
    }

    public void Advance(long cycles)
    {
        _cycleRemainder += cycles;
        while (_cycleRemainder >= CyclesPerFrame)
        {
            _cycleRemainder -= CyclesPerFrame;
            _pending |= 0x08;
            _video.AdvanceFrame();
            UpdateInterrupt();
        }
        _rtcCycles += cycles;
        while (_rtcCycles >= SinclairQlProfile.CpuClockHz)
        {
            _rtcCycles -= SinclairQlProfile.CpuClockHz;
            _rtcSeconds++;
        }
        AdvanceMicrodrive(cycles);
    }

    public void Reset()
    {
        _cycleRemainder = _rtcCycles = _microdriveCycleRemainder = 0;
        _pending = _mask = _videoMode = _control = _microdriveData = _microdriveStatus = 0;
        _transmitControl = 0;
        Array.Clear(_drivePosition);
        Ipc.Reset();
        _video.ResetFlashPhase();
        UpdateInterrupt();
    }

    public byte AcknowledgeInterrupt(int level)
    {
        if (level == 2) _pending &= unchecked((byte)~0x08); // acknowledge only the ZX8301 frame source
        else if (level == 1) _pending &= unchecked((byte)~0x17);
        UpdateInterrupt();
        return 0xFF;
    }

    public Zx8302Snapshot Capture() => new(_cycleRemainder, _rtcCycles, _rtcSeconds, _pending, _mask, _videoMode,
        _control, _transmitControl, _microdriveData, _microdriveStatus, _microdriveCycleRemainder, _driveData,
        (int[])_drivePosition.Clone(), _drives.Select(static drive => drive?.CopyStream()).ToArray(),
        (bool[])_driveWritable.Clone(), Ipc.Capture(), _video.Capture());

    public void Restore(Zx8302Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _cycleRemainder = snapshot.CycleRemainder; _rtcCycles = snapshot.RtcCycles; _rtcSeconds = snapshot.RtcSeconds;
        _pending = snapshot.Pending; _mask = snapshot.Mask; _videoMode = snapshot.VideoMode; _control = snapshot.Control;
        _transmitControl = snapshot.TransmitControl; _microdriveData = snapshot.MicrodriveData;
        _microdriveStatus = snapshot.MicrodriveStatus; _microdriveCycleRemainder = snapshot.MicrodriveCycleRemainder;
        _driveData = snapshot.DriveData;
        Array.Copy(snapshot.DrivePositions, _drivePosition, 2);
        Array.Copy(snapshot.DriveWritable, _driveWritable, 2);
        Array.Clear(_driveDirty);
        for (int i = 0; i < 2; i++) _drives[i] = snapshot.DriveStreams[i] is { } bytes ? QlMicrodriveImage.Parse(bytes) : null;
        Ipc.Restore(snapshot.Ipc); _video.Restore(snapshot.Video); UpdateInterrupt();
    }

    private byte ReadControlStatus()
    {
        byte status = _microdriveStatus;
        int selected = (_control & 1) == 0 ? 0 : 1;
        if (_drives[selected] is not null) status |= 0x04;
        if (Ipc.ResponseReady)
        {
            status |= 0x40;
            if (Ipc.ReadResponseBit()) status |= 0x80;
        }
        return status;
    }

    private byte ReadDriveData()
    {
        byte value = _driveData;
        _microdriveStatus &= unchecked((byte)~0x04);
        _pending &= unchecked((byte)~0x02);
        UpdateInterrupt();
        return value;
    }

    private void AdvanceMicrodrive(long cycles)
    {
        if ((_transmitControl & 0x18) != 0x10) return; // PC_TCTRL selects microdrive mode
        _microdriveCycleRemainder += cycles;
        int selected = (_control & 1) == 0 ? 0 : 1;
        while (_microdriveCycleRemainder >= 300)
        {
            _microdriveCycleRemainder -= 300; // 40 us per byte at 7.5 MHz
            QlMicrodriveImage? drive = _drives[selected];
            if (drive is null) { _microdriveStatus |= 0x08; _pending |= 0x01; UpdateInterrupt(); continue; }
            int position = _drivePosition[selected];
            if ((_control & 0x04) != 0 && _driveWritable[selected]) { drive.WriteByte(position, _driveData); _driveDirty[selected] = true; }
            else _driveData = drive.ReadByte(position);
            position++;
            if (position == QlMicrodriveImage.StreamLength) { position = 0; _pending |= 0x01; _microdriveStatus |= 0x08; }
            else _microdriveStatus &= unchecked((byte)~0x08);
            _drivePosition[selected] = position;
            _microdriveStatus |= 0x04; // RXRD: a byte is ready to consume
            _pending |= 0x02;
            UpdateInterrupt();
        }
    }

    private void UpdateInterrupt()
    {
        bool framePending = (_pending & 0x08) != 0;
        bool gap = (_pending & 0x01) != 0 && (_mask & 0x20) == 0;
        bool interfacePending = (_pending & 0x02) != 0 && (_mask & 0x40) == 0;
        bool transmit = (_pending & 0x04) != 0 && (_mask & 0x80) == 0;
        bool external = (_pending & 0x10) != 0;
        InterruptLevel = framePending ? 2 : gap || interfacePending || transmit || external ? 1 : 0;
        _setInterruptLevel(InterruptLevel);
    }
}

public sealed record Zx8302Snapshot(long CycleRemainder, long RtcCycles, uint RtcSeconds, byte Pending, byte Mask,
    byte VideoMode, byte Control, byte TransmitControl, byte MicrodriveData, byte MicrodriveStatus,
    long MicrodriveCycleRemainder, byte DriveData, int[] DrivePositions, byte[]?[] DriveStreams,
    bool[] DriveWritable, QlIpcSnapshot Ipc, Zx8301VideoSnapshot Video);
