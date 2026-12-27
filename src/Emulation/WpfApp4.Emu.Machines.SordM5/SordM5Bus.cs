using System.Security.Cryptography;
using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Devices.Tms9918;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.SordM5;

public sealed record SordM5BusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] Cartridge,
    long FrameCycle,
    int NextLine,
    bool ExtendedRam,
    SordM5TapeState? Tape = null,
    byte TapeControl = 0,
    SordFd5State? Fd5 = null, SordSi5State? Si5 = null, SordM5CtcState? Ctc = null, CassetteSignalState? Recording = null,
    bool CartridgeRam = false, byte PrinterData = 0, bool PrinterBusy = false, SordPi5State? StandalonePi5 = null,
    byte[]? Si5Rom = null, bool Si5ExternalMemorySelect = false, bool ResetKeyPressed = false);

public sealed record SordM5CtcState(byte Vector, bool[] InterruptEnabled, bool[] CounterMode, int[] Prescaler,
    bool[] AwaitingConstant, byte[] Constant, long[] Counter, bool[] Running, bool[] Pending, int SerialClockPhase, bool SerialRisingEdge = false);

public sealed class SordM5Bus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput, IMatrixKeyboard
{
    public const int ClockHz = 3_579_545; // 3.579545 MHz Z80
    public const int CyclesPerLine = 228;
    public const int LinesPerFrame = 262;
    public const int CyclesPerFrame = CyclesPerLine * LinesPerFrame;
    public const int RomSize = 8 * 1024; // 8 KB BIOS ROM (0x0000–0x1FFF)
    public const int BaseRamSize = 4 * 1024; // 4 KB RAM (0x7000–0x7FFF)
    public const int ExpandedRamSize = 64 * 1024; // Up to 64 KB or 32 KB expansion

    private readonly byte[] _rom = new byte[RomSize];
    private readonly byte[] _ram = new byte[ExpandedRamSize];
    private readonly bool _is32k;
    private readonly byte[] _indices = new byte[Tms9918a.FrameSize];
    private readonly uint[] _frame = new uint[Tms9918a.FrameSize];
    private readonly Lock _frameLock = new();

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[,] _keyMatrix = new bool[7, 8];
    private readonly MatrixKeyboardMap _keyboardMap;
    private byte[] _cartridge = [];
    private bool _cartridgeRam;
    private IInterruptible? _cpu;
    private long _frameCycle;
    private int _nextLine;
    private long _frameVersion;
    private int _resetRequested;

    private byte _keyboardRowSelect;
    private byte _tapePrinterStatus;
    private byte _resetKeyStatus;
    private byte _printerData;
    public Action<byte>? PrinterByteWritten { get; set; }
    // IC46 inverts PBUSY onto D1: https://www.8bity.cz/files/Sord/sord_m5_scheme_mono.bmp
    public bool PrinterReady { get; set; }
    public SordM5CassetteDeck Cassette { get; } = new();
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    public SordSi5? Si5 { get; private set; }
    private byte[]? _si5Rom;
    public bool Si5HasRom => _si5Rom is not null;
    public bool Si5ExternalMemorySelect { get; private set; }
    public byte[]? GetSi5Rom() => _si5Rom is null ? null : (byte[])_si5Rom.Clone();

    public void SetSi5Attached(bool attached, byte[]? rom = null, bool externalMemorySelect = false)
    {
        if (attached && rom is not null)
        {
            if (rom.Length != RomSize) throw new ArgumentException("SI-5 ROM must be 8 KB.", nameof(rom));
            if (externalMemorySelect ? _cartridge.Length > 0x4000 : HasCartridge)
                throw new InvalidOperationException("SI-5 ROM overlaps the cartridge.");
        }
        Si5ExternalMemorySelect = attached && externalMemorySelect;
        _si5Rom = attached && rom is not null ? (byte[])rom.Clone() : null;
        if (attached) Si5 ??= new();
        else if (Si5 is not null)
        {
            Si5 = null;
            _ctcIrqPending[SerialInterruptChannel] = false;
            UpdateIrqLine();
        }
    }

    private int _serialClockPhase;
    private bool _serialRisingEdge;

    public SordFd5? Fd5 { get; private set; }
    private SordPi5? _standalonePi5;
    public SordPi5? Pi5 => Fd5?.Interface ?? _standalonePi5;
    public bool StandalonePi5 => _standalonePi5 is not null;
    public void AttachPi5() => _standalonePi5 ??= Fd5?.Interface ?? new();
    public void DetachPi5()
    {
        if (Fd5 is not null) throw new InvalidOperationException("Disconnect FD-5 before PI-5.");
        _standalonePi5 = null;
    }
    public void AttachFd5(ReadOnlySpan<byte> rom)
    {
        var board = new SordFd5(rom, _standalonePi5);
        Fd5?.Disconnect();
        Fd5 = board;
    }
    public void DetachFd5() { Fd5?.Disconnect(); Fd5 = null; }
    public bool CassetteMotorOn => (_tapePrinterStatus & 2) != 0;
    private Action<byte>? _raiseIrq;

    // Z80 CTC (4 channels on ports 0x00..0x03)
    private byte _ctcVectorBase;
    private readonly bool[] _ctcIntEnable = new bool[4];
    private readonly bool[] _ctcCounterMode = new bool[4];
    private readonly int[] _ctcPrescaler = [16, 16, 16, 16];
    private readonly bool[] _ctcAwaitingConstant = new bool[4];
    private readonly byte[] _ctcTimeConstant = new byte[4];
    private readonly long[] _ctcCounter = new long[4];
    private readonly bool[] _ctcRunning = new bool[4];
    private readonly bool[] _ctcIrqPending = new bool[4];
    // EXINT enters CK0 on IC19: https://www.8bity.cz/files/Sord/sord_m5_scheme_mono.bmp
    private const int SerialInterruptChannel = 0;

    public SordM5Bus(byte[]? biosRom = null, bool is32k = false)
    {
        _is32k = is32k;
        if (biosRom is not null)
        {
            Array.Copy(biosRom, 0, _rom, 0, Math.Min(biosRom.Length, RomSize));
        }
        else
        {
            _rom[0] = 0xF3; // DI
            _rom[1] = 0xC3; // JP 0x0000
            _rom[2] = 0x00;
            _rom[3] = 0x00;
        }

        Vdp = new Tms9918a();
        Psg = new Sn76489Psg();
        _keyboardMap = BuildKeyboardMap();
        Reset();
    }

    public string Name => "Sord M5 Bus";
    public Tms9918a Vdp { get; }
    public Sn76489Psg Psg { get; }
    public bool Is32k => _is32k;
    public bool HasCartridge => _cartridge.Length > 0;

    public (int Width, int Height) FrameSize => (Tms9918a.FrameWidth, Tms9918a.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => 0;
    public int Rows => 0;
    public ReadOnlySpan<byte> TextCells => ReadOnlySpan<byte>.Empty;
    public int SampleRate => Sn76489Psg.SampleRate;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void AttachVectorInterrupt(Action<byte> raiseIrq)
    {
        ArgumentNullException.ThrowIfNull(raiseIrq);
        _raiseIrq = raiseIrq;
    }

    public void AcknowledgeInterrupt()
    {
        for (int ch = 0; ch < 4; ch++)
        {
            if (_ctcIrqPending[ch])
            {
                _ctcIrqPending[ch] = false;
                break;
            }
        }
        UpdateIrqLine();
    }

    public void Reset()
    {
        Fd5?.Reset();
        if (Fd5 is null) _standalonePi5?.Reset();
        Si5?.Reset();
        _serialClockPhase = 0;
        _serialRisingEdge = false;
        Array.Clear(_ram);
        Vdp.Reset();
        Psg.Reset();
        _frameCycle = 0;
        _nextLine = 0;
        _keyboardRowSelect = 0;
        _tapePrinterStatus = 0;
        _printerData = 0;
        _ctcVectorBase = 0;
        Array.Clear(_ctcIntEnable);
        Array.Clear(_ctcCounterMode);
        Array.Fill(_ctcPrescaler, 16);
        Array.Clear(_ctcAwaitingConstant);
        Array.Clear(_ctcTimeConstant);
        Array.Clear(_ctcCounter);
        Array.Clear(_ctcRunning);
        Array.Clear(_ctcIrqPending);
        Vdp.RenderFramePreserveStatus(_indices);
        PublishFrame();
    }

    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    // perf-reviewed 2026-12-20: 12M mixed reads, Release without tiering; SI-5 off 35.18 -> 35.42 ms, on 37.00 -> 36.88 ms, 0 B.
    public byte Read(ushort address)
    {
        if (address < 0x2000)
        {
            // 0x0000–0x1FFF: BIOS / Monitor ROM
            return _rom[address % RomSize];
        }
        else if (address < 0x7000)
        {
            // SI-5 jumper I2 selects ROM1 (B22) or EXM (B23).
            if (_si5Rom is not null && (Si5ExternalMemorySelect ? address >= 0x6000 : address < 0x4000))
                return _si5Rom[Si5ExternalMemorySelect ? address - 0x6000 : address - 0x2000];
            // 0x2000–0x6FFF: Cartridge ROM (up to 20 KB)
            int cartOffset = address - 0x2000;
            if (_cartridge.Length > 0 && cartOffset < _cartridge.Length)
            {
                return _cartridge[cartOffset];
            }
            return 0xFF;
        }
        else if (address < 0x8000)
        {
            // 0x7000–0x7FFF: 4 KB internal RAM
            return _ram[address];
        }
        else
        {
            // BASIC-G/F cartridges provide 4 KB at 8000h; EM-5 provides 32 KB.
            if (_is32k || (_cartridgeRam && address < 0x9000))
            {
                return _ram[address];
            }
            return 0xFF;
        }
    }

    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address >= 0x7000 && address < 0x8000)
        {
            _ram[address] = value;
        }
        else if (address >= 0x8000)
        {
            if (_is32k || (_cartridgeRam && address < 0x9000))
            {
                _ram[address] = value;
            }
        }
    }

    private static byte DecodePort(ushort port)
    {
        byte p = (byte)port;
        return p switch
        {
            < 0x10 => (byte)(p & 3),
            < 0x20 => (byte)(p & 0xf1),
            < 0x30 => 0x20,
            < 0x40 => (byte)(p & 0xf7),
            < 0x50 => 0x40,
            < 0x60 => 0x50,
            _ => p
        };
    }

    // perf-reviewed 2026-12-21: 90 frames polling 50h with expansions off, Release best of seven, 74.71 -> 74.50 ms, 0 B.
    public byte In(ushort port)
    {
        byte p = DecodePort(port);
        if (p is >= 0x70 and <= 0x73 && Pi5 is not null) return Pi5.HostRead(p);
        if ((p & 0xf0) == 0x60 && Si5 is { } serial)
        {
            if ((p & 1) != 0) return serial.ReadStatus();
            bool wasReady = serial.ReceiveReady;
            byte value = serial.ReadData();
            if (wasReady && _serialRisingEdge && ClockSerialInterrupt()) UpdateIrqLine();
            return value;
        }
        if (p >= 0x30 && p <= 0x37)
        {
            // Keyboard rows and joystick (0x37)
            int row = p & 0x07;
            if (row == 7)
            {
                // Both joystick direction nibbles are active high.
                byte jbits = 0x00;
                for (int i = 0; i < _joysticks.Length; i++)
                {
                    var joystick = _joysticks[i];
                    int bits = 0;
                    if ((joystick & JoystickButtons.Right) != 0) bits |= 1;
                    if ((joystick & JoystickButtons.Up) != 0) bits |= 2;
                    if ((joystick & JoystickButtons.Left) != 0) bits |= 4;
                    if ((joystick & JoystickButtons.Down) != 0) bits |= 8;
                    jbits |= (byte)(bits << (i * 4));
                }
                return jbits;
            }
            else if (row < 7)
            {
                byte b = 0x00;
                for (int col = 0; col < 8; col++)
                {
                    if (_keyMatrix[row, col])
                    {
                        b |= (byte)(1 << col);
                    }
                }
                return b;
            }
            return 0x00;
        }
        else if (p <= 0x03)
        {
            int ch = p & 0x03;
            if (!_ctcRunning[ch])
            {
                return _ctcTimeConstant[ch];
            }
            int prescaler = _ctcPrescaler[ch];
            return (byte)Math.Clamp((_ctcCounter[ch] + prescaler - 1) / prescaler, 0, 255);
        }
        else if (p == 0x11)
        {
            // TMS9918a Status read
            byte status = Vdp.Read(1);
            UpdateIrqLine();
            return status;
        }
        else if (p == 0x10)
        {
            // TMS9918a VRAM read
            return Vdp.Read(0);
        }
        else if (p == 0x50)
        {
            return (byte)(_resetKeyStatus | (Cassette.Level ? 1 : 0) | (PrinterReady ? 2 : 0));
        }
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        byte p = DecodePort(port);
        if (p is >= 0x70 and <= 0x73 && Pi5 is not null) { Pi5.HostWrite(p, value); return; }
        if (p <= 0x03)
        {
            WriteCtc(p & 0x03, value);
        }
        else if ((p & 0xf0) == 0x60 && Si5 is { } serial)
        {
            if ((p & 1) == 0) serial.WriteData(value);
            else
            {
                bool wasReady = serial.ReceiveReady;
                serial.WriteControl(value);
                if (wasReady && !serial.ReceiveReady && _serialRisingEdge && ClockSerialInterrupt()) UpdateIrqLine();
            }
        }
        else if (p == 0x10)
        {
            // TMS9918a VRAM data write
            Vdp.Write(0, value);
        }
        else if (p == 0x11)
        {
            // TMS9918a control write
            Vdp.Write(1, value);
            UpdateIrqLine();
        }
        else if (p == 0x20)
        {
            // SN76489 PSG write
            Psg.Write(value);
        }
        else if (p >= 0x30 && p <= 0x37)
        {
            _keyboardRowSelect = (byte)(p & 0x07);
        }
        else if (p == 0x40)
        {
            _printerData = value;
        }
        else if (p == 0x50)
        {
            // Sord common output register: bit 0 is printer strobe and tape output, bit 1 is tape remote.
            if ((_tapePrinterStatus & 1) != 0 && (value & 1) == 0) PrinterByteWritten?.Invoke(_printerData);
            _tapePrinterStatus = value;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;

        Psg.Advance(cycles * 15, ClockHz * 15);
        Fd5?.Advance(cycles);
        if (CassetteMotorOn) Cassette.Advance(cycles);
        // MAME maps output bit 0 = 1 to negative cassette voltage.
        if (TapeRecorder.IsRecording) TapeRecorder.Advance(cycles, (_tapePrinterStatus & 1) == 0, CassetteMotorOn);
        AdvanceCtc(cycles);

        _frameCycle += cycles;
        while (true)
        {
            while (_nextLine < 192 && _frameCycle >= (_nextLine + 1) * CyclesPerLine)
            {
                Vdp.RenderLine(_indices, _nextLine);
                if (++_nextLine == 192)
                {
                    Vdp.EndFrame(_indices);
                    UpdateIrqLine();
                    PublishFrame();
                }
            }

            if (_frameCycle < CyclesPerFrame)
            {
                break;
            }

            _frameCycle -= CyclesPerFrame;
            _nextLine = 0;
        }
    }

    private void WriteCtc(int ch, byte value)
    {
        if (_ctcAwaitingConstant[ch])
        {
            _ctcTimeConstant[ch] = value;
            int count = value == 0 ? 256 : value;
            _ctcCounter[ch] = (long)count * _ctcPrescaler[ch];
            _ctcAwaitingConstant[ch] = false;
            _ctcRunning[ch] = true;
            return;
        }

        if ((value & 0x01) == 0)
        {
            _ctcVectorBase = (byte)(value & 0xF8);
            return;
        }

        if (ch == SerialInterruptChannel) _serialRisingEdge = (value & 0x10) != 0;
        _ctcIntEnable[ch] = (value & 0x80) != 0;
        _ctcCounterMode[ch] = (value & 0x40) != 0;
        _ctcPrescaler[ch] = (value & 0x20) != 0 ? 256 : 16;
        _ctcAwaitingConstant[ch] = (value & 0x04) != 0;
        if ((value & 0x02) != 0)
        {
            _ctcRunning[ch] = false;
            _ctcIrqPending[ch] = false;
            UpdateIrqLine();
        }
    }

    // perf-reviewed 2026-12-21: SI-5 1M transfers, Release best of five 214.3 -> 213.1 ms, 24 -> 24 B.
    private void AdvanceCtc(long cycles)
    {
        // TMS9918 GROMCLK (CPU clock / 8) feeds CTC 2. CTC 2 ZC clocks the SI-5 8251.
        // The inverted RxRDY signal reaches CTC 0 via EXINT, as shown on the M5 motherboard schematic.
        long serialClock = 0;
        if (Si5 is not null)
        {
            long phase = cycles + _serialClockPhase;
            serialClock = phase / 8;
            _serialClockPhase = (int)(phase % 8);
        }

        bool changed = false;
        for (int ch = 0; ch < 4; ch++)
        {
            if (!_ctcRunning[ch] || (_ctcCounterMode[ch] && (ch != 2 || Si5 is null)))
            {
                continue;
            }

            _ctcCounter[ch] -= _ctcCounterMode[ch] ? serialClock * _ctcPrescaler[ch] : cycles;
            if (_ctcCounter[ch] <= 0)
            {
                int count = _ctcTimeConstant[ch] == 0 ? 256 : _ctcTimeConstant[ch];
                long period = (long)count * _ctcPrescaler[ch];
                if (ch == 2 && Si5 is { } serial)
                {
                    bool receiveReady = serial.ReceiveReady;
                    serial.Advance(1 - _ctcCounter[ch] / period);
                    if (!receiveReady && serial.ReceiveReady && !_serialRisingEdge)
                        changed |= ClockSerialInterrupt();
                }
                _ctcCounter[ch] = ((_ctcCounter[ch] % period) + period) % period;
                if (_ctcCounter[ch] == 0)
                {
                    _ctcCounter[ch] = period;
                }
                if (_ctcIntEnable[ch])
                {
                    _ctcIrqPending[ch] = true;
                    changed = true;
                }
            }
        }
        if (changed)
        {
            UpdateIrqLine();
        }
    }

    private bool ClockSerialInterrupt()
    {
        const int channel = SerialInterruptChannel;
        if (!_ctcRunning[channel] || !_ctcCounterMode[channel]) return false;

        _ctcCounter[channel] -= _ctcPrescaler[channel];
        if (_ctcCounter[channel] > 0) return false;

        int constant = _ctcTimeConstant[channel] == 0 ? 256 : _ctcTimeConstant[channel];
        _ctcCounter[channel] = (long)constant * _ctcPrescaler[channel];
        if (!_ctcIntEnable[channel]) return false;

        _ctcIrqPending[channel] = true;
        return true;
    }

    private void UpdateIrqLine()
    {
        for (int ch = 0; ch < 4; ch++)
        {
            if (_ctcIrqPending[ch])
            {
                byte vector = (byte)(_ctcVectorBase | (ch << 1));
                if (_raiseIrq is not null) _raiseIrq(vector);
                else _cpu?.SetIrq(true);
                return;
            }
        }

        if (Vdp.IntPending)
        {
            byte vector = (byte)(_ctcVectorBase | 0x06);
            if (_raiseIrq is not null) _raiseIrq(vector);
            else _cpu?.SetIrq(true);
        }
        else
        {
            _cpu?.SetIrq(false);
        }
    }

    public void InsertCartridge(byte[] romData, bool? hasRam = null)
    {
        ArgumentNullException.ThrowIfNull(romData);
        if (_si5Rom is not null && (!Si5ExternalMemorySelect || romData.Length > 0x4000))
            throw new InvalidOperationException("The cartridge overlaps the SI-5 ROM.");
        _cartridge = (byte[])romData.Clone();
        _cartridgeRam = hasRam ?? HasBasicCartridgeRam(romData);
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    private static bool HasBasicCartridgeRam(byte[] romData)
    {
        if (romData.Length is not (16384 or 20480)) return false;
        // Match MAME's cartridge catalog identifiers. This hash is not used for security.
#pragma warning disable CA5350
        string hash = Convert.ToHexString(SHA1.HashData(romData));
#pragma warning restore CA5350
        return hash is "071FA84C7B10D9D7841C504564825609EBF66140" or "9942B8F05A441B5DEE7AB31EC5B8A643F7E268B8";
    }

    public void EjectCartridge()
    {
        _cartridge = [];
        _cartridgeRam = false;
        Interlocked.Exchange(ref _resetRequested, 1);
    }

    internal bool TakeResetRequest() => Interlocked.Exchange(ref _resetRequested, 0) != 0;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
    }

    public JoystickButtons GetJoystick(int port)
    {
        ValidatePort(port);
        return _joysticks[port - 1];
    }

    public void SetKey(string keyName, bool pressed)
    {
        if (PcKeyParser.TryParse(keyName, out PcKey key))
        {
            _ = SetPcKey(key, PcKeyModifiers.None, pressed);
        }
    }

    public bool SetPcKey(PcKey key, PcKeyModifiers modifiers, bool pressed)
    {
        if (key == PcKey.Escape)
        {
            _resetKeyStatus = pressed ? (byte)0x80 : (byte)0;
            return true;
        }
        return _keyboardMap.SetPcKey(key, modifiers, pressed);
    }

    public void ReleaseAllKeys()
    {
        _resetKeyStatus = 0;
        _keyboardMap.ReleaseAll();
    }

    private MatrixKeyboardMap BuildKeyboardMap()
    {
        // Sord M5 7x8 keyboard matrix (ports 0x30..0x36, active-high bits 0..7)
        MatrixKeyboardMap map = new MatrixKeyboardMap(7, 8, (r, c, down) => _keyMatrix[r, c] = down)
            .Map(PcKey.LeftCtrl, 0, 0).Map(PcKey.RightCtrl, 0, 0)
            .Map(PcKey.LeftAlt, 0, 1).Map(PcKey.RightAlt, 0, 1).Map(PcKey.F1, 0, 1).Map(PcKey.Tab, 0, 1)
            .Map(PcKey.LeftShift, 0, 2).Map(PcKey.RightShift, 0, 3)
            .Map(PcKey.Space, 0, 6).Map(PcKey.Enter, 0, 7)
            .Map(PcKey.D1, 1, 0).Map(PcKey.D2, 1, 1).Map(PcKey.D3, 1, 2).Map(PcKey.D4, 1, 3)
            .Map(PcKey.D5, 1, 4).Map(PcKey.D6, 1, 5).Map(PcKey.D7, 1, 6).Map(PcKey.D8, 1, 7)
            .Map(PcKey.Q, 2, 0).Map(PcKey.W, 2, 1).Map(PcKey.E, 2, 2).Map(PcKey.R, 2, 3)
            .Map(PcKey.T, 2, 4).Map(PcKey.Y, 2, 5).Map(PcKey.U, 2, 6).Map(PcKey.I, 2, 7)
            .Map(PcKey.A, 3, 0).Map(PcKey.S, 3, 1).Map(PcKey.D, 3, 2).Map(PcKey.F, 3, 3)
            .Map(PcKey.G, 3, 4).Map(PcKey.H, 3, 5).Map(PcKey.J, 3, 6).Map(PcKey.K, 3, 7)
            .Map(PcKey.Z, 4, 0).Map(PcKey.X, 4, 1).Map(PcKey.C, 4, 2).Map(PcKey.V, 4, 3)
            .Map(PcKey.B, 4, 4).Map(PcKey.N, 4, 5).Map(PcKey.M, 4, 6).Map(PcKey.OemComma, 4, 7)
            .Map(PcKey.D9, 5, 0).Map(PcKey.D0, 5, 1).Map(PcKey.OemMinus, 5, 2)
            .Map(PcKey.OemPlus, 5, 3).Map(PcKey.OemPeriod, 5, 4).Map(PcKey.OemQuestion, 5, 5)
            .Map(PcKey.OemTilde, 5, 6)
            .Map(PcKey.O, 6, 0).Map(PcKey.P, 6, 1).Map(PcKey.OemOpenBrackets, 6, 2)
            .Map(PcKey.OemCloseBrackets, 6, 3).Map(PcKey.L, 6, 4)
            .Map(PcKey.OemSemicolon, 6, 5).Map(PcKey.OemQuotes, 6, 6).Map(PcKey.OemPipe, 6, 7)
            .MapChord(PcKey.OemPipe, PcKeyModifiers.Alt, 5, 7)
            // M5 uses CTRL+H for backspace. Cursor codes use CTRL with the indicated keys.
            .Map(PcKey.Backspace, 3, 5, new(0, 0))
            .Map(PcKey.Delete, 3, 5, new(0, 0))
            .Map(PcKey.Left, 6, 5, new(0, 0)).Map(PcKey.Right, 6, 6, new(0, 0))
            .Map(PcKey.Up, 6, 2, new(0, 0)).Map(PcKey.Down, 5, 5, new(0, 0));
        for (PcKey key = PcKey.A; key <= PcKey.D9; key++)
        {
            map.MapModifier(PcKeyModifiers.Shift, new(0, 2), key);
            map.MapModifier(PcKeyModifiers.Control, new(0, 0), key);
        }
        for (PcKey key = PcKey.OemMinus; key <= PcKey.OemTilde; key++)
        {
            map.MapModifier(PcKeyModifiers.Shift, new(0, 2), key);
            map.MapModifier(PcKeyModifiers.Control, new(0, 0), key);
        }
        return map;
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

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

    private void PublishFrame()
    {
        ReadOnlySpan<uint> palette = Tms9918a.Palette;
        lock (_frameLock)
        {
            for (int i = 0; i < _indices.Length; i++)
            {
                _frame[i] = palette[_indices[i]];
            }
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

    public SordM5BusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_cartridge.Clone(),
        _frameCycle,
        _nextLine,
        _is32k,
        Cassette.Capture(),
        _tapePrinterStatus,
        Fd5?.CaptureState(),
        Si5?.Capture(),
        new(_ctcVectorBase, (bool[])_ctcIntEnable.Clone(), (bool[])_ctcCounterMode.Clone(),
            (int[])_ctcPrescaler.Clone(), (bool[])_ctcAwaitingConstant.Clone(), (byte[])_ctcTimeConstant.Clone(),
            (long[])_ctcCounter.Clone(), (bool[])_ctcRunning.Clone(), (bool[])_ctcIrqPending.Clone(),
            _serialClockPhase, _serialRisingEdge), TapeRecorder.Capture(), _cartridgeRam, _printerData, PrinterReady,
        _standalonePi5?.CaptureState(), GetSi5Rom(), Si5ExternalMemorySelect, _resetKeyStatus != 0);

    public void RestoreState(SordM5BusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_rom, 0);
        _cartridge = (byte[])snapshot.Cartridge.Clone();
        _cartridgeRam = snapshot.CartridgeRam || HasBasicCartridgeRam(_cartridge);
        _frameCycle = snapshot.FrameCycle;
        _nextLine = snapshot.NextLine;
        _tapePrinterStatus = snapshot.TapeControl;
        _resetKeyStatus = snapshot.ResetKeyPressed ? (byte)0x80 : (byte)0;
        _printerData = snapshot.PrinterData;
        // The legacy snapshot member stores the level of bit 1.
        PrinterReady = snapshot.PrinterBusy;
        TapeRecorder.Restore(snapshot.Recording ?? new(0, false, [], false));
        if (snapshot.Fd5 is not null)
            (Fd5 ?? throw new InvalidOperationException("FD-5 ROM is required to restore the drive.")).RestoreState(snapshot.Fd5);
        else DetachFd5();
        if (snapshot.StandalonePi5 is { } pi)
        {
            AttachPi5();
            _standalonePi5!.RestoreState(pi);
        }
        else _standalonePi5 = null;
        SetSi5Attached(snapshot.Si5 is not null, snapshot.Si5Rom, snapshot.Si5ExternalMemorySelect);
        if (snapshot.Si5 is { } serial) Si5!.Restore(serial);
        if (snapshot.Ctc is { } ctc)
        {
            _ctcVectorBase = ctc.Vector;
            ctc.InterruptEnabled.CopyTo(_ctcIntEnable, 0);
            ctc.CounterMode.CopyTo(_ctcCounterMode, 0);
            ctc.Prescaler.CopyTo(_ctcPrescaler, 0);
            ctc.AwaitingConstant.CopyTo(_ctcAwaitingConstant, 0);
            ctc.Constant.CopyTo(_ctcTimeConstant, 0);
            ctc.Counter.CopyTo(_ctcCounter, 0);
            ctc.Running.CopyTo(_ctcRunning, 0);
            ctc.Pending.CopyTo(_ctcIrqPending, 0);
            _serialClockPhase = ctc.SerialClockPhase;
            _serialRisingEdge = ctc.SerialRisingEdge;
            UpdateIrqLine();
        }
        if (snapshot.Tape is not null) Cassette.Restore(snapshot.Tape);
    }
}
