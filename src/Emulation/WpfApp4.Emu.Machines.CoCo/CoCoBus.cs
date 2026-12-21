using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.CoCo;

public enum CoCoKey
{
    At, A, B, C, D, E, F, G,
    H, I, J, K, L, M, N, O,
    P, Q, R, S, T, U, V, W,
    X, Y, Z, Up, Down, Left, Right, Space,
    D0, D1, D2, D3, D4, D5, D6, D7,
    D8, D9, Colon, Semicolon, Comma, Minus, Period, Slash,
    Enter, Clear, Break, Shift
}

public sealed record CoCoBusSnapshot(
    string Profile,
    byte[] Ram,
    Pia6820StateSnapshot Pia1,
    Pia6820StateSnapshot Pia2,
    ushort SamRegister,
    long FrameCycle,
    int NextLine,
    byte DacLevel,
    bool DacEnabled,
    bool SingleBitSound,
    long AudioPhase,
    short LastAudioSample,
    short[] AudioRing,
    int AudioRingRead,
    int AudioRingCount,
    CoCoCassetteState? Cassette = null,
    Wd1793Snapshot? Fdc = null,
    byte DiskLatch = 0,
    CoCoSerialState? Serial = null,
    bool SerialTxd = true,
    bool LastDiskInterrupt = false,
    bool PrinterStrobe = false,
    bool PrinterAck = false,
    byte PrinterData = 0,
    CassetteSignalState? TapeRecording = null,
    byte[]? Rs232Rom = null,
    Mos6551State? Rs232 = null,
    DragonMaplinSerialState? Maplin = null);

/// <summary>
/// TRS-80 Color Computer (CoCo 1/2) / Dragon 32 system bus:
/// 32 KiB (Dragon 32) or 64 KiB (CoCo 2) RAM, 16 KiB system ROM ($8000-$BFFF),
/// cartridge slot ($C000-$FEFF), 2x PIA 6820 ($FF00-$FF03 keyboard/joystick/HSYNC/VSYNC,
/// $FF20-$FF23 6-bit DAC/VDG mode/1-bit sound/cassette), and SAM registers ($FFC0-$FFDF).
/// </summary>
public sealed class CoCoBus : IBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IJoystickInput, IMatrixKeyboard
{
    public const string CoCoProfile = "coco";
    public const string Dragon32Profile = "dragon32";
    public const int ClockHz = 894_886;
    public const int CyclesPerLine = 57;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int CoCoRamSize = 64 * 1024;
    public const int Dragon32RamSize = 32 * 1024;
    public const int SystemRomSize = 16 * 1024;
    public const int AudioSampleRate = 44_100;
    private const int AudioRingSize = 16384;
    private const int AudioRingMask = AudioRingSize - 1;

    private static readonly CoCoKey?[,] CoCoKeyMatrix =
    {
        { CoCoKey.At, CoCoKey.A, CoCoKey.B, CoCoKey.C, CoCoKey.D, CoCoKey.E, CoCoKey.F, CoCoKey.G },
        { CoCoKey.H, CoCoKey.I, CoCoKey.J, CoCoKey.K, CoCoKey.L, CoCoKey.M, CoCoKey.N, CoCoKey.O },
        { CoCoKey.P, CoCoKey.Q, CoCoKey.R, CoCoKey.S, CoCoKey.T, CoCoKey.U, CoCoKey.V, CoCoKey.W },
        { CoCoKey.X, CoCoKey.Y, CoCoKey.Z, CoCoKey.Up, CoCoKey.Down, CoCoKey.Left, CoCoKey.Right, CoCoKey.Space },
        { CoCoKey.D0, CoCoKey.D1, CoCoKey.D2, CoCoKey.D3, CoCoKey.D4, CoCoKey.D5, CoCoKey.D6, CoCoKey.D7 },
        { CoCoKey.D8, CoCoKey.D9, CoCoKey.Colon, CoCoKey.Semicolon, CoCoKey.Comma, CoCoKey.Minus, CoCoKey.Period, CoCoKey.Slash },
        { CoCoKey.Enter, CoCoKey.Clear, CoCoKey.Break, null, null, null, null, CoCoKey.Shift }
    };

    private static readonly CoCoKey?[,] DragonKeyMatrix =
    {
        { CoCoKey.D0, CoCoKey.D1, CoCoKey.D2, CoCoKey.D3, CoCoKey.D4, CoCoKey.D5, CoCoKey.D6, CoCoKey.D7 },
        { CoCoKey.D8, CoCoKey.D9, CoCoKey.Colon, CoCoKey.Semicolon, CoCoKey.Comma, CoCoKey.Minus, CoCoKey.Period, CoCoKey.Slash },
        { CoCoKey.At, CoCoKey.A, CoCoKey.B, CoCoKey.C, CoCoKey.D, CoCoKey.E, CoCoKey.F, CoCoKey.G },
        { CoCoKey.H, CoCoKey.I, CoCoKey.J, CoCoKey.K, CoCoKey.L, CoCoKey.M, CoCoKey.N, CoCoKey.O },
        { CoCoKey.P, CoCoKey.Q, CoCoKey.R, CoCoKey.S, CoCoKey.T, CoCoKey.U, CoCoKey.V, CoCoKey.W },
        { CoCoKey.X, CoCoKey.Y, CoCoKey.Z, CoCoKey.Up, CoCoKey.Down, CoCoKey.Left, CoCoKey.Right, CoCoKey.Space },
        { CoCoKey.Enter, CoCoKey.Clear, CoCoKey.Break, null, null, null, null, CoCoKey.Shift }
    };

    private readonly string _profile;
    private readonly byte[] _ram;
    private readonly int _ramMask;
    private readonly byte[] _systemRom = new byte[SystemRomSize];
    private readonly uint[] _frame = new uint[Mc6847Vdg.FrameSize];
    private readonly byte[] _textCells = new byte[Mc6847Vdg.AlphanumericCellCount];
    private readonly Lock _frameLock = new();
    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[] _pressedKeys = new bool[Enum.GetValues<CoCoKey>().Length];
    private readonly CoCoKeyboardMapper _keyboardMapper;
    private readonly short[] _audioRing = new short[AudioRingSize];
    private readonly Queue<(CoCoKey Key, bool Shift)> _typeQueue = new();

    private byte[] _cartridge = [];
    private bool _hasSystemRom;
    private IInterruptible? _cpu;
    private Action<bool>? _setFirq;
    private ushort _samRegister;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    private byte _dacLevel;
    private bool _dacEnabled;
    private bool _singleBitSound;
    private long _audioPhase;
    private short _lastAudioSample;
    private int _audioRingRead;
    private int _audioRingCount;

    private (CoCoKey Key, bool Shift)? _activeTypedKey;
    private int _typeFramesRemaining;

    public CoCoBus(string profile = CoCoProfile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string normalized = profile.ToLowerInvariant();
        if (normalized is not (CoCoProfile or Dragon32Profile))
        {
            throw new ArgumentException($"Unsupported CoCo profile '{profile}'. Expected '{CoCoProfile}' or '{Dragon32Profile}'.", nameof(profile));
        }

        _profile = normalized;
        IsDragon32 = _profile == Dragon32Profile;
        if (!IsDragon32) Serial = new CoCoSerialPort(ClockHz);
        int ramSize = IsDragon32 ? Dragon32RamSize : CoCoRamSize;
        _ram = new byte[ramSize];
        _ramMask = ramSize - 1;

        _keyboardMapper = new CoCoKeyboardMapper(IsDragon32 ? DragonKeyMatrix : CoCoKeyMatrix, SetKey, ClearKeys);

        Vdg = new Mc6847Vdg();
        Pia1 = new Pia6820();
        Pia2 = new Pia6820();

        Pia1.PortBOutput += value => { _printerData = value; UpdatePia1PortAInput(); };
        Pia1.Ca2OutputChanged += _ => UpdatePia1PortAInput();
        Pia1.Cb2OutputChanged += _ => UpdatePia1PortAInput();

        Pia2.PortAOutput += value =>
        {
            if (Serial is not null) _serialTxd = (value & 0x02) != 0;
            bool strobe = (value & 0x02) != 0;
            if (IsDragon32 && strobe && !_printerStrobe && PrinterByte is { } send)
            {
                send(_printerData);
                Pia2.SetCa1(false);
                _printerAck = true;
            }
            _printerStrobe = strobe;
            _dacLevel = (byte)((value >> 2) & 0x3F);
            UpdatePia1PortAInput();
        };
        Pia2.PortBOutput += value =>
        {
            Vdg.SetMode(value);
            _singleBitSound = (value & 0x02) != 0;
        };
        Pia2.Cb2OutputChanged += enabled => _dacEnabled = enabled;

        Reset();
    }

    public string Name => IsDragon32 ? "Dragon 32 bus" : "TRS-80 Color Computer 2 bus";
    public string Profile => _profile;
    public bool IsDragon32 { get; }
    public int RamSize => _ram.Length;
    public Mc6847Vdg Vdg { get; }
    public Pia6820 Pia1 { get; }
    public Pia6820 Pia2 { get; }
    public CoCoCassetteDeck Cassette { get; } = new();
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public Mos6551? Rs232Acia { get; private set; }
    public DragonMaplinSerial? MaplinSerial { get; private set; }
    private byte[]? _rs232Rom;

    public void AttachRs232Pak(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (IsDragon32 || rom.Length != 4096 || _diskRom is not null || HasCartridge)
            throw new ArgumentException("The CoCo RS-232 Pak requires a free cartridge slot and a 4096-byte ROM.", nameof(rom));
        _rs232Rom = (byte[])rom.Clone();
        Rs232Acia = new Mos6551(new SerialHostEndpoint(), ClockHz);
        Rs232Acia.Reset();
        UpdateRs232Interrupt();
    }

    public void AttachMaplinSerial()
    {
        if (!IsDragon32 || _diskRom is not null || HasCartridge)
            throw new InvalidOperationException("The Maplin adapter requires a free Dragon 32 cartridge slot.");
        MaplinSerial ??= new();
    }

    public void DetachMaplinSerial() => MaplinSerial = null;

    public void DetachRs232Pak()
    {
        if (Rs232Acia is null) return;
        Rs232Acia = null;
        _rs232Rom = null;
        Pia2.SetCb1(false);
    }
    public CoCoSerialPort? Serial { get; private set; }
    private Wd1793? _fdc;
    private byte[]? _diskRom;
    private byte _diskLatch;
    private bool _lastDiskInterrupt;
    private byte _printerData;
    private bool _printerStrobe;
    private bool _printerAck;
    private bool _serialTxd = true;
    public Action<byte>? PrinterByte { get; set; }
    public bool DiskControllerAttached => _fdc is not null;
    public bool DiskCpuHalted => !IsDragon32 && _fdc is { Drq: false, InterruptRequest: false } && (_diskLatch & 0x80) != 0;

    private void UpdateDiskLines()
    {
        if (_fdc is not { } disk) return;
        if (IsDragon32)
        {
            bool wasIrq = Pia2.IrqB;
            Pia2.SetCb1(disk.Drq);
            if (Pia2.IrqB != wasIrq) _setFirq?.Invoke(Pia2.IrqA || Pia2.IrqB);
        }
        // MAME coco_fdc.cpp: INTRQ clears HALT enable; bit 5 gates NMI on both interfaces.
        if (!IsDragon32 && disk.InterruptRequest) _diskLatch &= 0x7F;
        bool interrupt = disk.InterruptRequest && (_diskLatch & 0x20) != 0;
        if (interrupt && !_lastDiskInterrupt) _cpu?.RaiseNmi();
        _lastDiskInterrupt = interrupt;
    }

    public void AttachDiskController(byte[] rom)
    {
        if (Rs232Acia is not null || MaplinSerial is not null) throw new InvalidOperationException("The cartridge slot is occupied.");
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 8192) throw new ArgumentException("Disk ROM must contain 8192 bytes.", nameof(rom));
        _diskRom = (byte[])rom.Clone();
        _fdc = new Wd1793(byteCycles: ClockHz * 64 / 1_000_000, cpuClockHz: ClockHz,
            delayedSectorCompletion: IsDragon32) { MotorOn = false };
        _diskLatch = 0;
        _lastDiskInterrupt = false;
        UpdateDiskDensity();
    }

    // CoCo FF40 bit 5 selects MFM; Dragon FF48 bit 3 selects FM.
    // https://computerarcheology.com/CoCo/disk-basic-unravelled.pdf
    // https://onasticksoftware.co.uk/dragon/sys4.htm
    private void UpdateDiskDensity() => _fdc?.SetDensity(IsDragon32 ? (_diskLatch & 0x08) == 0 : (_diskLatch & 0x20) != 0);

    public void DetachDiskController() { _fdc = null; _diskRom = null; _diskLatch = 0; _lastDiskInterrupt = false; }
    public void InsertDisk(int drive, IDiskImage image) => (_fdc ?? throw new InvalidOperationException("Disk controller is not attached.")).Insert(drive, image);
    public void EjectDisk(int drive) => _fdc?.Eject(drive);
    public bool HasCartridge => _cartridge.Length > 0;
    public bool HasSystemRom => _hasSystemRom;
    public ReadOnlyMemory<byte> Cartridge => _cartridge;

    public ushort SamRegister => _samRegister;
    public int SamVdgMode => _samRegister & 0x07;
    public int SamDisplayOffset => (_samRegister >> 3) & 0x7F;
    public int DisplayBaseAddress => SamDisplayOffset << 9;
    public bool SamPage1 => (_samRegister & (1 << 10)) != 0;
    public int SamMpuRate => (_samRegister >> 11) & 0x03;
    public int SamMemorySize => (_samRegister >> 13) & 0x03;
    public bool SamMapType1 => (_samRegister & (1 << 15)) != 0;

    public byte DacLevel => _dacLevel;
    public bool DacEnabled => _dacEnabled;
    public bool SingleBitSound => _singleBitSound;
    public bool CassetteMotorOn => Pia2.Ca2;

    public (int Width, int Height) FrameSize => (Mc6847Vdg.FrameWidth, Mc6847Vdg.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => Vdg.IsGraphicsMode ? 0 : Mc6847Vdg.AlphanumericColumns;
    public int Rows => Vdg.IsGraphicsMode ? 0 : Mc6847Vdg.AlphanumericRows;
    public ReadOnlySpan<byte> TextCells => Vdg.IsGraphicsMode ? ReadOnlySpan<byte>.Empty : _textCells;

    public int SampleRate => AudioSampleRate;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu, Action<bool>? setFirq = null)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
        _setFirq = setFirq;
        SyncInterrupts();
    }

    public void Reset()
    {
        TapeRecorder.Restore(new(0, false, [], false));
        Rs232Acia?.Reset();
        MaplinSerial?.Reset();
        _fdc?.Reset();
        if (_fdc is not null) _fdc.MotorOn = false;
        _diskLatch = 0;
        UpdateDiskDensity();
        _lastDiskInterrupt = false;
        _serialTxd = true;
        Serial?.Reset();
        Array.Clear(_ram);
        Array.Clear(_pressedKeys);
        _typeQueue.Clear();
        _activeTypedKey = null;
        _typeFramesRemaining = 0;

        _samRegister = 0;
        _frameCycle = 0;
        _nextLine = 0;
        _dacLevel = 0;
        _dacEnabled = false;
        _singleBitSound = false;
        _audioPhase = 0;
        _lastAudioSample = 0;
        _audioRingRead = 0;
        _audioRingCount = 0;
        Array.Clear(_audioRing);

        Pia1.Reset();
        Pia1.PortAInput = 0xFF;
        Pia1.PortBInput = 0xFF;
        Pia2.Reset();
        Pia2.PortAInput = 0x01;
        Pia2.PortBInput = IsDragon32 ? (byte)0x00 : (byte)0x04;
        if (Rs232Acia is not null) UpdateRs232Interrupt();
        if (_cartridge.Length > 0)
        {
            Pia2.SetCb1(true);
        }

        Vdg.Reset();
        UpdatePia1PortAInput();
        SyncInterrupts();
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address < 0x8000)
        {
            int ramAddr = SamPage1 && !SamMapType1 && SamMemorySize >= 2 && _ram.Length == CoCoRamSize
                ? 0x8000 | address
                : address;
            return _ram[ramAddr];
        }

        if (address < 0xC000)
        {
            if (SamMapType1 && _ram.Length == CoCoRamSize)
            {
                return _ram[address];
            }

            return _hasSystemRom ? _systemRom[address - 0x8000] : (byte)0xFF;
        }

        if (address < 0xFF00)
        {
            if (SamMapType1 && _ram.Length == CoCoRamSize)
            {
                return _ram[address];
            }

            if (MaplinSerial is { } maplin && address is >= 0xC000 and <= 0xC001) return maplin.Read(address & 1);
            if (_rs232Rom is not null && address < 0xE000) return _rs232Rom[(address - 0xC000) & 0xFFF];
            if (_diskRom is not null && address < 0xE000) return _diskRom[address - 0xC000];
            return _cartridge.Length > 0
                ? _cartridge[(address - 0xC000) % _cartridge.Length]
                : (byte)0xFF;
        }

        if (address < 0xFF20)
        {
            UpdatePia1PortAInput();
            byte val = Pia1.Read((uint)(address & 0x03));
            SyncInterrupts();
            return val;
        }

        if (address < 0xFF40)
        {
            UpdateCassetteInput();
            byte val = Pia2.Read((uint)(address & 0x03));
            SyncInterrupts();
            return val;
        }

        if (Rs232Acia is { } acia && address is >= 0xFF68 and <= 0xFF6B)
        {
            byte value = acia.Read((uint)(address - 0xFF68));
            UpdateRs232Interrupt();
            return value;
        }
        if (_fdc is not null && TryDiskRegister(address, out uint register))
        {
            byte value = _fdc.In((ushort)register);
            UpdateDiskLines();
            if (IsDragon32) SyncInterrupts();
            return value;
        }
        if (address >= 0xFFF0)
        {
            return ReadVectorByte(address);
        }

        return 0xFF;
    }

    public byte Peek(ushort address)
    {
        if (MaplinSerial is { } maplin && address is >= 0xC000 and <= 0xC001) return maplin.Peek(address & 1);
        if (address is >= 0xFF00 and < 0xFF20)
        {
            UpdatePia1PortAInput();
            return Pia1.Peek((uint)(address & 0x03));
        }

        if (address is >= 0xFF20 and < 0xFF40)
        {
            UpdateCassetteInput();
            return Pia2.Peek((uint)(address & 0x03));
        }

        if (Rs232Acia is { } acia && address is >= 0xFF68 and <= 0xFF6B)
            return acia.Peek((uint)(address - 0xFF68));
        if (_fdc is not null && TryDiskRegister(address, out _)) return 0xFF;
        return Read(address);
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address < 0x8000)
        {
            int ramAddr = SamPage1 && !SamMapType1 && SamMemorySize >= 2 && _ram.Length == CoCoRamSize
                ? 0x8000 | address
                : address;
            _ram[ramAddr] = value;
            return;
        }

        if (address < 0xFF00)
        {
            if (MaplinSerial is { } maplin && address is >= 0xC000 and <= 0xC001)
            {
                maplin.Write(address & 1, value);
                return;
            }
            if (SamMapType1 && _ram.Length == CoCoRamSize)
            {
                _ram[address] = value;
            }

            return;
        }

        if (address < 0xFF20)
        {
            Pia1.Write((uint)(address & 0x03), value);
            UpdatePia1PortAInput();
            SyncInterrupts();
            return;
        }

        if (address < 0xFF40)
        {
            Pia2.Write((uint)(address & 0x03), value);
            SyncInterrupts();
            return;
        }

        if (Rs232Acia is { } acia && address is >= 0xFF68 and <= 0xFF6B)
        {
            acia.Write((uint)(address - 0xFF68), value);
            UpdateRs232Interrupt();
            return;
        }
        if (_fdc is not null)
        {
            if (TryDiskRegister(address, out uint register))
            {
                // Dragon's WD2797 drives side select from command bit 1 on data commands.
                // https://bitsavers.trailing-edge.com/components/vti/databook/1986_VTI_ASIC_Data_Book.pdf#page=145
                if (IsDragon32 && register == 0 && value >= 0x80 && (value & 0xF0) != 0xD0
                    && !_fdc.IsBusy)
                {
                    _fdc.SelectedSide = (value >> 1) & 1;
                    value &= 0xFD; // the WD1793 otherwise interprets this bit as side compare
                }
                _fdc.Out((ushort)register, value);
                UpdateDiskLines();
                if (IsDragon32) SyncInterrupts();
                return;
            }
            bool latch = IsDragon32 ? address is >= 0xFF48 and <= 0xFF4F : address is >= 0xFF40 and <= 0xFF47;
            if (latch)
            {
                _diskLatch = value;
                UpdateDiskDensity();
                if (IsDragon32)
                {
                    _fdc.SelectedDrive = value & 0x03;
                    _fdc.MotorOn = (value & 0x04) != 0;
                }
                else
                {
                    int select = (value & 0x07) | ((value & 0x40) >> 3);
                    if (select != 0) _fdc.SelectedDrive = System.Numerics.BitOperations.TrailingZeroCount((uint)select);
                    // CoCo DS3 selects the second side when a DS0–DS2 line is also active.
                    // https://github.com/mamedev/mame/blob/master/src/devices/bus/coco/coco_fdc.cpp
                    _fdc.SelectedSide = (value & 0x40) != 0 && (value & 0x07) != 0 ? 1 : 0;
                    _fdc.MotorOn = (value & 0x08) != 0;
                }
                UpdateDiskLines();
                return;
            }
        }

        if (address is >= 0xFFC0 and <= 0xFFDF)
        {
            int bit = (address - 0xFFC0) >> 1;
            if ((address & 1) != 0)
            {
                _samRegister |= (ushort)(1 << bit);
            }
            else
            {
                _samRegister &= (ushort)~(1 << bit);
            }

            return;
        }

        if (address >= 0xFFF0 && SamMapType1 && _ram.Length == CoCoRamSize)
        {
            _ram[address] = value;
        }
    }

    // perf-reviewed 2026-12-20: Release, 2M CPU cycles, Maplin off: CoCo 61.35 -> 62.01 ms,
    // Dragon 54.92 -> 54.71 ms; no per-cycle allocations.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        Pia1.Advance(cycles);
        Pia2.Advance(cycles);
        if (_printerAck) { Pia2.SetCa1(true); _printerAck = false; }
        _fdc?.Advance(cycles);
        if (_fdc is not null) UpdateDiskLines();
        Cassette.Advance(cycles, CassetteMotorOn);
        // The cassette output is the attenuated DAC signal, independent of the speaker mux.
        TapeRecorder.AdvanceLevel(cycles, _dacLevel, CassetteMotorOn);
        if (Rs232Acia is { } acia)
        {
            acia.Advance(cycles);
            UpdateRs232Interrupt();
        }
        MaplinSerial?.Advance(cycles);
        UpdateCassetteInput();
        if (Serial is { } serial)
        {
            serial.Advance(cycles, _serialTxd);
            Pia2.PortBInput = (byte)((Pia2.PortBInput & 0xFE) | (serial.Rxd ? 1 : 0));
        }

        _audioPhase += cycles * AudioSampleRate;
        while (_audioPhase >= ClockHz)
        {
            _audioPhase -= ClockHz;
            EmitAudioSample();
        }

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < LinesPerFrame && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                if (_nextLine == 0)
                {
                    Pia1.SetCb1(true);
                }

                // HSYNC pulse on PIA1 CA1 every scanline
                Pia1.SetCa1(true);
                Pia1.SetCa1(false);

                if (_nextLine < Mc6847Vdg.FrameHeight)
                {
                    Vdg.RenderScanline(_nextLine, _ram, DisplayBaseAddress, _ramMask);
                }
                else if (_nextLine == Mc6847Vdg.FrameHeight)
                {
                    // Field Sync (VSYNC) falling edge at start of vertical blank
                    Pia1.SetCb1(false);
                    PublishFrame();
                    StepTypedText();
                }

                _nextLine++;
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }

        SyncInterrupts();
    }

    public void LoadSystemRom(byte[] romData)
    {
        ArgumentNullException.ThrowIfNull(romData);
        if (romData.Length is 0 or > SystemRomSize)
        {
            throw new ArgumentException($"System ROM must be between 1 and {SystemRomSize} bytes.", nameof(romData));
        }

        Array.Fill(_systemRom, (byte)0xFF);
        int offset = romData.Length <= 0x2000 ? 0x2000 : 0;
        romData.CopyTo(_systemRom, offset);
        _hasSystemRom = true;
    }

    public void ClearSystemRom()
    {
        Array.Clear(_systemRom);
        _hasSystemRom = false;
    }

    public void LoadCartridge(byte[] romData)
    {
        if (Rs232Acia is not null || MaplinSerial is not null) throw new InvalidOperationException("The cartridge slot is occupied.");
        ArgumentNullException.ThrowIfNull(romData);
        if (romData.Length == 0)
        {
            throw new ArgumentException("Cartridge ROM must not be empty.", nameof(romData));
        }

        _cartridge = (byte[])romData.Clone();
        Pia2.SetCb1(true);
        SyncInterrupts();
    }

    public void InsertCartridge(byte[] romData)
    {
        LoadCartridge(romData);
        _ = Interlocked.Exchange(ref _resetRequested, 1);
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        Pia2.SetCb1(false);
        SyncInterrupts();
        _ = Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
        UpdatePia1PortAInput();
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    public void SetKey(CoCoKey key, bool pressed)
    {
        _pressedKeys[(int)key] = pressed;
        UpdatePia1PortAInput();
    }

    public bool IsKeyPressed(CoCoKey key) => _pressedKeys[(int)key];

    public void ClearKeys()
    {
        Array.Clear(_pressedKeys);
        UpdatePia1PortAInput();
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed) =>
        _keyboardMapper.SetPcKey(key, modifiers, pressed);

    public void ReleaseAllKeys() => _keyboardMapper.ReleaseAll();

    public bool EnqueueText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        bool anyAccepted = false;
        foreach (char ch in text)
        {
            if (TryMapChar(ch, out CoCoKey key, out bool shift))
            {
                if (_typeQueue.Count < 512)
                {
                    _typeQueue.Enqueue((key, shift));
                    anyAccepted = true;
                }
            }
        }

        return anyAccepted;
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        if (argb.Length != _frame.Length)
        {
            throw new ArgumentException($"Frame buffer must be {Mc6847Vdg.FrameWidth}x{Mc6847Vdg.FrameHeight} pixels.", nameof(argb));
        }

        lock (_frameLock)
        {
            _frame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int ReadSamples(Span<short> destination)
    {
        int count = Math.Min(destination.Length, _audioRingCount);
        for (int i = 0; i < count; i++)
        {
            destination[i] = _audioRing[(_audioRingRead + i) & AudioRingMask];
        }

        if (count < destination.Length)
        {
            destination[count..].Fill(_lastAudioSample);
        }

        _audioRingRead = (_audioRingRead + count) & AudioRingMask;
        _audioRingCount -= count;
        return count;
    }

    public CoCoBusSnapshot CaptureState() =>
        new(
            _profile,
            (byte[])_ram.Clone(),
            Pia1.CaptureState(),
            Pia2.CaptureState(),
            _samRegister,
            _frameCycle,
            _nextLine,
            _dacLevel,
            _dacEnabled,
            _singleBitSound,
            _audioPhase,
            _lastAudioSample,
            (short[])_audioRing.Clone(),
            _audioRingRead,
            _audioRingCount,
            Cassette.Capture(),
            _fdc?.CaptureState(),
            _diskLatch,
            Serial?.CaptureState(),
            _serialTxd,
            _lastDiskInterrupt,
            _printerStrobe,
            _printerAck,
            _printerData,
            TapeRecorder.Capture(),
            _rs232Rom?.ToArray(),
            Rs232Acia?.CaptureState(),
            MaplinSerial?.CaptureState());

    public void RestoreState(CoCoBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.Profile, _profile, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Bus profile mismatch in snapshot.", nameof(snapshot));
        }

        if (snapshot.Ram is null || snapshot.Ram.Length != _ram.Length)
        {
            throw new ArgumentException($"CoCo bus snapshot must contain {_ram.Length} bytes of RAM.", nameof(snapshot));
        }

        if (snapshot.AudioRing is null || snapshot.AudioRing.Length != AudioRingSize)
        {
            throw new ArgumentException($"CoCo bus snapshot must contain {AudioRingSize} audio ring samples.", nameof(snapshot));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.FrameCycle);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.NextLine);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.NextLine, LinesPerFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.AudioRingRead);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(snapshot.AudioRingRead, AudioRingSize);
        ArgumentOutOfRangeException.ThrowIfNegative(snapshot.AudioRingCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(snapshot.AudioRingCount, AudioRingSize);

        snapshot.Ram.CopyTo(_ram, 0);
        Pia1.RestoreState(snapshot.Pia1);
        Pia2.RestoreState(snapshot.Pia2);
        _samRegister = snapshot.SamRegister;
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _dacLevel = (byte)(snapshot.DacLevel & 0x3F);
        _dacEnabled = snapshot.DacEnabled;
        _singleBitSound = snapshot.SingleBitSound;
        _audioPhase = snapshot.AudioPhase;
        _lastAudioSample = snapshot.LastAudioSample;
        snapshot.AudioRing.CopyTo(_audioRing, 0);
        _audioRingRead = snapshot.AudioRingRead;
        _audioRingCount = snapshot.AudioRingCount;
        Cassette.Restore(snapshot.Cassette ?? new([], 0, 0, false));
        TapeRecorder.Restore(snapshot.TapeRecording ?? new(0, false, [], false));
        if (snapshot.Rs232Rom is { } rs232Rom)
        {
            AttachRs232Pak(rs232Rom);
            if (snapshot.Rs232 is { } rs232) Rs232Acia!.RestoreState(rs232);
            UpdateRs232Interrupt();
        }
        else DetachRs232Pak();
        if (snapshot.Maplin is { } maplin)
        {
            AttachMaplinSerial();
            MaplinSerial!.RestoreState(maplin);
        }
        else DetachMaplinSerial();
        if (_fdc is not null && snapshot.Fdc is not null) _fdc.RestoreState(snapshot.Fdc);
        _diskLatch = snapshot.DiskLatch;
        UpdateDiskDensity();
        if (snapshot.Serial is { } serial) Serial?.RestoreState(serial);
        else Serial?.Reset();
        _serialTxd = snapshot.SerialTxd;
        _lastDiskInterrupt = snapshot.LastDiskInterrupt;
        _printerStrobe = snapshot.PrinterStrobe;
        _printerAck = snapshot.PrinterAck;
        _printerData = snapshot.PrinterData;
        UpdateCassetteInput();
        _ = Interlocked.Exchange(ref _resetRequested, 0);

        UpdatePia1PortAInput();
        SyncInterrupts();
        PublishFrame();
    }

    private bool TryDiskRegister(ushort address, out uint register)
    {
        int start = IsDragon32 ? 0xFF40 : 0xFF48;
        register = (uint)(address - start);
        return address >= start && address <= start + 3;
    }

    private void UpdateCassetteInput() =>
        Pia2.PortAInput = (byte)((Pia2.PortAInput & 0xFE) | (Cassette.InputHigh && CassetteMotorOn ? 1 : 0));

    private byte ReadVectorByte(ushort address)
    {
        if (SamMapType1 && _ram.Length == CoCoRamSize)
        {
            return _ram[address];
        }

        int vecOffset = address & 0x0F;
        if (_hasSystemRom)
        {
            return _systemRom[0x3FF0 + vecOffset];
        }

        if (_cartridge.Length >= 0x4000)
        {
            ushort cartReset = (ushort)((_cartridge[0x3FFE] << 8) | _cartridge[0x3FFF]);
            if (cartReset is not (0x0000 or 0xFFFF))
            {
                return _cartridge[0x3FF0 + vecOffset];
            }
        }

        if (_cartridge.Length > 0)
        {
            // Default hardware vectors point to cartridge start $C000 when no system BASIC ROM is loaded.
            return (address & 1) == 0 ? (byte)0xC0 : (byte)0x00;
        }

        return 0x00;
    }

    private void UpdatePia1PortAInput()
    {
        byte colPins = Pia1.PortBPins;
        CoCoKey?[,] matrix = IsDragon32 ? DragonKeyMatrix : CoCoKeyMatrix;
        byte result = 0x7F;

        for (int row = 0; row < 7; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                if ((colPins & (1 << col)) == 0 && matrix[row, col] is { } key && _pressedKeys[(int)key])
                {
                    result &= (byte)~(1 << row);
                    break;
                }
            }
        }

        // Joystick fire buttons pull PA0 (right/port 1) and PA1 (left/port 2) low
        if ((_joysticks[0] & JoystickButtons.Fire) != 0)
        {
            result &= 0xFE;
        }

        if ((_joysticks[1] & JoystickButtons.Fire) != 0)
        {
            result &= 0xFD;
        }

        // Analog joystick comparator: PIA1 CA2 = SEL0, PIA1 CB2 = SEL1
        int axisSelect = (Pia1.Cb2 ? 2 : 0) | (Pia1.Ca2 ? 1 : 0);
        int axisValue = GetJoystickAxis6Bit(axisSelect);
        if (axisValue >= _dacLevel)
        {
            result |= 0x80;
        }

        Pia1.PortAInput = result;
    }

    private int GetJoystickAxis6Bit(int axisSelect)
    {
        JoystickButtons joy = _joysticks[(axisSelect >> 1) & 1];
        if ((axisSelect & 1) == 0)
        {
            if ((joy & JoystickButtons.Left) != 0) return 0;
            if ((joy & JoystickButtons.Right) != 0) return 63;
            return 32;
        }

        if ((joy & JoystickButtons.Up) != 0) return 0;
        if ((joy & JoystickButtons.Down) != 0) return 63;
        return 32;
    }

    private void UpdateRs232Interrupt()
    {
        if (Rs232Acia is { } acia) Pia2.SetCb1(!acia.Irq);
        SyncInterrupts();
    }

    private void SyncInterrupts()
    {
        _cpu?.SetIrq(Pia1.IrqA || Pia1.IrqB);
        _setFirq?.Invoke(Pia2.IrqA || Pia2.IrqB);
    }

    private void EmitAudioSample()
    {
        int sample = _dacEnabled ? (_dacLevel - 32) * 384 : 0;
        if (_singleBitSound)
        {
            sample += 3072;
        }

        _lastAudioSample = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
        int write = (_audioRingRead + _audioRingCount) & AudioRingMask;
        _audioRing[write] = _lastAudioSample;
        if (_audioRingCount == AudioRingSize)
        {
            _audioRingRead = (_audioRingRead + 1) & AudioRingMask;
        }
        else
        {
            _audioRingCount++;
        }
    }

    private void PublishFrame()
    {
        int displayBase = DisplayBaseAddress;
        lock (_frameLock)
        {
            Vdg.CopyFrame(_frame);
            if (!Vdg.IsGraphicsMode)
            {
                for (int i = 0; i < Mc6847Vdg.AlphanumericCellCount; i++)
                {
                    _textCells[i] = Mc6847Vdg.ToAscii(_ram[(displayBase + i) & _ramMask]);
                }
            }

            _frameVersion++;
        }
    }

    private void StepTypedText()
    {
        if (_activeTypedKey is { } active)
        {
            if (--_typeFramesRemaining > 0)
            {
                return;
            }

            _pressedKeys[(int)active.Key] = false;
            if (active.Shift)
            {
                _pressedKeys[(int)CoCoKey.Shift] = false;
            }

            _activeTypedKey = null;
            _typeFramesRemaining = 1;
            UpdatePia1PortAInput();
            return;
        }

        if (_typeFramesRemaining > 0)
        {
            _typeFramesRemaining--;
            return;
        }

        if (_typeQueue.TryDequeue(out (CoCoKey Key, bool Shift) next))
        {
            _activeTypedKey = next;
            _typeFramesRemaining = 2;
            _pressedKeys[(int)next.Key] = true;
            if (next.Shift)
            {
                _pressedKeys[(int)CoCoKey.Shift] = true;
            }

            UpdatePia1PortAInput();
        }
    }

    private static bool TryMapChar(char ch, out CoCoKey key, out bool shift)
    {
        shift = false;
        switch (ch)
        {
            case '\r' or '\n': key = CoCoKey.Enter; return true;
            case ' ': key = CoCoKey.Space; return true;
            case '\b': key = CoCoKey.Left; return true;
            case '@': key = CoCoKey.At; return true;
            case ':': key = CoCoKey.Colon; return true;
            case ';': key = CoCoKey.Semicolon; return true;
            case ',': key = CoCoKey.Comma; return true;
            case '-': key = CoCoKey.Minus; return true;
            case '.': key = CoCoKey.Period; return true;
            case '/': key = CoCoKey.Slash; return true;
            case '!': key = CoCoKey.D1; shift = true; return true;
            case '"': key = CoCoKey.D2; shift = true; return true;
            case '#': key = CoCoKey.D3; shift = true; return true;
            case '$': key = CoCoKey.D4; shift = true; return true;
            case '%': key = CoCoKey.D5; shift = true; return true;
            case '&': key = CoCoKey.D6; shift = true; return true;
            case '\'': key = CoCoKey.D7; shift = true; return true;
            case '(': key = CoCoKey.D8; shift = true; return true;
            case ')': key = CoCoKey.D9; shift = true; return true;
            case '*': key = CoCoKey.Colon; shift = true; return true;
            case '+': key = CoCoKey.Semicolon; shift = true; return true;
            case '<': key = CoCoKey.Comma; shift = true; return true;
            case '=': key = CoCoKey.Minus; shift = true; return true;
            case '>': key = CoCoKey.Period; shift = true; return true;
            case '?': key = CoCoKey.Slash; shift = true; return true;
            case >= '0' and <= '9':
                key = CoCoKey.D0 + (ch - '0');
                return true;
            case >= 'A' and <= 'Z':
                key = CoCoKey.A + (ch - 'A');
                return true;
            case >= 'a' and <= 'z':
                key = CoCoKey.A + (ch - 'a');
                return true;
            default:
                key = default;
                return false;
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is not (1 or 2))
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "CoCo supports controller ports 1 and 2.");
        }
    }
}
