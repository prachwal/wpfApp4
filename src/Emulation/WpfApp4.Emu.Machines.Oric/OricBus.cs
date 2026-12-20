using System.Runtime.CompilerServices;
using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.MosTechnology;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Oric;

public sealed record OricBusSnapshot(
    byte[] Ram,
    byte[] Rom,
    byte[] MicrodiscEprom,
    bool MicrodiscEpromLoaded,
    bool Is48k,
    byte MicrodiscControl,
    bool MicrodiscIrqEnable,
    bool RomDisabled,
    bool EpromDisabled,
    bool LastBdir,
    bool LastBc1,
    long FrameCycle,
    int FrameCount,
    OricUlaState Ula,
    Via6522State Via,
    Ay38910StateSnapshot Psg,
    Wd1793Snapshot Fdc,
    int TapeEdgeIndex = 0,
    long TapeEdgeCyclesRemaining = 0,
    bool TapePlaying = false,
    Mos6551State? Serial = null,
    CassetteSignalState? Recording = null,
    byte[]? JasminRom = null,
    bool JasminOverlay = false,
    byte[]? JasminRam = null);

public sealed class OricBus : IBus, IDevice, IMachineFrameDisplay, IAudioStreamAvailability, IAudioStreamSource, IJoystickInput
{
    public const int ClockHz = 1_000_000; // 1.0 MHz MOS 6502
    public const int FrameRate = 50;      // 50 Hz PAL
    public const int CyclesPerFrame = ClockHz / FrameRate; // 20,000 cycles per frame
    public const int SystemRomSize = 16 * 1024;
    public const int MicrodiscEpromSize = 8 * 1024;
    public const int RamSizeAtmos = 48 * 1024;
    public const int RamSizeOric1 = 16 * 1024;
    private const int BackingRamSizeAtmos = 64 * 1024; // 48 KB base + 16 KB Microdisc overlay RAM

    private readonly byte[] _ram;
    private readonly byte[] _rom = new byte[SystemRomSize];
    private readonly byte[] _microdiscEprom = new byte[MicrodiscEpromSize];
    private byte[]? _jasminRom;
    private readonly byte[] _jasminRam = new byte[0x4000];
    private bool _jasminOverlay;
    private readonly uint[] _frame = new uint[OricUla.FrameSize];
    private readonly Lock _frameLock = new();
    private readonly PcmRing _pcmRing = new(Ay38910.SampleRateHz);

    private readonly JoystickButtons[] _joysticks = new JoystickButtons[2];
    private readonly bool[,] _keyMatrix = new bool[8, 8];

    private readonly Queue<(int Row, int Col, bool Shift)> _typeQueue = new();
    private (int Row, int Col, bool Shift)? _activeTypedKey;
    private int _typeHoldFrames;
    private int _typeReleaseFrames;

    // Tape playback state (0/1 pulse half-periods fed into VIA CB1 when PB6 motor is on)
    private readonly List<(bool Level, int Cycles)> _tapeEdges = [];
    private int _tapeEdgeIndex;
    private long _tapeEdgeCyclesRemaining;
    private bool _tapePlaying;
    public CassetteSignalRecorder TapeRecorder { get; } = new();
    private bool _printerStrobeLow;
    private int _printerAckPhase;
    public Action<byte>? PrinterByte { get; set; }
    public Mos6551? Serial { get; private set; }
    public void SetSerialAttached(bool attached)
    {
        Serial = attached ? new Mos6551(new SerialHostEndpoint(), ClockHz) : null;
        UpdateCpuInterrupts();
    }

    private readonly bool _is48k;
    private readonly bool _usingBuiltInRom;
    private bool _microdiscEpromLoaded;
    private IInterruptible? _cpu;

    private byte _microdiscControl;
    private bool _microdiscIrqEnable;
    private bool _romDisabled;
    private bool _epromDisabled = true;
    private bool _lastBdir;
    private bool _lastBc1;
    private bool _inViaWrite;

    private long _frameCycle;
    private int _frameCount;
    private long _frameVersion;

    public OricBus(byte[]? rom = null, byte[]? microdiscEprom = null, bool is48k = true)
    {
        _is48k = is48k;
        _ram = new byte[_is48k ? BackingRamSizeAtmos : RamSizeOric1];

        if (rom is not null && rom.Length > 0)
        {
            Array.Copy(rom, 0, _rom, 0, Math.Min(rom.Length, SystemRomSize));
            _usingBuiltInRom = false;
        }
        else
        {
            BuildStubRom(_rom);
            _usingBuiltInRom = true;
        }

        if (microdiscEprom is not null && microdiscEprom.Length > 0)
        {
            Array.Copy(microdiscEprom, 0, _microdiscEprom, 0, Math.Min(microdiscEprom.Length, MicrodiscEpromSize));
            _microdiscEpromLoaded = true;
        }

        Ula = new OricUla();
        Via = new Via6522();
        Psg = new Ay38910(ClockHz, AyVariant.Ay38910);
        Psg.AttachOutput(_pcmRing);
        Fdc = new Wd1793(cpuClockHz: ClockHz);

        Via.Ca2OutputChanged += _ => OnViaControlLineChanged();
        Via.Cb2OutputChanged += _ => OnViaControlLineChanged();
        Via.PortBOutputChanged += _ =>
        {
            bool low = (Via.PortBDirection & 0x10) != 0 && (Via.PortBOutput & 0x10) == 0;
            if (low && !_printerStrobeLow && PrinterByte is { } send)
            {
                send(Via.PortAOutput);
                Via.SetCa1(false);
                _printerAckPhase = 1;
            }
            _printerStrobeLow = low;
            UpdateViaInputs();
        };
        Psg.PortAOutput += _ => UpdateViaInputs();

        Reset();
    }

    public string Name => _is48k ? "Tangerine Oric Atmos Bus" : "Tangerine Oric-1 Bus";
    public OricUla Ula { get; }
    public Via6522 Via { get; }
    public Ay38910 Psg { get; }
    public Wd1793 Fdc { get; }

    public bool Is48k => _is48k;
    public int RamSize => _is48k ? RamSizeAtmos : RamSizeOric1;
    public bool RomDisabled => _romDisabled;
    public bool EpromDisabled => _epromDisabled;
    public byte MicrodiscControl => _microdiscControl;
    public bool JasminAttached => _jasminRom is not null;

    public void SetJasminRom(byte[]? rom)
    {
        if (rom is not null && rom.Length != 0x800)
            throw new ArgumentException("Jasmin ROM must contain 2048 bytes.", nameof(rom));
        _jasminRom = rom?.ToArray();
        _jasminOverlay = false;
        _romDisabled = false;
        Fdc.Reset();
        Fdc.MotorOn = JasminAttached;
        UpdateCpuInterrupts();
    }
    public bool HasTape => _tapeEdges.Count > 0;
    public bool IsTapePlaying => _tapePlaying;

    public (int Width, int Height) FrameSize => (OricUla.FrameWidth, OricUla.FrameHeight);
    public long FrameVersion { get { lock (_frameLock) return _frameVersion; } }
    public int Columns => OricUla.TextColumns;
    public int Rows => OricUla.TextRows;
    public ReadOnlySpan<byte> TextCells => _ram.AsSpan(_is48k ? OricUla.TextBaseAddress : (OricUla.TextBaseAddress & 0x3FFF), OricUla.TextColumns * OricUla.TextRows);
    public int SampleRate => Ay38910.SampleRateHz;
    public bool HasAudioStream => true;
    public int JoystickPorts => 2;

    public void AttachCpu(IInterruptible cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        _cpu = cpu;
    }

    public void LoadRom(ReadOnlySpan<byte> rom)
    {
        Array.Clear(_rom);
        rom[..Math.Min(rom.Length, SystemRomSize)].CopyTo(_rom);
    }

    public void LoadMicrodiscEprom(ReadOnlySpan<byte> eprom)
    {
        Array.Clear(_microdiscEprom);
        if (eprom.IsEmpty)
        {
            _microdiscEpromLoaded = false;
            return;
        }

        eprom[..Math.Min(eprom.Length, MicrodiscEpromSize)].CopyTo(_microdiscEprom);
        _microdiscEpromLoaded = true;
    }

    public void InsertDisk(int drive, IDiskImage image) => Fdc.Insert(drive, image);

    public void EjectDisk(int drive) => Fdc.Eject(drive);

    public bool LoadTape(ReadOnlySpan<byte> tapData)
    {
        if (tapData.Length >= 44 && tapData[..4].SequenceEqual("RIFF"u8))
            return LoadTapeWave(tapData);
        IReadOnlyList<OricTapBlock> blocks = OricTapLoader.Parse(tapData);
        if (blocks.Count == 0)
        {
            return false;
        }

        BuildTapeEdges(tapData);
        _tapeEdgeIndex = 0;
        _tapeEdgeCyclesRemaining = _tapeEdges.Count > 0 ? _tapeEdges[0].Cycles : 0;
        _tapePlaying = true;

        // When running the built-in diagnostic stub ROM, mirror the first block directly into RAM for inspection.
        if (_usingBuiltInRom)
        {
            OricTapBlock first = blocks[0];
            for (int i = 0; i < first.Payload.Length; i++)
            {
                ushort addr = (ushort)(first.StartAddress + i);
                if (addr < 0xC000 && (addr < 0x0300 || addr > 0x03FF))
                {
                    WriteRamByte(addr, first.Payload[i]);
                }
            }
        }

        return true;
    }

    private bool LoadTapeWave(ReadOnlySpan<byte> wave)
    {
        // The recorder exports mono, 16-bit PCM with a standard 44-byte header.
        if (!wave.Slice(8, 8).SequenceEqual("WAVEfmt "u8) ||
            BinaryPrimitives.ReadUInt16LittleEndian(wave[20..]) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(wave[22..]) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(wave[34..]) != 16 ||
            !wave.Slice(36, 4).SequenceEqual("data"u8)) return false;
        int rate = BinaryPrimitives.ReadInt32LittleEndian(wave[24..]);
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(wave[40..]);
        if (rate <= 0 || bytes <= 0 || bytes > wave.Length - 44 || (bytes & 1) != 0) return false;
        List<(bool Level, int Cycles)> edges = [];
        int start = 0;
        bool level = BinaryPrimitives.ReadInt16LittleEndian(wave[44..]) >= 0;
        int samples = bytes / 2;
        for (int i = 1; i < samples; i++)
        {
            bool next = BinaryPrimitives.ReadInt16LittleEndian(wave[(44 + i * 2)..]) >= 0;
            if (next == level) continue;
            int duration = (int)((long)i * ClockHz / rate - (long)start * ClockHz / rate);
            if (duration > 0) edges.Add((level, duration));
            start = i;
            level = next;
        }
        int last = (int)((long)samples * ClockHz / rate - (long)start * ClockHz / rate);
        if (last > 0) edges.Add((level, last));
        if (edges.Count == 0) return false;
        _tapeEdges.Clear();
        _tapeEdges.AddRange(edges);
        _tapeEdgeIndex = 0;
        _tapeEdgeCyclesRemaining = edges[0].Cycles;
        _tapePlaying = true;
        return true;
    }

    public bool TapeControl(string action)
    {
        if (string.Equals(action, "record", StringComparison.OrdinalIgnoreCase))
        {
            TapeRecorder.Start();
            _tapePlaying = false;
            return true;
        }
        if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase) && TapeRecorder.IsRecording)
        {
            TapeRecorder.Stop();
            return true;
        }
        if (TapeRecorder.IsRecording) return false;
        if (string.IsNullOrWhiteSpace(action) || _tapeEdges.Count == 0)
        {
            return false;
        }

        switch (action.Trim().ToUpperInvariant())
        {
            case "PLAY":
                _tapePlaying = true;
                return true;
            case "STOP":
                _tapePlaying = false;
                return true;
            case "REWIND":
                _tapeEdgeIndex = 0;
                _tapeEdgeCyclesRemaining = _tapeEdges[0].Cycles;
                return true;
            default:
                return false;
        }
    }

    public void Reset()
    {
        Array.Clear(_ram);
        Array.Clear(_jasminRam);
        Ula.Reset();
        Via.Reset();
        Psg.Reset();
        Fdc.Reset();
        Fdc.MotorOn = JasminAttached;
        Serial?.Reset();

        _microdiscControl = 0;
        _microdiscIrqEnable = false;
        _romDisabled = false;
        _jasminOverlay = false;
        _epromDisabled = true;
        _lastBdir = false;
        _lastBc1 = false;
        _inViaWrite = false;
        _frameCycle = 0;
        _frameCount = 0;

        _typeQueue.Clear();
        _activeTypedKey = null;
        _typeHoldFrames = 0;
        _typeReleaseFrames = 0;

        UpdateViaInputs();
        UpdateCpuInterrupts();
        RenderAndPublishFrame();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(uint address) => Read((ushort)(address & 0xFFFF));

    public byte Read(ushort address)
    {
        if (address >= 0xC000)
        {
            if (_jasminRom is { } jasmin)
            {
                if (!_jasminOverlay && !_romDisabled) return _rom[address - 0xC000];
                if (!_jasminOverlay && address >= 0xF800) return jasmin[address - 0xF800];
                return _is48k ? _ram[address] : _jasminRam[address - 0xC000];
            }
            if (_romDisabled)
            {
                if (_microdiscEpromLoaded && !_epromDisabled && address >= 0xE000)
                {
                    return _microdiscEprom[address - 0xE000];
                }

                return _is48k ? _ram[address] : (byte)0xFF;
            }

            return _rom[address - 0xC000];
        }

        if ((address & 0xFF00) == 0x0300)
        {
            return ReadIo(address);
        }

        return ReadRamByte(address);
    }

    public byte Peek(ushort address)
    {
        if (address >= 0xC000)
        {
            if (JasminAttached) return Read(address);
            if (_romDisabled)
            {
                if (_microdiscEpromLoaded && !_epromDisabled && address >= 0xE000)
                {
                    return _microdiscEprom[address - 0xE000];
                }

                return _is48k ? _ram[address] : (byte)0xFF;
            }

            return _rom[address - 0xC000];
        }

        if ((address & 0xFF00) == 0x0300)
        {
            if (JasminAttached && address is >= 0x03F4 and <= 0x03FF)
                return address switch
                {
                    >= 0x03F4 and <= 0x03F7 => Fdc.Peek((ushort)(address & 3)),
                    0x03F8 => (byte)Fdc.SelectedSide,
                    0x03FA => (byte)(_jasminOverlay ? 1 : 0),
                    0x03FB => (byte)(_romDisabled ? 1 : 0),
                    _ => 0
                };
            if (Serial is { } serial && address is >= 0x031C and <= 0x031F) return serial.Peek((uint)(address - 0x031C));
            if (!JasminAttached && address >= 0x0310 && address <= 0x031F)
            {
                return address switch
                {
                    0x0314 => (byte)(Fdc.InterruptRequest ? 0x7F : 0xFF),
                    0x0318 => (byte)(Fdc.Drq ? 0x7F : 0xFF),
                    _ => 0xFF
                };
            }

            return Via.Peek((uint)(address & 0x0F));
        }

        return ReadRamByte(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(uint address, byte value) => Write((ushort)(address & 0xFFFF), value);

    public void Write(ushort address, byte value)
    {
        if (address >= 0xC000)
        {
            if (JasminAttached)
            {
                if (!_jasminOverlay && (!_romDisabled || address >= 0xF800)) return;
                if (_is48k) _ram[address] = value;
                else _jasminRam[address - 0xC000] = value;
                return;
            }
            // Writes to 0xC000-0xFFFF write through to overlay RAM on 48 KB models
            if (_is48k)
            {
                _ram[address] = value;
            }
            return;
        }

        if ((address & 0xFF00) == 0x0300)
        {
            WriteIo(address, value);
            return;
        }

        WriteRamByte(address, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadRamByte(ushort address) => _is48k ? _ram[address] : _ram[address & 0x3FFF];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteRamByte(ushort address, byte value)
    {
        if (_is48k)
        {
            _ram[address] = value;
        }
        else
        {
            _ram[address & 0x3FFF] = value;
        }
    }

    private byte ReadIo(ushort address)
    {
        if (JasminAttached && address is >= 0x03F4 and <= 0x03FF)
        {
            byte result = address switch
            {
                >= 0x03F4 and <= 0x03F7 => Fdc.In((ushort)(address & 3)),
                0x03F8 => (byte)Fdc.SelectedSide,
                0x03FA => (byte)(_jasminOverlay ? 1 : 0),
                0x03FB => (byte)(_romDisabled ? 1 : 0),
                _ => 0
            };
            UpdateCpuInterrupts();
            return result;
        }
        if (Serial is { } serial && address is >= 0x031C and <= 0x031F)
        {
            byte serialValue = serial.Read((uint)(address - 0x031C));
            UpdateCpuInterrupts();
            return serialValue;
        }
        if (!JasminAttached && address >= 0x0310 && address <= 0x031F)
        {
            return ReadMicrodisc(address);
        }

        byte value = Via.Read((uint)(address & 0x0F));
        UpdateCpuInterrupts();
        return value;
    }

    private void WriteIo(ushort address, byte value)
    {
        if (JasminAttached && address is >= 0x03F4 and <= 0x03FF)
        {
            switch (address)
            {
                case <= 0x03F7: Fdc.Out((ushort)(address & 3), value); break;
                case 0x03F8: Fdc.SelectedSide = value & 1; break;
                case 0x03F9: Fdc.Reset(); Fdc.MotorOn = true; break;
                case 0x03FA: _jasminOverlay = (value & 1) != 0; break;
                case 0x03FB: _romDisabled = (value & 1) != 0; break;
                case >= 0x03FC: Fdc.SelectedDrive = address & 3; break;
            }
            UpdateCpuInterrupts();
            return;
        }
        if (Serial is { } serial && address is >= 0x031C and <= 0x031F)
        {
            serial.Write((uint)(address - 0x031C), value);
            UpdateCpuInterrupts();
            return;
        }
        if (!JasminAttached && address >= 0x0310 && address <= 0x031F)
        {
            WriteMicrodisc(address, value);
            return;
        }

        uint reg = (uint)(address & 0x0F);
        bool portAChanged = reg is 1 or 3 or 15;
        _inViaWrite = true;
        Via.Write(reg, value);
        _inViaWrite = false;

        EvaluateAyControl(portAChanged);
        UpdateViaInputs();
        UpdateCpuInterrupts();
    }

    private byte ReadMicrodisc(ushort address)
    {
        switch (address & 0x0F)
        {
            case <= 0x03:
            {
                byte value = Fdc.In((ushort)(address & 0x03));
                UpdateCpuInterrupts();
                return value;
            }
            case 0x04:
                return (byte)(Fdc.InterruptRequest ? 0x7F : 0xFF);
            case 0x08:
                return (byte)(Fdc.Drq ? 0x7F : 0xFF);
            default:
                return 0xFF;
        }
    }

    private void WriteMicrodisc(ushort address, byte value)
    {
        switch (address & 0x0F)
        {
            case <= 0x03:
                Fdc.Out((ushort)(address & 0x03), value);
                UpdateCpuInterrupts();
                break;
            case 0x04:
                _microdiscControl = value;
                _microdiscIrqEnable = (value & 0x01) != 0;
                _romDisabled = (value & 0x02) == 0;
                _epromDisabled = (value & 0x80) != 0;
                Fdc.SelectedSide = (value & 0x10) != 0 ? 1 : 0;
                Fdc.SelectedDrive = (value >> 5) & 0x03;
                UpdateCpuInterrupts();
                break;
        }
    }

    private void OnViaControlLineChanged()
    {
        if (!_inViaWrite)
        {
            EvaluateAyControl(portAChanged: false);
            UpdateViaInputs();
        }
    }

    private void EvaluateAyControl(bool portAChanged)
    {
        bool bc1 = Via.Ca2;
        bool bdir = Via.Cb2;
        bool controlChanged = bdir != _lastBdir || bc1 != _lastBc1;
        if (!controlChanged && !portAChanged)
        {
            return;
        }

        _lastBdir = bdir;
        _lastBc1 = bc1;

        if (bdir && bc1)
        {
            _psgLatchOrWrite(latch: true);
        }
        else if (bdir && !bc1)
        {
            _psgLatchOrWrite(latch: false);
        }
        else if (!bdir && bc1)
        {
            Via.PortAInput = Psg.In(0);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void _psgLatchOrWrite(bool latch)
    {
        if (latch)
        {
            Psg.Out(0, Via.PortAOutput);
        }
        else
        {
            Psg.Out(1, Via.PortAOutput);
        }
    }

    private void UpdateViaInputs()
    {
        int row = Via.PortBOutput & 0x07;
        byte ayPortA = (Psg.ReadRegister(7) & 0x40) != 0 ? Psg.ReadRegister(14) : (byte)0xFF;
        int activeCols = (~ayPortA) & 0xFF;

        bool pressed = false;
        if (activeCols != 0)
        {
            for (int col = 0; col < 8; col++)
            {
                if ((activeCols & (1 << col)) != 0 && (_keyMatrix[row, col] || IsJoystickMatrixPressed(row, col)))
                {
                    pressed = true;
                    break;
                }
            }
        }

        // PB3 = key pressed sense (active high)
        Via.PortBInput = (byte)(0xF7 | (pressed ? 0x08 : 0x00));

        if (!Via.Cb2 && Via.Ca2)
        {
            Via.PortAInput = Psg.In(0);
        }
        else if ((Via.PortBDirection & 0x10) != 0 && (Via.PortBOutput & 0x10) == 0)
        {
            // IJK joystick adapter active on Centronics port when PB4 strobe is low
            Via.PortAInput = ReadIjkPortA();
        }
        else
        {
            Via.PortAInput = 0xFF;
        }
    }

    private byte ReadIjkPortA()
    {
        byte paOut = Via.PortAOutput;
        JoystickButtons buttons = JoystickButtons.None;
        if ((paOut & 0x80) == 0)
        {
            buttons |= _joysticks[0];
        }
        if ((paOut & 0x40) == 0)
        {
            buttons |= _joysticks[1];
        }

        // Active low: bit 0=Right, bit 1=Left, bit 2=Fire, bit 3=Down, bit 4=Up, bit 5=0 (IJK present)
        byte result = 0xDF;
        if ((buttons & JoystickButtons.Right) != 0) result &= unchecked((byte)~0x01);
        if ((buttons & JoystickButtons.Left) != 0) result &= unchecked((byte)~0x02);
        if ((buttons & JoystickButtons.Fire) != 0) result &= unchecked((byte)~0x04);
        if ((buttons & JoystickButtons.Down) != 0) result &= unchecked((byte)~0x08);
        if ((buttons & JoystickButtons.Up) != 0) result &= unchecked((byte)~0x10);
        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsJoystickMatrixPressed(int row, int col)
    {
        JoystickButtons p1 = _joysticks[0];
        if (p1 == JoystickButtons.None)
        {
            return false;
        }

        return (row, col) switch
        {
            (4, 0) => (p1 & JoystickButtons.Fire) != 0,  // Space
            (4, 5) => (p1 & JoystickButtons.Left) != 0,  // Left Arrow
            (4, 6) => (p1 & JoystickButtons.Up) != 0,    // Up Arrow
            (4, 3) => (p1 & JoystickButtons.Down) != 0,  // Down Arrow
            (4, 7) => (p1 & JoystickButtons.Right) != 0, // Right Arrow
            _ => false
        };
    }

    private void UpdateCpuInterrupts()
    {
        _cpu?.SetIrq(Via.Irq || (JasminAttached ? Fdc.Drq : _microdiscIrqEnable && Fdc.InterruptRequest) || Serial?.Irq == true);
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        if (TapeRecorder.IsRecording)
            TapeRecorder.Advance(cycles, (Via.PortBOutput & 0x80) != 0, (Via.PortBOutput & 0x40) != 0);
        Psg.Advance(cycles);
        Via.Advance(cycles);
        Fdc.Advance(cycles);
        Serial?.Advance(cycles);
        if (_printerAckPhase == 1)
        {
            Via.SetCa1(true);
            _printerAckPhase = 2;
        }
        else if (_printerAckPhase == 2)
        {
            Via.SetCa1(false);
            _printerAckPhase = 0;
        }

        // PB6 = tape motor relay
        if (_tapePlaying && (Via.PortBOutput & 0x40) != 0 && _tapeEdgeIndex < _tapeEdges.Count)
        {
            AdvanceTape(cycles);
        }

        UpdateCpuInterrupts();

        _frameCycle += cycles;
        while (_frameCycle >= CyclesPerFrame)
        {
            _frameCycle -= CyclesPerFrame;
            _frameCount++;
            StepTypeQueue();
            RenderAndPublishFrame();
        }
    }

    private void AdvanceTape(long cycles)
    {
        long remaining = cycles;
        while (remaining > 0 && _tapeEdgeIndex < _tapeEdges.Count)
        {
            if (remaining < _tapeEdgeCyclesRemaining)
            {
                _tapeEdgeCyclesRemaining -= remaining;
                break;
            }

            remaining -= _tapeEdgeCyclesRemaining;
            (bool level, _) = _tapeEdges[_tapeEdgeIndex];
            Via.SetCb1(level);
            _tapeEdgeIndex++;
            if (_tapeEdgeIndex < _tapeEdges.Count)
            {
                _tapeEdgeCyclesRemaining = _tapeEdges[_tapeEdgeIndex].Cycles;
            }
            else
            {
                _tapePlaying = false;
            }
        }
    }

    private void BuildTapeEdges(ReadOnlySpan<byte> tapData)
    {
        _tapeEdges.Clear();
        const int halfOne = 208;
        const int halfZero = 416;
        int previousHalf = halfOne;

        // Lead-in pilot tone
        for (int i = 0; i < 256; i++)
        {
            _tapeEdges.Add((true, halfOne));
            _tapeEdges.Add((false, halfOne));
        }

        int headerEnd = -1;
        for (int i = 1; i + 9 < tapData.Length; i++)
        {
            if (tapData[i - 1] == 0x16 && tapData[i] == 0x24)
            {
                int nameEnd = tapData[(i + 10)..].IndexOf((byte)0);
                if (nameEnd >= 0) headerEnd = i + 10 + nameEnd;
                break;
            }
        }

        for (int index = 0; index < tapData.Length; index++)
        {
            byte b = tapData[index];
            if (index == headerEnd + 1 && headerEnd >= 0)
            {
                for (int pulse = 0; pulse < 3; pulse++) AddPulse(halfOne);
            }
            AddPulse(halfOne);  // Byte marker
            AddPulse(halfZero); // Synchronization pulse
            bool oddParity = true;
            for (int bit = 0; bit < 8; bit++)
            {
                bool one = ((b >> bit) & 1) != 0;
                AddPulse(one ? halfOne : halfZero);
                oddParity ^= one;
            }
            AddPulse(oddParity ? halfOne : halfZero);
            for (int s = 0; s < 3; s++)
            {
                AddPulse(halfOne);
            }
        }

        void AddPulse(int halfPeriod)
        {
            _tapeEdges.Add((true, previousHalf));
            _tapeEdges.Add((false, halfPeriod));
            previousHalf = halfPeriod;
        }
    }

    private void RenderAndPublishFrame()
    {
        bool flashPhase = (_frameCount & 16) != 0;
        lock (_frameLock)
        {
            Ula.RenderFrame(_ram, _frame, flashPhase);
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

    public int ReadSamples(Span<short> destination) => _pcmRing.Read(destination);

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ValidatePort(port);
        _joysticks[port - 1] = buttons;
        UpdateViaInputs();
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
            UpdateViaInputs();
        }
    }

    public bool TypeText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (char ch in text)
        {
            if (TryMapChar(ch, out int row, out int col, out bool shift))
            {
                _typeQueue.Enqueue((row, col, shift));
            }
        }

        return _typeQueue.Count > 0;
    }

    public string ReadScreenText()
    {
        StringBuilder sb = new(OricUla.TextRows * (OricUla.TextColumns + 1));
        Span<char> line = stackalloc char[OricUla.TextColumns];

        for (int row = 0; row < OricUla.TextRows; row++)
        {
            int lastNonSpace = -1;
            for (int col = 0; col < OricUla.TextColumns; col++)
            {
                byte raw = (byte)(ReadRamByte((ushort)(OricUla.TextBaseAddress + row * OricUla.TextColumns + col)) & 0x7F);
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

            if (row < OricUla.TextRows - 1)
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
                _keyMatrix[4, 4] = false;
            }

            _activeTypedKey = null;
            _typeReleaseFrames = 2;
            UpdateViaInputs();
            return;
        }

        if (_typeReleaseFrames > 0)
        {
            _typeReleaseFrames--;
            return;
        }

        if (_typeQueue.TryDequeue(out var next))
        {
            _activeTypedKey = next;
            _typeHoldFrames = 2;
            if (next.Shift)
            {
                _keyMatrix[4, 4] = true;
            }

            _keyMatrix[next.Row, next.Col] = true;
            UpdateViaInputs();
        }
    }

    private static void ValidatePort(int port)
    {
        if (port is < 1 or > 2)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be 1 or 2.");
        }
    }

    private static void BuildStubRom(byte[] rom)
    {
        Array.Fill(rom, (byte)0xEA); // NOP

        // Reset entry at 0xF000 (offset 0x3000): CLI; idle loop JMP 0xF001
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
    }

    private static bool TryMapKeyName(string keyName, out int row, out int col)
    {
        switch (keyName.ToUpperInvariant())
        {
            // Row 0: 7, N, 5, V, FUNCT, 1, X, 3
            case "D7" or "7": row = 0; col = 0; return true;
            case "N": row = 0; col = 1; return true;
            case "D5" or "5": row = 0; col = 2; return true;
            case "V": row = 0; col = 3; return true;
            case "LEFTALT" or "RIGHTALT" or "F1" or "FUNCT": row = 0; col = 4; return true;
            case "D1" or "1": row = 0; col = 5; return true;
            case "X": row = 0; col = 6; return true;
            case "D3" or "3": row = 0; col = 7; return true;

            // Row 1: J, T, R, F, -, ESC, Q, D
            case "J": row = 1; col = 0; return true;
            case "T": row = 1; col = 1; return true;
            case "R": row = 1; col = 2; return true;
            case "F": row = 1; col = 3; return true;
            case "ESCAPE": row = 1; col = 5; return true;
            case "Q": row = 1; col = 6; return true;
            case "D": row = 1; col = 7; return true;

            // Row 2: M, 6, B, 4, CTRL, Z, 2, C
            case "M": row = 2; col = 0; return true;
            case "D6" or "6": row = 2; col = 1; return true;
            case "B": row = 2; col = 2; return true;
            case "D4" or "4": row = 2; col = 3; return true;
            case "LEFTCTRL" or "RIGHTCTRL" or "CTRL": row = 2; col = 4; return true;
            case "Z": row = 2; col = 5; return true;
            case "D2" or "2": row = 2; col = 6; return true;
            case "C": row = 2; col = 7; return true;

            // Row 3: K, 9, ;, -, -, -, \, '
            case "K": row = 3; col = 0; return true;
            case "D9" or "9": row = 3; col = 1; return true;
            case "OEMSEMICOLON" or ";": row = 3; col = 2; return true;
            case "OEMMINUS" or "-": row = 3; col = 3; return true;
            case "OEMPIPE" or "OEMBACKSLASH" or "\\": row = 3; col = 6; return true;
            case "OEMQUOTES" or "'": row = 3; col = 7; return true;

            // Row 4: SPACE, comma, period, down, shift, left, up, right
            case "SPACE": row = 4; col = 0; return true;
            case "OEMCOMMA" or ",": row = 4; col = 1; return true;
            case "OEMPERIOD" or ".": row = 4; col = 2; return true;
            case "DOWN": row = 4; col = 3; return true;
            case "LEFTSHIFT" or "SHIFT": row = 4; col = 4; return true;
            case "LEFT": row = 4; col = 5; return true;
            case "UP": row = 4; col = 6; return true;
            case "RIGHT": row = 4; col = 7; return true;

            // Row 5: U, I, O, P, -, DEL, ], [
            case "U": row = 5; col = 0; return true;
            case "I": row = 5; col = 1; return true;
            case "O": row = 5; col = 2; return true;
            case "P": row = 5; col = 3; return true;
            case "BACK" or "DELETE": row = 5; col = 5; return true;
            case "OEMCLOSEBRACKETS" or "]": row = 5; col = 6; return true;
            case "OEMOPENBRACKETS" or "[": row = 5; col = 7; return true;

            // Row 6: Y, H, G, E, -, A, S, W
            case "Y": row = 6; col = 0; return true;
            case "H": row = 6; col = 1; return true;
            case "G": row = 6; col = 2; return true;
            case "E": row = 6; col = 3; return true;
            case "A": row = 6; col = 5; return true;
            case "S": row = 6; col = 6; return true;
            case "W": row = 6; col = 7; return true;

            // Row 7: 8, L, 0, /, RSHIFT, RETURN, CAPS, =
            case "D8" or "8": row = 7; col = 0; return true;
            case "L": row = 7; col = 1; return true;
            case "D0" or "0": row = 7; col = 2; return true;
            case "OEMQUESTION" or "/": row = 7; col = 3; return true;
            case "RIGHTSHIFT": row = 7; col = 4; return true;
            case "RETURN" or "ENTER": row = 7; col = 5; return true;
            case "OEMPLUS" or "=": row = 7; col = 7; return true;

            default: row = 0; col = 0; return false;
        }
    }

    private static bool TryMapChar(char ch, out int row, out int col, out bool shift)
    {
        shift = false;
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

        switch (ch)
        {
            case ' ': return TryMapKeyName("SPACE", out row, out col);
            case '\r' or '\n': return TryMapKeyName("RETURN", out row, out col);
            case '-': return TryMapKeyName("-", out row, out col);
            case '=': return TryMapKeyName("=", out row, out col);
            case ';': return TryMapKeyName(";", out row, out col);
            case '\'': return TryMapKeyName("'", out row, out col);
            case ',': return TryMapKeyName(",", out row, out col);
            case '.': return TryMapKeyName(".", out row, out col);
            case '/': return TryMapKeyName("/", out row, out col);
            case '[': return TryMapKeyName("[", out row, out col);
            case ']': return TryMapKeyName("]", out row, out col);
            case '\\': return TryMapKeyName("\\", out row, out col);
            case '!': shift = true; return TryMapKeyName("1", out row, out col);
            case '@': shift = true; return TryMapKeyName("2", out row, out col);
            case '#': shift = true; return TryMapKeyName("3", out row, out col);
            case '$': shift = true; return TryMapKeyName("4", out row, out col);
            case '%': shift = true; return TryMapKeyName("5", out row, out col);
            case '^': shift = true; return TryMapKeyName("6", out row, out col);
            case '&': shift = true; return TryMapKeyName("7", out row, out col);
            case '*': shift = true; return TryMapKeyName("8", out row, out col);
            case '(': shift = true; return TryMapKeyName("9", out row, out col);
            case ')': shift = true; return TryMapKeyName("0", out row, out col);
            case '"': shift = true; return TryMapKeyName("'", out row, out col);
            case ':': shift = true; return TryMapKeyName(";", out row, out col);
            case '+': shift = true; return TryMapKeyName("=", out row, out col);
            case '<': shift = true; return TryMapKeyName(",", out row, out col);
            case '>': shift = true; return TryMapKeyName(".", out row, out col);
            case '?': shift = true; return TryMapKeyName("/", out row, out col);
            default: row = 0; col = 0; return false;
        }
    }

    public OricBusSnapshot CaptureState() => new(
        (byte[])_ram.Clone(),
        (byte[])_rom.Clone(),
        (byte[])_microdiscEprom.Clone(),
        _microdiscEpromLoaded,
        _is48k,
        _microdiscControl,
        _microdiscIrqEnable,
        _romDisabled,
        _epromDisabled,
        _lastBdir,
        _lastBc1,
        _frameCycle,
        _frameCount,
        Ula.Capture(),
        Via.CaptureState(),
        Psg.CaptureState(),
        Fdc.CaptureState(),
        _tapeEdgeIndex,
        _tapeEdgeCyclesRemaining,
        _tapePlaying,
        Serial?.CaptureState(),
        TapeRecorder.Capture(), _jasminRom?.ToArray(), _jasminOverlay,
        JasminAttached && !_is48k ? (byte[])_jasminRam.Clone() : null);

    public void RestoreState(OricBusSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram.Length != _ram.Length
            || snapshot.Rom.Length != _rom.Length
            || snapshot.MicrodiscEprom.Length != _microdiscEprom.Length)
        {
            throw new ArgumentException("Invalid Oric bus snapshot.", nameof(snapshot));
        }

        snapshot.Ram.CopyTo(_ram, 0);
        snapshot.Rom.CopyTo(_rom, 0);
        snapshot.MicrodiscEprom.CopyTo(_microdiscEprom, 0);
        SetJasminRom(snapshot.JasminRom);
        _jasminOverlay = snapshot.JasminOverlay;
        if (snapshot.JasminRam is { Length: 0x4000 } jasminRam) jasminRam.CopyTo(_jasminRam, 0);

        _microdiscEpromLoaded = snapshot.MicrodiscEpromLoaded;
        _microdiscControl = snapshot.MicrodiscControl;
        _microdiscIrqEnable = snapshot.MicrodiscIrqEnable;
        _romDisabled = snapshot.RomDisabled;
        _epromDisabled = snapshot.EpromDisabled;
        _lastBdir = snapshot.LastBdir;
        _lastBc1 = snapshot.LastBc1;
        _frameCycle = snapshot.FrameCycle;
        _frameCount = snapshot.FrameCount;

        Ula.Restore(snapshot.Ula);
        Via.RestoreState(snapshot.Via);
        Psg.RestoreState(snapshot.Psg);
        Fdc.RestoreState(snapshot.Fdc);
        if (snapshot.Serial is not null)
        {
            if (Serial is null) SetSerialAttached(true);
            Serial!.RestoreState(snapshot.Serial);
        }
        else SetSerialAttached(false);
        _tapeEdgeIndex = Math.Clamp(snapshot.TapeEdgeIndex, 0, _tapeEdges.Count);
        _tapeEdgeCyclesRemaining = snapshot.TapeEdgeCyclesRemaining;
        _tapePlaying = snapshot.TapePlaying && _tapeEdgeIndex < _tapeEdges.Count;
        if (snapshot.Recording is not null) TapeRecorder.Restore(snapshot.Recording);
        else TapeRecorder.Stop();

        UpdateViaInputs();
        UpdateCpuInterrupts();
        RenderAndPublishFrame();
    }
}
