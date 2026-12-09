using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Machines.SinclairQl;

/// <summary>ZX8302 RTC/IPC/Microdrive register HLE and latched interrupt sources.</summary>
public sealed class Zx8302Peripheral : IDevice, ISerialMachinePort
{
    public const uint BaseAddress = 0x18000;
    public const long CyclesPerFrame = 150_000;
    private static readonly int[] SerialBaudRates = [75, 300, 600, 1200, 2400, 4800, 9600, 19200];
    private readonly Zx8301Video _video;
    private readonly Action<int> _setInterruptLevel;
    private long _cycleRemainder;
    private long _rtcCycles;
    private uint _rtcSeconds;
    private byte _pending;
    private byte _mask;
    private long _nextFrameBoundary = CyclesPerFrame;
    private byte _videoMode;
    private byte _control;
    private byte _transmitControl;
    private byte _microdriveData;
    private byte _microdriveStatus;
    private readonly Queue<byte> _serialTransmit = new();
    private long _serialTransmitCycles;
    private SerialDeviceLines? _serialDeviceLines;
    private long _microdriveCycleRemainder;
    private readonly QlMicrodriveImage?[] _drives = new QlMicrodriveImage?[2];
    private readonly bool[] _driveWritable = new bool[2];
    private readonly bool[] _driveDirty = new bool[2];
    private readonly int[] _drivePosition = new int[2];
    private readonly byte[] _driveTrackData = new byte[2];
    private byte _driveData;
    private int _selectedDrive = -1;
    public int InterruptLevel { get; private set; }
    public SerialLineSettings FarSettings { get; set; } = SerialLineSettings.Default;
    public bool HonorRts { get; set; }
    public bool WirePlug { get; set; }
    public SerialControlLines ComputerLines => new(Ipc.IsSerialChannelOpen(0), Ipc.IsSerialChannelOpen(1));
    public event Action<SerialByte>? FarReceived;

    public Zx8302Peripheral(Zx8301Video video, Action<int> setInterruptLevel, uint rtcSeconds = 0)
    {
        _video = video ?? throw new ArgumentNullException(nameof(video));
        _setInterruptLevel = setInterruptLevel ?? throw new ArgumentNullException(nameof(setInterruptLevel));
        _rtcSeconds = rtcSeconds;
        Sound = new QlSound();
        Ipc = new QlIpcHle(Sound.Start, Sound.Stop, () => Sound.IsPlaying);
    }

    public string Name => "Sinclair QL ZX8302";
    public QlIpcHle Ipc { get; }
    public QlSound Sound { get; }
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
    public bool IsMicrodriveMotorOn => (_transmitControl & 0x18) == 0x10 && _selectedDrive >= 0 && _drives[_selectedDrive] is not null;
    public int SelectedMicrodrive => _selectedDrive;
    public int SerialBaud => SerialBaudRates[_transmitControl & 0x07];
    public int SerialTransmitChannel => (_transmitControl >> 3) & 0x01;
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
        if (_selectedDrive == index) _selectedDrive = -1;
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
            0x22 => ReadDriveData(0),
            0x23 => ReadDriveData(1),
            _ => 0xFF
        };
    }

    public void Write(uint address, byte value)
    {
        uint offset = address & 0xFF;
        switch (offset)
        {
            case 0x02: _transmitControl = value; break;
            case 0x03: Ipc.WriteLink(value); break;
            case 0x20:
                if ((_control & 0x02) != 0 && (value & 0x02) == 0) ClockMicrodriveSelect((value & 0x01) != 0);
                _control = value;
                break;
            case 0x21:
                _mask = (byte)(value & 0xE0);
                _pending &= (byte)(0x1F & ~value);
                break;
            case 0x22:
                if ((_transmitControl & 0x10) == 0) QueueSerialTransmit(value);
                else { _microdriveData = value; _driveData = value; _pending |= 0x04; }
                break;
            case 0x23: _microdriveData = value; _driveData = value; _pending |= 0x04; break;
            case 0x63: _videoMode = value; break;
        }
        UpdateInterrupt();
    }

    // perf-reviewed 2026-12-09: Release best of 5, idle Advance(4), 20M calls: 225.48 -> 229.90 ms (+2%), 0 B -> 0 B.
    public void Advance(long cycles)
    {
        _cycleRemainder += cycles;
        if (_cycleRemainder >= _nextFrameBoundary)
        {
            if (_nextFrameBoundary == 0)
            {
                _nextFrameBoundary = CyclesPerFrame;
                UpdateInterrupt();
            }

            while (_cycleRemainder >= CyclesPerFrame)
            {
                _cycleRemainder -= CyclesPerFrame;
                _pending |= 0x08;
                _video.AdvanceFrame();
                Ipc.AdvanceKeyboardFrame();
                UpdateInterrupt();
            }
        }
        _rtcCycles += cycles;
        while (_rtcCycles >= SinclairQlProfile.CpuClockHz)
        {
            _rtcCycles -= SinclairQlProfile.CpuClockHz;
            _rtcSeconds++;
        }
        AdvanceMicrodrive(cycles);
        AdvanceSerialTransmit(cycles);
        Sound.Advance(cycles);
    }

    public void Reset()
    {
        _cycleRemainder = _rtcCycles = _microdriveCycleRemainder = _serialTransmitCycles = 0;
        _pending = _mask = _videoMode = _control = _microdriveData = _microdriveStatus = 0;
        _nextFrameBoundary = CyclesPerFrame;
        _transmitControl = 0;
        _selectedDrive = -1;
        Array.Clear(_drivePosition);
        Array.Clear(_driveTrackData);
        _serialTransmit.Clear();
        Ipc.Reset();
        Sound.Reset();
        _video.ResetFlashPhase();
        UpdateInterrupt();
    }

    public byte AcknowledgeInterrupt(int level)
    {
        // Cpu68000 consumes its latched level on IACK. Schedule the line refresh after that CPU step.
        if (level == 2 && InterruptLevel == 2) _nextFrameBoundary = 0;
        return 0xFF;
    }

    public Zx8302Snapshot Capture() => new(_cycleRemainder, _rtcCycles, _rtcSeconds, _pending, _mask, _videoMode,
        _control, _transmitControl, _microdriveData, _microdriveStatus, _microdriveCycleRemainder, _driveData,
        (int[])_drivePosition.Clone(), _drives.Select(static drive => drive?.CopyStream()).ToArray(),
        (bool[])_driveWritable.Clone(), Ipc.Capture(), _video.Capture(), _selectedDrive, (byte[])_driveTrackData.Clone(), Sound.Capture(),
        _serialTransmit.ToArray(), _serialTransmitCycles, _serialDeviceLines);

    public void Restore(Zx8302Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _cycleRemainder = snapshot.CycleRemainder; _rtcCycles = snapshot.RtcCycles; _rtcSeconds = snapshot.RtcSeconds;
        _pending = snapshot.Pending; _mask = snapshot.Mask; _videoMode = snapshot.VideoMode; _control = snapshot.Control;
        _nextFrameBoundary = CyclesPerFrame;
        _transmitControl = snapshot.TransmitControl; _microdriveData = snapshot.MicrodriveData;
        _microdriveStatus = snapshot.MicrodriveStatus; _microdriveCycleRemainder = snapshot.MicrodriveCycleRemainder;
        _selectedDrive = snapshot.SelectedDrive;
        _driveData = snapshot.DriveData;
        if (snapshot.DriveTrackData is { Length: 2 }) snapshot.DriveTrackData.CopyTo(_driveTrackData, 0);
        _serialTransmit.Clear();
        if (snapshot.SerialTransmit is not null) foreach (byte value in snapshot.SerialTransmit) _serialTransmit.Enqueue(value);
        _serialTransmitCycles = snapshot.SerialTransmitCycles;
        _serialDeviceLines = snapshot.SerialDeviceLines;
        Array.Copy(snapshot.DrivePositions, _drivePosition, 2);
        Array.Copy(snapshot.DriveWritable, _driveWritable, 2);
        Array.Clear(_driveDirty);
        for (int i = 0; i < 2; i++) _drives[i] = snapshot.DriveStreams[i] is { } bytes ? QlMicrodriveImage.Parse(bytes) : null;
        Ipc.Restore(snapshot.Ipc);
        if (snapshot.Sound is not null) Sound.Restore(snapshot.Sound);
        _video.Restore(snapshot.Video); UpdateInterrupt();
    }

    private byte ReadControlStatus()
    {
        byte status = _microdriveStatus;
        SerialDeviceLines lines = _serialDeviceLines ?? default;
        if (!lines.Dsr) status |= 0x10;
        if (!lines.Cts) status |= 0x20;
        return (byte)(status | Ipc.LinkStatus);
    }

    public bool TrySendToComputer(byte value) => Ipc.SelectedSerialChannel >= 0 && Ipc.EnqueueSerialByte(Ipc.SelectedSerialChannel, value);

    public void DiscardPending()
    {
        int channel = Ipc.SelectedSerialChannel;
        if (channel >= 0) Ipc.ClearSerialInput(channel);
    }

    public void SetDeviceLines(SerialDeviceLines? lines) => _serialDeviceLines = lines;

    private void QueueSerialTransmit(byte value)
    {
        if (_serialTransmit.Count < QlIpcHle.SerialQueueCapacity) _serialTransmit.Enqueue(value);
        else _pending |= 0x04;
    }

    private void AdvanceSerialTransmit(long cycles)
    {
        if ((_transmitControl & 0x10) != 0 || _serialTransmit.Count == 0) return;
        int baud = SerialBaudRates[_transmitControl & 0x07];
        long frameCycles = (11L * SinclairQlProfile.CpuClockHz + baud - 1) / baud;
        _serialTransmitCycles += cycles;
        while (_serialTransmit.Count > 0 && _serialTransmitCycles >= frameCycles)
        {
            _serialTransmitCycles -= frameCycles;
            byte value = _serialTransmit.Dequeue();
            if (WirePlug && Ipc.SelectedSerialChannel >= 0) _ = Ipc.EnqueueSerialByte(Ipc.SelectedSerialChannel, value);
            FarReceived?.Invoke(new SerialByte(value, FramingError: false, ParityError: false));
            _pending |= 0x04;
        }
        UpdateInterrupt();
    }

    private void ClockMicrodriveSelect(bool selectBit)
    {
        if (selectBit) _selectedDrive = 0;
        else if (_selectedDrive >= 0) _selectedDrive++;
        if (_selectedDrive >= _drives.Length)
        {
            _selectedDrive = -1;
            _microdriveCycleRemainder = 0;
        }
    }

    private byte ReadDriveData(int track)
    {
        byte value = _driveTrackData[track];
        _microdriveStatus &= unchecked((byte)~0x04);
        return value;
    }

    private void AdvanceMicrodrive(long cycles)
    {
        if ((_transmitControl & 0x18) != 0x10 || _selectedDrive < 0) return; // PC_TCTRL selects microdrive mode
        _microdriveCycleRemainder += cycles;
        int selected = _selectedDrive;
        while (_microdriveCycleRemainder >= 300)
        {
            _microdriveCycleRemainder -= 300; // 40 us per byte at 7.5 MHz
            QlMicrodriveImage? drive = _drives[selected];
            if (drive is null) { _microdriveStatus |= 0x08; _pending |= 0x01; UpdateInterrupt(); continue; }
            int position = _drivePosition[selected];
            if ((_control & 0x08) != 0 && _driveWritable[selected])
            {
                drive.WriteByte(position, (_control & 0x04) != 0 ? _driveData : (byte)0);
                _driveDirty[selected] = true;
            }
            else _driveData = drive.ReadByte(position);
            if ((_control & 0x08) == 0) _driveTrackData[position & 1] = _driveData;
            int sectorOffset = position % QlMicrodriveImage.SectorLength;
            if (sectorOffset == QlMicrodriveImage.SectorGapOffset)
            {
                _microdriveStatus |= 0x08;
                _pending |= 0x01;
            }
            else if (sectorOffset == 0)
            {
                _microdriveStatus &= unchecked((byte)~0x08);
            }
            position++;
            if (position == QlMicrodriveImage.StreamLength) position = 0;
            _drivePosition[selected] = position;
            _microdriveStatus |= 0x04; // RXRD: a byte is ready to consume
            _pending |= 0x02;
            UpdateInterrupt();
        }
    }

    private void UpdateInterrupt()
    {
        // PC_INTR bits 5–7 enable the corresponding sources in bits 0–2. Frame and external are always enabled.
        InterruptLevel = (_pending & (0x18 | (_mask >> 5))) != 0 ? 2 : 0;
        _setInterruptLevel(InterruptLevel);
    }
}

public sealed record Zx8302Snapshot(long CycleRemainder, long RtcCycles, uint RtcSeconds, byte Pending, byte Mask,
    byte VideoMode, byte Control, byte TransmitControl, byte MicrodriveData, byte MicrodriveStatus,
    long MicrodriveCycleRemainder, byte DriveData, int[] DrivePositions, byte[]?[] DriveStreams,
    bool[] DriveWritable, QlIpcSnapshot Ipc, Zx8301VideoSnapshot Video, int SelectedDrive = -1, byte[]? DriveTrackData = null,
    QlSoundSnapshot? Sound = null, byte[]? SerialTransmit = null, long SerialTransmitCycles = 0,
    SerialDeviceLines? SerialDeviceLines = null);
