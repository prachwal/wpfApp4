using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Motorola;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcMicroBusSnapshot(
    byte[] Ram,
    byte[] OsRom,
    byte[][] SidewaysRoms,
    bool[] SidewaysPopulated,
    byte RomSelect,
    byte SysLatch,
    byte FdcControl,
    byte AdcChannel,
    long FrameCycle,
    int FrameCount,
    int CrtcHalfClock,
    int ViaHalfClock,
    bool LastVSync,
    bool LastFdcNmi,
    bool SoundStrobeLow,
    bool IsModelB,
    Crtc6545State Crtc,
    BbcVideoUlaState VideoUla,
    Via6522State SystemVia,
    Via6522State UserVia,
    Sn76489Snapshot Psg,
    Wd1793Snapshot Fdc,
    byte SerialUla = 0,
    byte AciaControl = 0,
    byte AciaTransmitted = 0,
    byte AciaData = 0,
    byte[]? AciaQueue = null,
    bool TapeCarrier = false,
    CassetteSignalState? Recording = null,
    BbcCassetteTransmitState? CassetteTransmit = null,
    Fdc8271State? Fdc8271 = null,
    BbcTube6502State? Tube = null,
    BbcJimRamState? Jim = null,
    BbcCassetteRecordingState? UefRecording = null,
    BbcCassetteTxTimingState? CassetteTxTiming = null,
    BbcEconetState? Econet = null,
    BbcKeyboardState? Keyboard = null);

public sealed record BbcEconetState(byte StationId, bool NmiEnabled, BbcMc6854State Adlc);
public readonly record struct BbcTypedKey(int Row, int Col, bool Shift);
public sealed record BbcKeyboardState(ushort[] Matrix, BbcTypedKey[] Queue, BbcTypedKey? Active, int HoldFrames, int ReleaseFrames);

public sealed partial class BbcMicroBus : IBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 2_000_000; // 2.0 MHz 6502
    public const int FrameRate = 50;
    public const int CyclesPerFrame = ClockHz / FrameRate; // 40,000 cycles per 50 Hz PAL frame
    public const int OsRomSize = 16 * 1024;
    public const int SidewaysRomSize = 16 * 1024;
    public const int SidewaysSlotCount = 16;
    public const int RamSizeModelB = 32 * 1024;
    public const int RamSizeModelA = 16 * 1024;

    private static readonly int[] ScreenWrapBases = [0x4000, 0x6000, 0x5800, 0x3000];

    private readonly byte[] _ram = new byte[RamSizeModelB];
    private readonly byte[] _osRom = new byte[OsRomSize];
    private readonly byte[][] _sidewaysRoms = new byte[SidewaysSlotCount][];
    private readonly bool[] _sidewaysPopulated = new bool[SidewaysSlotCount];
    private readonly uint[] _frame = new uint[BbcVideoUla.FrameSize];
    private readonly Lock _frameLock = new();

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[,] _keyMatrix = new bool[8, 16]; // [row 0..7, col 0..15]

    private readonly Queue<BbcTypedKey> _typeQueue = new();
    private BbcTypedKey? _activeTypedKey;
    private int _typeHoldFrames;
    private int _typeReleaseFrames;

    private readonly bool _isModelB;
    private readonly bool _usingBuiltInOs;
    private IInterruptible? _cpu;
    private Cpu6502? _timingCpu;
    private long _instructionStart;
    private int _slowWait;

    private byte _romSelect;
    private byte _sysLatch = 0xFF; // IC32 addressable latch (bits 0..7)
    private byte _fdcControl;
    private byte _adcChannel;
    private byte _serialUla;
    private readonly Mc6850Acia _acia;
    private readonly Action<byte> _receiveTape;
    private readonly Action _receiveCarrier;
    private bool _tapeCarrierPending;
    private BbcUefTape? _tape;
    private readonly BbcCassetteTransmitter _cassetteTransmitter = new();
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public void StartTapeRecording()
    {
        _cassetteTransmitter.Restore(null);
        UefRecorder.Start();
        TapeRecorder.Start();
        if (_tape is not null) _tape.Playing = false;
    }
    public event Action<byte>? SerialTransmitted;
    public event Action<byte>? PrinterByte;
    public Func<bool>? PrinterReady { get; set; }
    private bool _printerStrobe;
    private bool _soundStrobeLow;
    private bool _lastVSync;
    private bool _lastFdcNmi;

    private long _frameCycle;
    private int _frameCount;
    private int _crtcHalfClock;
    private int _viaHalfClock;
    private long _frameVersion;

    public BbcMicroBus(byte[]? osRom = null, byte[]? basicRom = null, bool isModelB = true, bool use8271 = false, byte[]? tubeRom = null)
    {
        _isModelB = isModelB;
        if (use8271) Fdc8271 = new();
        if (tubeRom is not null) Tube = new(tubeRom);
        for (int i = 0; i < SidewaysSlotCount; i++)
        {
            _sidewaysRoms[i] = new byte[SidewaysRomSize];
        }

        if (osRom is not null)
        {
            Array.Copy(osRom, 0, _osRom, 0, Math.Min(osRom.Length, OsRomSize));
            _usingBuiltInOs = false;
        }
        else
        {
            BuildStubOsRom(_osRom, _isModelB);
            _usingBuiltInOs = true;
        }

        if (basicRom is not null)
        {
            LoadSidewaysRom(15, basicRom);
        }

        Crtc = new Crtc6545(charClockDivider: 1);
        VideoUla = new BbcVideoUla();
        SystemVia = new Via6522();
        UserVia = new Via6522();
        Psg = new Sn76489Psg();
        // DFS uses single-density FM at 125 kbit/s (64 microseconds per byte).
        Fdc = new Wd1793(byteCycles: ClockHz * 64 / 1_000_000, cpuClockHz: ClockHz);
        _acia = new Mc6850Acia(onTransmit: OnAciaTransmit);
        _receiveTape = _acia.Enqueue;
        _receiveCarrier = () =>
        {
            _tapeCarrierPending = true;
            _acia.Enqueue(0xff);
        };

        SystemVia.PortAOutputChanged += _ => UpdateSystemViaInputs();
        SystemVia.PortBOutputChanged += OnSystemViaPortBChanged;
        UserVia.Ca2OutputChanged += OnPrinterStrobe;

        Reset();
    }

    public string Name => _isModelB ? "Acorn BBC Micro Model B Bus" : "Acorn BBC Micro Model A Bus";
    public Crtc6545 Crtc { get; }
    public BbcVideoUla VideoUla { get; }
    public Via6522 SystemVia { get; }
    public Via6522 UserVia { get; }
    public Sn76489Psg Psg { get; }
    public Wd1793 Fdc { get; }
    public Fdc8271? Fdc8271 { get; }
    public BbcTube6502? Tube { get; }
    public BbcJimRam? Jim { get; private set; }
    public void SetJimAttached(bool attached) => Jim = attached ? Jim ?? new BbcJimRam() : null;
    public BbcMc6854? Econet { get; private set; }
    public byte EconetStationId { get; private set; }
    private BbcEconetNetwork? _econetNetwork;
    private bool _econetNmiEnabled;

    public void ConnectEconet(BbcEconetNetwork? network, byte? stationId = null)
    {
        if (_econetNetwork == network && network is not null) return;
        if (Econet is not null) _econetNetwork?.Disconnect(Econet);
        _econetNetwork = network;
        if (network is null) { Econet = null; EconetStationId = 0; _econetNmiEnabled = false; return; }
        Econet ??= new BbcMc6854();
        EconetStationId = network.Connect(Econet, stationId);
    }
    public bool ReceiveSerial(byte value) => (_serialUla & 0x40) != 0 && _acia.TryEnqueue(value);
    public void SetTape(BbcUefTape? tape) => _tape = tape;

    // User VIA PA carries printer data, CA2 is STROBE and CA1 receives ACK.
    private void OnPrinterStrobe(bool high)
    {
        if (_printerStrobe && high && PrinterReady?.Invoke() == true)
        {
            PrinterByte?.Invoke(UserVia.PortAOutput);
            UserVia.SetCa1(true);
            UserVia.SetCa1(false);
            UserVia.SetCa1(true);
        }
        _printerStrobe = !high;
    }

    public bool IsModelB => _isModelB;
    public int RamSize => _isModelB ? RamSizeModelB : RamSizeModelA;
    public byte RomSelect => _romSelect;
    public byte SysLatch => _sysLatch;
    public byte FdcControl => _fdcControl;

    public (int Width, int Height) FrameSize => (BbcVideoUla.FrameWidth, BbcVideoUla.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => VideoUla.IsTeletextMode ? BbcVideoUla.Mode7Columns : Crtc.DisplayedColumns;
    public int Rows => VideoUla.IsTeletextMode ? BbcVideoUla.Mode7Rows : Crtc.DisplayedRows;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Sn76489Psg.SampleRate;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void LoadOsRom(ReadOnlySpan<byte> osRom)
    {
        Array.Clear(_osRom);
        osRom[..Math.Min(osRom.Length, OsRomSize)].CopyTo(_osRom);
    }

    public void LoadSidewaysRom(int slot, ReadOnlySpan<byte> romData)
    {
        if ((uint)slot >= SidewaysSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), "Sideways ROM slot must be 0..15.");
        }

        Array.Clear(_sidewaysRoms[slot]);
        romData[..Math.Min(romData.Length, SidewaysRomSize)].CopyTo(_sidewaysRoms[slot]);
        _sidewaysPopulated[slot] = true;
    }

    public void ClearSidewaysRom(int slot)
    {
        if ((uint)slot >= SidewaysSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), "Sideways ROM slot must be 0..15.");
        }

        Array.Clear(_sidewaysRoms[slot]);
        _sidewaysPopulated[slot] = false;
    }

    public bool IsSidewaysRomPopulated(int slot) => (uint)slot < SidewaysSlotCount && _sidewaysPopulated[slot];

    public void InsertDisk(int drive, IDiskImage image)
    {
        Fdc.Insert(drive, image);
        Fdc8271?.Insert(drive, image);
    }

    public void EjectDisk(int drive)
    {
        Fdc.Eject(drive);
        Fdc8271?.Insert(drive, null);
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Crtc.Reset();
        VideoUla.Reset();
        SystemVia.Reset();
        UserVia.Reset();
        Psg.Reset();
        Fdc.Reset();
        Fdc8271?.Reset();
        Tube?.Reset();
        Econet?.Reset();
        _econetNmiEnabled = false;
        _acia.Reset();
        ResetCassetteTiming();
        _tapeCarrierPending = false;
        _serialUla = 0;

        _romSelect = 0;
        _sysLatch = 0xFF;
        _fdcControl = 0;
        _adcChannel = 0;
        _soundStrobeLow = false;
        _lastVSync = false;
        _lastFdcNmi = false;
        _frameCycle = 0;
        _frameCount = 0;
        _crtcHalfClock = 0;
        _viaHalfClock = 0;
        Array.Clear(_keyMatrix);
        _typeQueue.Clear();
        _activeTypedKey = null;
        _typeHoldFrames = 0;
        _typeReleaseFrames = 0;

        if (_usingBuiltInOs)
        {
            InitializeBuiltInBootState();
        }

        UpdateSystemViaInputs();
        UpdateCpuInterrupts();
        RenderAndPublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x8000)
        {
            return _isModelB ? _ram[address] : _ram[address & 0x3FFF];
        }

        if (address < 0xC000)
        {
            int slot = _romSelect & 0x0F;
            return _sidewaysPopulated[slot] ? _sidewaysRoms[slot][address - 0x8000] : (byte)0xFF;
        }

        if (address >= 0xFC00 && address <= 0xFEFF)
        {
            return ReadIo(address);
        }

        return _osRom[address - 0xC000];
    }

    public byte Peek(ushort address)
    {
        if (address < 0x8000)
        {
            return _isModelB ? _ram[address] : _ram[address & 0x3FFF];
        }

        if (address < 0xC000)
        {
            int slot = _romSelect & 0x0F;
            return _sidewaysPopulated[slot] ? _sidewaysRoms[slot][address - 0x8000] : (byte)0xFF;
        }

        if (address >= 0xFE40 && address <= 0xFE5F)
        {
            return SystemVia.Peek((uint)(address & 0x0F));
        }

        if (address >= 0xFE60 && address <= 0xFE7F)
        {
            return UserVia.Peek((uint)(address & 0x0F));
        }

        if (address >= 0xFC00 && address <= 0xFEFF)
        {
            return 0xFF;
        }

        return _osRom[address - 0xC000];
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address < 0x8000)
        {
            if (_isModelB)
            {
                _ram[address] = value;
            }
            else
            {
                _ram[address & 0x3FFF] = value;
            }
            return;
        }

        if (address >= 0xFC00 && address <= 0xFEFF)
        {
            WriteIo(address, value);
        }
    }

    private byte ReadIo(ushort address)
    {
        RecordSlowAccess(address);
        if (address < 0xFE00)
        {
            return Jim is not null && (address == 0xfccb || address >= 0xfd00) ? Jim.Read(address) : (byte)0xFF;
        }

        // 0xFE00-0xFEFF: SHEILA
        return (address & 0xFF) switch
        {
            <= 0x07 => Crtc.Read((uint)(address & 0x01)),
            <= 0x0F => ReadAcia(address & 1),
            <= 0x1F => Econet is not null && (address & 0xF8) == 0x18 ? ReadEconetId() : _serialUla,
            <= 0x2F => Econet is not null && (address & 0xF8) == 0x20 ? EnableEconetNmi() : (byte)0xFF,
            <= 0x3F => 0xFF, // ROMSEL is write-only
            <= 0x5F => ReadVia(SystemVia, address),
            <= 0x7F => ReadVia(UserVia, address),
            <= 0x9F => ReadFdc(address),
            <= 0xBF => Econet?.Read(address & 3) ?? 0xFF,
            <= 0xDF => ReadAdc(address),
            _ => ReadTube(address)
        };
    }

    private void WriteIo(ushort address, byte value)
    {
        RecordSlowAccess(address);
        if (address < 0xFE00)
        {
            if (address >= 0xfcfd) Jim?.Write(address, value);
            return;
        }

        switch (address & 0xFF)
        {
            case <= 0x07:
                Crtc.Write((uint)(address & 0x01), value);
                break;
            case <= 0x0F:
                _acia.Write(address & 1, value);
                if ((address & 1) == 0 && (value & 3) == 3) ResetCassetteTiming();
                UpdateCpuInterrupts();
                break;
            case <= 0x1F:
                _serialUla = value;
                break;
            case <= 0x2F:
                if ((address & 0x01) == 0)
                {
                    VideoUla.WriteControl(value);
                }
                else
                {
                    VideoUla.WritePalette(value);
                }
                break;
            case <= 0x3F:
                _romSelect = (byte)(value & 0x0F);
                break;
            case <= 0x5F:
                SystemVia.Write((uint)(address & 0x0F), value);
                UpdateCpuInterrupts();
                break;
            case <= 0x7F:
                UserVia.Write((uint)(address & 0x0F), value);
                UpdateCpuInterrupts();
                break;
            case <= 0x9F:
                WriteFdc(address, value);
                break;
            case <= 0xBF:
                Econet?.Write(address & 3, value);
                UpdateFdcNmi();
                break;
            case <= 0xDF:
                if ((address & 0x03) == 0)
                {
                    _adcChannel = (byte)(value & 0x03);
                }
                break;
            default:
                Tube?.Ula.HostWrite(address, value);
                UpdateCpuInterrupts();
                break;
        }
    }

    internal void BeginHostInstruction(Cpu6502 cpu)
    {
        _timingCpu = cpu;
        _instructionStart = cpu.TotalCycles;
        _slowWait = 0;
    }

    internal int EndHostInstruction()
    {
        _timingCpu = null;
        return _slowWait;
    }

    // FC/FD and the CRTC, serial, VIA and ADC use the 1 MHz clock.
    // A slow transfer ends on a 1 MHz boundary after two or three 2 MHz ticks.
    private void RecordSlowAccess(ushort address)
    {
        if (_timingCpu is not { } cpu || !(address < 0xfe00 ||
            address is >= 0xfe00 and <= 0xfe1f or >= 0xfe40 and <= 0xfe7f or >= 0xfec0 and <= 0xfedf))
            return;
        long phase = _viaHalfClock + cpu.TotalCycles - _instructionStart - 1 + _slowWait;
        _slowWait += (phase & 1) == 0 ? 1 : 2;
    }

    private byte ReadEconetId()
    {
        _econetNmiEnabled = false;
        UpdateFdcNmi();
        return EconetStationId;
    }

    private byte EnableEconetNmi()
    {
        _econetNmiEnabled = true;
        UpdateFdcNmi();
        return 0xff;
    }

    private byte ReadTube(ushort address)
    {
        if (Tube is null) return 0xFF;
        byte result = Tube.Ula.HostRead(address);
        UpdateCpuInterrupts();
        return result;
    }

    private byte ReadVia(Via6522 via, ushort address)
    {
        byte result = via.Read((uint)(address & 0x0F));
        UpdateCpuInterrupts();
        return result;
    }

    private byte ReadFdc(ushort address)
    {
        if (Fdc8271 is { } intel)
        {
            byte result = intel.Read(address & 7);
            UpdateFdcNmi();
            return result;
        }
        if ((address & 0x04) == 0)
        {
            return _fdcControl;
        }

        byte val = Fdc.In((ushort)(address & 0x03));
        UpdateFdcNmi();
        return val;
    }

    private void WriteFdc(ushort address, byte value)
    {
        if (Fdc8271 is { } intel)
        {
            intel.Write(address & 7, value);
            UpdateFdcNmi();
            return;
        }
        if ((address & 0x04) == 0)
        {
            // Acorn 1770 latch: drive 1 takes priority, bit 2 selects side,
            // bit 3 selects FM, and bit 5 releases reset.
            if ((_fdcControl & 0x20) != 0 && (value & 0x20) == 0) Fdc.Reset();
            _fdcControl = value;
            Fdc.SelectedDrive = (value & 0x02) != 0 ? 1 : 0;
            Fdc.SelectedSide = (value & 0x04) != 0 ? 1 : 0;
            Fdc.SetDensity((value & 0x08) == 0);
            UpdateFdcNmi();
            return;
        }

        Fdc.Out((ushort)(address & 0x03), value);
        UpdateFdcNmi();
    }

    private byte ReadAdc(ushort address)
    {
        ushort sample = GetAdcChannelValue(_adcChannel);
        return (address & 0x03) switch
        {
            // Status: conversion complete (bit 6 = 0, bit 7 = 0), channel in bits 0..1, top 2 bits in bits 4..5
            0 => (byte)((_adcChannel & 0x03) | ((sample >> 10) & 0x30)),
            1 => (byte)(sample >> 8),
            2 => (byte)(sample & 0xFF),
            _ => 0xFF
        };
    }

    private ushort GetAdcChannelValue(int channel) => channel switch
    {
        0 => AxisValue((_joysticks[0] & JoystickButtons.Left) != 0, (_joysticks[0] & JoystickButtons.Right) != 0),
        1 => AxisValue((_joysticks[0] & JoystickButtons.Up) != 0, (_joysticks[0] & JoystickButtons.Down) != 0),
        2 => AxisValue((_joysticks[1] & JoystickButtons.Left) != 0, (_joysticks[1] & JoystickButtons.Right) != 0),
        3 => AxisValue((_joysticks[1] & JoystickButtons.Up) != 0, (_joysticks[1] & JoystickButtons.Down) != 0),
        _ => 0x8000
    };

    private static ushort AxisValue(bool high, bool low) => (high, low) switch
    {
        (true, false) => 0xFFFF,
        (false, true) => 0x0000,
        _ => 0x8000
    };

    // perf-reviewed 2026-12-20: Release, 100 frames, best of 5: baseline 152.37 ms, disabled extensions 153.83 ms,
    // repeat in reverse order 160.47 ms and 156.24 ms respectively; 40 bytes per run in both cases.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        Tube?.Advance(cycles);
        if (Econet is { } adlc) _econetNetwork?.Advance(adlc, cycles);

        // SN76489 PSG runs at 4.0 MHz on BBC Micro (2x the 2.0 MHz CPU clock)
        Psg.Advance(cycles * 30, ClockHz * 30);

        // VIAs run on the 1 MHz E-clock
        long viaTotal = cycles + _viaHalfClock;
        long viaCycles = viaTotal >> 1;
        _viaHalfClock = (int)(viaTotal & 1);
        if (viaCycles > 0)
        {
            SystemVia.Advance(viaCycles);
            UserVia.Advance(viaCycles);
        }

        // CRTC runs at 2 MHz in high-rate modes (0..3) or 1 MHz in low-rate modes (4..7)
        if (VideoUla.IsHighClockRate)
        {
            Crtc.Advance(cycles);
        }
        else
        {
            long crtcTotal = cycles + _crtcHalfClock;
            long crtcCycles = crtcTotal >> 1;
            _crtcHalfClock = (int)(crtcTotal & 1);
            if (crtcCycles > 0)
            {
                Crtc.Advance(crtcCycles);
            }
        }

        // Check CRTC VSync -> System VIA CA1
        bool vsync = Crtc.VSync;
        if (vsync != _lastVSync)
        {
            _lastVSync = vsync;
            SystemVia.SetCa1(vsync);
        }

        Fdc.Advance(cycles);
        Fdc8271?.Advance(cycles);
        if (_cassetteShiftRemaining > 0) AdvanceCassetteTiming(cycles);
        if (TapeRecorder.IsRecording && (_serialUla & 0xC0) == 0x80)
        {
            UefRecorder.Advance(cycles);
            _cassetteTransmitter.Advance(cycles, (elapsed, level) => TapeRecorder.Advance(elapsed, level, true));
        }
        if ((_serialUla & 0xC0) == 0x80 && _tape is { } tape)
            tape.Advance(cycles, _receiveTape, _receiveCarrier);
        UpdateCpuInterrupts();
        UpdateFdcNmi();

        _frameCycle += cycles;
        while (_frameCycle >= CyclesPerFrame)
        {
            _frameCycle -= CyclesPerFrame;
            _frameCount++;
            StepTypeQueue();
            RenderAndPublishFrame();
        }
    }

    private void OnSystemViaPortBChanged(byte portBOutput)
    {
        // IC32 8-bit addressable latch: bits 0..2 select bit, bit 3 is value
        int latchBit = portBOutput & 0x07;
        bool latchVal = (portBOutput & 0x08) != 0;
        if (latchVal)
        {
            _sysLatch |= (byte)(1 << latchBit);
        }
        else
        {
            _sysLatch &= (byte)~(1 << latchBit);
        }

        // IC32 bit 0: Sound write enable (active low)
        bool soundLow = (_sysLatch & 0x01) == 0;
        if (soundLow && !_soundStrobeLow)
        {
            Psg.Write(SystemVia.PortAOutput);
        }
        _soundStrobeLow = soundLow;

        UpdateSystemViaInputs();
    }

    private void UpdateSystemViaInputs()
    {
        // Port B inputs: PB4 = Joy 0 Fire (active low), PB5 = Joy 1 Fire (active low), PB6/7 = 1
        byte pbIn = 0xFF;
        if ((_joysticks[0] & JoystickButtons.Fire) != 0)
        {
            pbIn &= unchecked((byte)~0x10);
        }
        if ((_joysticks[1] & JoystickButtons.Fire) != 0)
        {
            pbIn &= unchecked((byte)~0x20);
        }
        SystemVia.PortBInput = pbIn;

        // Port A inputs: keyboard matrix when IC32 bit 3 is 0 (keyboard write disabled / manual scan)
        byte paOut = SystemVia.PortAOutput;
        int col = paOut & 0x0F;
        int row = (paOut >> 4) & 0x07;
        bool pressed = (_sysLatch & 0x08) == 0 && _keyMatrix[row, col];
        SystemVia.PortAInput = (byte)((paOut & 0x7F) | (pressed ? 0x80 : 0x00));

        // CA2 is asserted when any non-modifier key (rows 1..7) is pressed during auto-scan,
        // or in the selected column during manual scan.
        bool anyKey = false;
        if ((_sysLatch & 0x08) != 0)
        {
            for (int r = 1; r < 8 && !anyKey; r++)
            {
                for (int c = 0; c < 10; c++)
                {
                    if (_keyMatrix[r, c])
                    {
                        anyKey = true;
                        break;
                    }
                }
            }
        }
        else if (col < 10)
        {
            for (int r = 1; r < 8; r++)
            {
                if (_keyMatrix[r, col])
                {
                    anyKey = true;
                    break;
                }
            }
        }
        SystemVia.SetCa2(anyKey);
    }

    private void UpdateCpuInterrupts()
    {
        _cpu?.SetIrq(SystemVia.Irq || UserVia.Irq || _acia.IrqActive || CassetteTxIrq || Tube?.Ula.HostIrq == true);
    }

    private byte ReadAcia(int register)
    {
        byte value = _acia.Read(register);
        if (register == 0)
            return (byte)((value & ~2) | (CassetteTxReady ? 2 : 0) | (CassetteTxIrq ? 0x80 : 0) | ((_serialUla & 0xC0) == 0x80 &&
                (_acia.HasReceiveData ? _tapeCarrierPending : _tape?.IsCarrier == true) ? 0x04 : 0));
        _tapeCarrierPending = false;
        UpdateCpuInterrupts();
        return value;
    }

    private void UpdateFdcNmi()
    {
        bool nmi = (Fdc8271 is { } intel ? intel.Interrupt : Fdc.InterruptRequest || Fdc.Drq)
            || (_econetNmiEnabled && Econet?.Irq == true);
        if (nmi && !_lastFdcNmi)
        {
            _cpu?.RaiseNmi();
        }
        _lastFdcNmi = nmi;
    }

    private int CurrentScreenWrapBase
    {
        get
        {
            int idx = (_sysLatch >> 4) & 0x03;
            return ScreenWrapBases[idx];
        }
    }

    private void RenderAndPublishFrame()
    {
        bool flashPhase = (_frameCount & 16) != 0;
        lock (_frameLock)
        {
            VideoUla.RenderFrame(_ram, Crtc, CurrentScreenWrapBase, _frame, flashPhase);
            _frameVersion++;
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            if (argb.Length < _frame.Length)
            {
                return 0;
            }
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadAudioStream(Span<float> buffer)
    {
        Span<short> shortBuffer = stackalloc short[buffer.Length];
        int count = ReadSamples(shortBuffer);
        for (int i = 0; i < count; i++)
        {
            buffer[i] = shortBuffer[i] / 32768f;
        }
        return count;
    }

    public int ReadSamples(Span<short> destination) => Psg.ReadSamples(destination);

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
        UpdateSystemViaInputs();
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    public void SetKey(string keyName, bool pressed)
    {
        if (string.IsNullOrWhiteSpace(keyName))
        {
            return;
        }

        if (TryMapKeyName(keyName, out int row, out int col))
        {
            _keyMatrix[row, col] = pressed;
            UpdateSystemViaInputs();
        }
    }

    public bool TypeText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (char ch in text)
            if (!TryMapChar(ch, out _, out _, out _)) return false;

        foreach (char ch in text)
        {
            if (TryMapChar(ch, out int row, out int col, out bool shift))
            {
                _typeQueue.Enqueue(new(row, col, shift));
            }
        }
        return _typeQueue.Count > 0;
    }

    public string ReadScreenText()
    {
        if (!VideoUla.IsTeletextMode)
        {
            return string.Empty;
        }

        StringBuilder sb = new(BbcVideoUla.Mode7Rows * (BbcVideoUla.Mode7Columns + 1));
        int startOffset = Crtc.StartAddress & 0x03FF;
        Span<char> line = stackalloc char[BbcVideoUla.Mode7Columns];

        for (int row = 0; row < BbcVideoUla.Mode7Rows; row++)
        {
            int lastNonSpace = -1;
            for (int col = 0; col < BbcVideoUla.Mode7Columns; col++)
            {
                int addr = BbcVideoUla.Mode7BaseAddress + ((startOffset + row * BbcVideoUla.Mode7Columns + col) & 0x03FF);
                byte raw = (byte)(_ram[addr] & 0x7F);
                char ch = raw is >= 0x20 and <= 0x7E ? (char)raw : ' ';
                line[col] = ch;
                if (ch != ' ')
                {
                    lastNonSpace = col;
                }
            }

            if (lastNonSpace >= 0)
            {
                sb.Append(line[..(lastNonSpace + 1)]);
            }
            if (row < BbcVideoUla.Mode7Rows - 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd('\r', '\n');
    }

    private void StepTypeQueue()
    {
        if (_activeTypedKey is { } active)
        {
            if (--_typeHoldFrames > 0)
            {
                return;
            }
            _keyMatrix[active.Row, active.Col] = false;
            if (active.Shift)
            {
                _keyMatrix[0, 0] = false;
            }
            _activeTypedKey = null;
            _typeReleaseFrames = 4;
            UpdateSystemViaInputs();
            return;
        }

        if (_typeReleaseFrames > 0) { _typeReleaseFrames--; return; }
        if (_typeQueue.TryDequeue(out var next))
        {
            _activeTypedKey = next;
            _typeHoldFrames = 5;
            if (next.Shift)
            {
                _keyMatrix[0, 0] = true;
            }
            _keyMatrix[next.Row, next.Col] = true;
            UpdateSystemViaInputs();
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

    private void InitializeBuiltInBootState()
    {
        // Program Mode 7 CRTC registers + Video ULA so frame 0 already shows a valid Mode 7 boot screen
        ReadOnlySpan<byte> mode7Crtc = [63, 40, 51, 0x24, 30, 2, 25, 27, 0, 18, 0x67, 19, 0x28, 0x00];
        for (int i = 0; i < mode7Crtc.Length; i++)
        {
            Crtc.Write(0, (byte)i);
            Crtc.Write(1, mode7Crtc[i]);
        }
        VideoUla.WriteControl(0x4B);

        // Write Mode 7 banner to 0x7C00
        Array.Fill(_ram, (byte)0x20, BbcVideoUla.Mode7BaseAddress, 1024);
        WriteMode7Line(0, _isModelB ? "\u0003Acorn Computer 32K" : "\u0003Acorn Computer 16K");
        WriteMode7Line(2, "\u0007Acorn MOS 1.20");
        WriteMode7Line(4, "\u0007BASIC");
        WriteMode7Line(6, "\u0007>");
    }

    private void WriteMode7Line(int row, string text)
    {
        int baseAddr = BbcVideoUla.Mode7BaseAddress + row * BbcVideoUla.Mode7Columns;
        for (int i = 0; i < text.Length && i < BbcVideoUla.Mode7Columns; i++)
        {
            _ram[baseAddr + i] = (byte)text[i];
        }
    }

    private static void BuildStubOsRom(byte[] rom, bool isModelB)
    {
        Array.Fill(rom, (byte)0xEA); // NOP

        // Reset routine at 0xF000 (offset 0x3000): CLI; idle loop JMP 0xF001
        int entry = 0x3000;
        rom[entry++] = 0x58; // CLI
        rom[entry++] = 0x4C; // JMP $F001
        rom[entry++] = 0x01;
        rom[entry] = 0xF0;

        // IRQ / NMI handler at 0xF100 (offset 0x3100): RTI
        rom[0x3100] = 0x40;

        // Vectors at 0xFFFA..0xFFFF (offsets 0x3FFA..0x3FFF)
        rom[0x3FFA] = 0x00; rom[0x3FFB] = 0xF1; // NMI -> $F100
        rom[0x3FFC] = 0x00; rom[0x3FFD] = 0xF0; // RESET -> $F000
        rom[0x3FFE] = 0x00; rom[0x3FFF] = 0xF1; // IRQ -> $F100

        // Embed ASCII label for memory inspection
        byte[] sig = Encoding.ASCII.GetBytes(isModelB ? "BBC MICRO MODEL B OS" : "BBC MICRO MODEL A OS");
        Array.Copy(sig, 0, rom, 0x0000, sig.Length);
    }

    private static bool TryMapKeyName(string keyName, out int row, out int col)
    {
        switch (keyName.ToUpperInvariant())
        {
            case "LEFTSHIFT" or "RIGHTSHIFT" or "SHIFT": row = 0; col = 0; return true;
            case "LEFTCTRL" or "RIGHTCTRL" or "CTRL": row = 0; col = 1; return true;
            case "Q": row = 1; col = 0; return true;
            case "D3" or "3": row = 1; col = 1; return true;
            case "D4" or "4": row = 1; col = 2; return true;
            case "D5" or "5": row = 1; col = 3; return true;
            case "F4": row = 1; col = 4; return true;
            case "D8" or "8": row = 1; col = 5; return true;
            case "F7": row = 1; col = 6; return true;
            case "OEMMINUS" or "-": row = 1; col = 7; return true;
            case "LEFT": row = 1; col = 9; return true;
            case "F1": row = 7; col = 1; return true;
            case "W": row = 2; col = 1; return true;
            case "E": row = 2; col = 2; return true;
            case "T": row = 2; col = 3; return true;
            case "D7" or "7": row = 2; col = 4; return true;
            case "I": row = 2; col = 5; return true;
            case "D9" or "9": row = 2; col = 6; return true;
            case "D0" or "0": row = 2; col = 7; return true;
            case "DOWN": row = 2; col = 9; return true;
            case "D1" or "1": row = 3; col = 0; return true;
            case "D2" or "2": row = 3; col = 1; return true;
            case "D": row = 3; col = 2; return true;
            case "R": row = 3; col = 3; return true;
            case "D6" or "6": row = 3; col = 4; return true;
            case "U": row = 3; col = 5; return true;
            case "O": row = 3; col = 6; return true;
            case "P": row = 3; col = 7; return true;
            case "UP": row = 3; col = 9; return true;
            case "CAPSLOCK": row = 4; col = 0; return true;
            case "A": row = 4; col = 1; return true;
            case "X": row = 4; col = 2; return true;
            case "F": row = 4; col = 3; return true;
            case "Y": row = 4; col = 4; return true;
            case "J": row = 4; col = 5; return true;
            case "K": row = 4; col = 6; return true;
            case "RETURN" or "ENTER": row = 4; col = 9; return true;
            case "S": row = 5; col = 1; return true;
            case "C": row = 5; col = 2; return true;
            case "G": row = 5; col = 3; return true;
            case "H": row = 5; col = 4; return true;
            case "N": row = 5; col = 5; return true;
            case "L": row = 5; col = 6; return true;
            case "OEMSEMICOLON" or ";": row = 5; col = 7; return true;
            case "BACK" or "DELETE": row = 5; col = 9; return true;
            case "TAB": row = 6; col = 0; return true;
            case "Z": row = 6; col = 1; return true;
            case "SPACE": row = 6; col = 2; return true;
            case "V": row = 6; col = 3; return true;
            case "B": row = 6; col = 4; return true;
            case "M": row = 6; col = 5; return true;
            case "OEMCOMMA" or ",": row = 6; col = 6; return true;
            case "OEMPERIOD" or ".": row = 6; col = 7; return true;
            case "OEMQUESTION" or "/": row = 6; col = 8; return true;
            case "ESCAPE": row = 7; col = 0; return true;
            case "F2": row = 7; col = 2; return true;
            case "F3": row = 7; col = 3; return true;
            case "F5": row = 7; col = 4; return true;
            case "F6": row = 7; col = 5; return true;
            case "F8": row = 7; col = 6; return true;
            case "F9": row = 7; col = 7; return true;
            case "RIGHT": row = 7; col = 9; return true;
            default: row = 0; col = 0; return false;
        }
    }

    private static bool TryMapChar(char ch, out int row, out int col, out bool shift)
    {
        shift = false;
        if (ch == '*') { row = 4; col = 8; shift = true; return true; }
        const string shifted = "!\"#$%&'()=+<>?";
        const string unshifted = "123456789-;,./";
        int index = shifted.IndexOf(ch, StringComparison.Ordinal);
        if (index >= 0)
        {
            shift = true;
            return TryMapKeyName(unshifted[index].ToString(), out row, out col);
        }
        if (ch == ':') { row = 4; col = 8; return true; }
        if (ch == '@') { row = 4; col = 7; return true; }
        if (ch == '^') { row = 1; col = 8; return true; }
        if (ch is >= 'a' and <= 'z')
        {
            return TryMapKeyName(char.ToUpperInvariant(ch).ToString(), out row, out col);
        }
        if (ch is >= 'A' and <= 'Z')
        {
            shift = true;
            return TryMapKeyName(ch.ToString(), out row, out col);
        }
        if (ch is >= '0' and <= '9')
        {
            return TryMapKeyName(ch.ToString(), out row, out col);
        }
        return ch switch
        {
            ' ' => TryMapKeyName("SPACE", out row, out col),
            '\r' or '\n' => TryMapKeyName("RETURN", out row, out col),
            '-' => TryMapKeyName("-", out row, out col),
            ';' => TryMapKeyName(";", out row, out col),
            ',' => TryMapKeyName(",", out row, out col),
            '.' => TryMapKeyName(".", out row, out col),
            '/' => TryMapKeyName("/", out row, out col),
            _ => (row = 0, col = 0, false).Item3
        };
    }

    public BbcMicroBusSnapshot CaptureState()
    {
        byte[][] sideways = new byte[SidewaysSlotCount][];
        for (int i = 0; i < SidewaysSlotCount; i++)
        {
            sideways[i] = (byte[])_sidewaysRoms[i].Clone();
        }

        return new BbcMicroBusSnapshot(
            (byte[])_ram.Clone(),
            (byte[])_osRom.Clone(),
            sideways,
            (bool[])_sidewaysPopulated.Clone(),
            _romSelect,
            _sysLatch,
            _fdcControl,
            _adcChannel,
            _frameCycle,
            _frameCount,
            _crtcHalfClock,
            _viaHalfClock,
            _lastVSync,
            _lastFdcNmi,
            _soundStrobeLow,
            _isModelB,
            Crtc.CaptureState(),
            VideoUla.Capture(),
            SystemVia.CaptureState(),
            UserVia.CaptureState(),
            Psg.Capture(),
            Fdc.CaptureState(), _serialUla, _acia.Control, _acia.LastTransmitted, _acia.ReceiveData, _acia.CaptureReceiveQueue(), _tapeCarrierPending,
            TapeRecorder.Capture(), _cassetteTransmitter.Capture(), Fdc8271?.CaptureState(), Tube?.Capture(), Jim?.Capture(),
            UefRecorder.Capture(), new(_cassetteShiftRemaining, _cassetteHoldingDuration, _cassetteReadyDelay),
            Econet is null ? null : new(EconetStationId, _econetNmiEnabled, Econet.Capture()),
            CaptureKeyboard());
    }

    private BbcKeyboardState CaptureKeyboard()
    {
        ushort[] matrix = new ushort[8];
        for (int row = 0; row < 8; row++)
            for (int col = 0; col < 16; col++)
                if (_keyMatrix[row, col]) matrix[row] |= (ushort)(1 << col);
        return new(matrix, _typeQueue.ToArray(), _activeTypedKey, _typeHoldFrames, _typeReleaseFrames);
    }

    private void RestoreKeyboard(BbcKeyboardState? state)
    {
        if (state is not null && state.Matrix.Length != 8)
            throw new InvalidDataException("Invalid BBC keyboard state.");
        Array.Clear(_keyMatrix);
        _typeQueue.Clear();
        _activeTypedKey = state?.Active;
        _typeHoldFrames = state?.HoldFrames ?? 0;
        _typeReleaseFrames = state?.ReleaseFrames ?? 0;
        if (state is null) return;
        for (int row = 0; row < 8; row++)
            for (int col = 0; col < 16; col++)
                _keyMatrix[row, col] = (state.Matrix[row] & (1 << col)) != 0;
        foreach (var key in state.Queue) _typeQueue.Enqueue(key);
    }

    public void RestoreState(BbcMicroBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram.Length != _ram.Length || snapshot.OsRom.Length != _osRom.Length
            || snapshot.SidewaysRoms.Length != SidewaysSlotCount || snapshot.SidewaysPopulated.Length != SidewaysSlotCount)
        {
            throw new ArgumentException("Invalid BBC Micro bus snapshot.", nameof(snapshot));
        }

        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.OsRom.CopyTo(_osRom, 0);
        for (int i = 0; i < SidewaysSlotCount; i++)
        {
            snapshot.SidewaysRoms[i].CopyTo(_sidewaysRoms[i], 0);
            _sidewaysPopulated[i] = snapshot.SidewaysPopulated[i];
        }

        _romSelect = snapshot.RomSelect;
        _sysLatch = snapshot.SysLatch;
        _fdcControl = snapshot.FdcControl;
        _adcChannel = snapshot.AdcChannel;
        _frameCycle = snapshot.FrameCycle;
        _frameCount = snapshot.FrameCount;
        _crtcHalfClock = snapshot.CrtcHalfClock;
        _viaHalfClock = snapshot.ViaHalfClock;
        _lastVSync = snapshot.LastVSync;
        _lastFdcNmi = snapshot.LastFdcNmi;
        _soundStrobeLow = snapshot.SoundStrobeLow;

        Crtc.RestoreState(snapshot.Crtc);
        VideoUla.Restore(snapshot.VideoUla);
        SystemVia.RestoreState(snapshot.SystemVia);
        UserVia.RestoreState(snapshot.UserVia);
        Psg.Restore(snapshot.Psg);
        Fdc.RestoreState(snapshot.Fdc);
        if (snapshot.Fdc8271 is { } intel) Fdc8271?.RestoreState(intel);
        if (snapshot.Tube is { } tube) Tube?.Restore(tube);
        SetJimAttached(snapshot.Jim is not null);
        if (snapshot.Jim is { } jim) Jim!.Restore(jim);
        if (snapshot.Econet is { } econet)
        {
            Econet ??= new BbcMc6854();
            if (_econetNetwork is null) EconetStationId = econet.StationId;
            _econetNmiEnabled = econet.NmiEnabled;
            Econet.Restore(econet.Adlc);
            if (_econetNetwork is not null) Econet.ClockPresent = _econetNetwork.ClockEnabled;
        }
        else ConnectEconet(null);
        _serialUla = snapshot.SerialUla;
        _tapeCarrierPending = snapshot.TapeCarrier;
        if (snapshot.Recording is not null) TapeRecorder.Restore(snapshot.Recording);
        else TapeRecorder.Stop();
        _cassetteTransmitter.Restore(snapshot.CassetteTransmit);
        UefRecorder.Restore(snapshot.UefRecording);
        _cassetteShiftRemaining = snapshot.CassetteTxTiming?.ShiftRemaining ?? 0;
        _cassetteHoldingDuration = snapshot.CassetteTxTiming?.HoldingDuration ?? 0;
        _cassetteReadyDelay = snapshot.CassetteTxTiming?.ReadyDelay ?? 0;
        _acia.RestoreState(snapshot.AciaControl, snapshot.AciaTransmitted, snapshot.AciaData, snapshot.AciaQueue ?? []);

        RestoreKeyboard(snapshot.Keyboard);
        UpdateSystemViaInputs();
        UpdateCpuInterrupts();
        RenderAndPublishFrame();
    }
}
