using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>Serializable snapshot of ZX Spectrum bus state (memory, ULA, AY, and timing accumulators).</summary>
public sealed record ZxBusStateSnapshot(
    string ModelId,
    ZxMemoryStateSnapshot Memory,
    ZxUlaStateSnapshot Ula,
    Ay38910StateSnapshot? Ay,
    long AyRemainder,
    long SampleAccumulator);

/// <summary>
/// ZX Spectrum system bus: 16-bit memory map, ULA ($FE), 128K/$7FFD and +3/$1FFD paging,
/// AY-3-8910 ($FFFD/$BFFD), +3 uPD765 FDC ($2FFD/$3FFD), Kempston joystick ($1F), tape EAR, 44.1 kHz mixed audio, and thread-safe BGRA32 frames.
/// </summary>
public sealed class ZxBus : IBus, IPortBus, IDevice, IMachineFrameDisplay, IAudioStreamSource, IJoystickInput
{
    public const int SampleRateHz = 44_100;
    private const int TextColumns = 32;
    private const int TextRows = 24;

    private static readonly byte[] BlankTextCells = CreateBlankTextCells();

    private readonly PcmRing _pcm = new(SampleRateHz);
    private readonly Lock _frameLock = new();
    private uint[] _frontFrame = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
    private uint[] _backFrame = new uint[ZxUla.FrameWidth * ZxUla.FrameHeight];
    private IInterruptible? _cpu;
    private readonly Ay38910? _builtInAy;
    private Ay38910? _melodikAy;
    private ZxInterface1? _interface1;
    private ZxBetaDisk? _betaDisk;
    private ZxSpectranet? _spectranet;
    private ZxPrinter? _zxPrinter;
    private long _frameVersion;
    private long _ayRemainder;
    private long _sampleAccumulator;
    private double _beeperTargetSum;
    private long _sampleCyclesAccumulated;
    private float _beeperLp;
    private float _beeperDc;
    private short _lastSample;
    private JoystickButtons _joystick1;
    private byte _kempstonByte;
    private JoystickButtons _joystick2;
    private byte _timexStick1;
    private byte _timexStick2;
    private bool _kempstonPlugged = true;

    public ZxBus(ZxSpectrumModel model, ZxMemory memory, ZxUla ula, ZxKeyboard keyboard, ZxTapeDeck tape)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Memory = memory ?? throw new ArgumentNullException(nameof(memory));
        Ula = ula ?? throw new ArgumentNullException(nameof(ula));
        Keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        Tape = tape ?? throw new ArgumentNullException(nameof(tape));
        _builtInAy = model.HasAy ? new Ay38910(model.ClockHz / 2) : null;
        Fdc = model.HasPlus3Disk ? new Fdc765(driveCount: 2, cpuClockHz: model.ClockHz, transferMode: FdcTransferMode.Pio) : null;
    }

    public string Name => $"{Model.DisplayName} bus";

    public ZxSpectrumModel Model { get; }

    public ZxMemory Memory { get; }

    public ZxUla Ula { get; }

    public ZxKeyboard Keyboard { get; }

    public ZxTapeDeck Tape { get; }

    /// <summary>
    /// ZX Interface 1 on the edge connector, or null. It watches opcode fetches to page its ROM.
    /// Reset the machine after changing this.
    /// </summary>
    public ZxInterface1? Interface1
    {
        get => _interface1;
        set
        {
            if (ReferenceEquals(_interface1, value))
            {
                return;
            }

            _interface1?.Connect(null);
            _interface1 = value;
            _interface1?.Connect(Memory);
            ConnectOpcodeFetchObserver();
        }
    }

    /// <summary>The Pentagon's built-in Beta 128, or null. It pages the TR-DOS ROM on opcode fetches.</summary>
    public ZxBetaDisk? BetaDisk
    {
        get => _betaDisk;
        set
        {
            if (ReferenceEquals(_betaDisk, value))
            {
                return;
            }

            _betaDisk?.Connect(null);
            _betaDisk = value;
            _betaDisk?.Connect(Memory);
            ConnectOpcodeFetchObserver();
        }
    }

    /// <summary>
    /// The Spectranet on the edge connector, or null. It pages its memory on opcode fetches, as Interface 1 does,
    /// so the two are not fitted together. Reset the machine after changing this.
    /// </summary>
    public ZxSpectranet? Spectranet
    {
        get => _spectranet;
        set
        {
            if (ReferenceEquals(_spectranet, value))
            {
                return;
            }

            if (_spectranet is not null)
            {
                _spectranet.Connect(null);
                _spectranet.RaiseNmi = null;
            }

            _spectranet = value;
            if (_spectranet is not null)
            {
                _spectranet.RaiseNmi = () => _cpu?.RaiseNmi();
                _spectranet.Connect(Memory);
            }

            ConnectOpcodeFetchObserver();
        }
    }

    /// <summary>The optional ZX Printer on the expansion port.</summary>
    public ZxPrinter? ZxPrinter
    {
        get => _zxPrinter;
        set
        {
            if (ReferenceEquals(_zxPrinter, value)) return;
            _zxPrinter?.Reset();
            _zxPrinter = value;
        }
    }

    /// <summary>Puts back the machine's own ROM, for example after a snapshot replaced the program.</summary>
    public void ResetPeripheralPaging()
    {
        _interface1?.Reset();
        _betaDisk?.Unpage();
        _spectranet?.Unpage();
    }

    // Only one watches at a time: the session fits either the Spectranet or Interface 1, and neither on the Pentagon.
    private void ConnectOpcodeFetchObserver()
    {
        if (_cpu is CpuZ80 z80)
        {
            z80.OpcodeFetchObserver = (IZ80OpcodeFetchObserver?)_spectranet ?? (IZ80OpcodeFetchObserver?)_interface1 ?? _betaDisk;
        }
    }

    /// <summary>The sound chip on the bus: built into 128K models, or the one on an attached Melodik.</summary>
    public Ay38910? Ay => _builtInAy ?? _melodikAy;

    /// <summary>Melodik is for machines that have no AY of their own (16K and 48K, as in Fuse).</summary>
    public bool SupportsMelodik => !Model.HasAy;

    /// <summary>
    /// Didaktik Melodik: an AY-3-8912 at 1.75 MHz (half the 48K CPU clock), "wired as in the 128K"
    /// (cs.wikipedia.org/wiki/Melodik): $FFFD selects a register, $BFFD writes data. The sources do not
    /// give its address decoding or say whether registers read back, so the 128K behaviour is used.
    /// Its jack is ACB stereo; the emulator output is mono. Reset the machine after changing this.
    /// </summary>
    public bool IsMelodikAttached
    {
        get => _melodikAy is not null;
        set
        {
            if (SupportsMelodik && value != IsMelodikAttached)
            {
                _melodikAy = value ? new Ay38910(Model.ClockHz / 2) : null;
            }
        }
    }

    public Fdc765? Fdc { get; }

    /// <summary>
    /// Whether the Kempston joystick interface is plugged into the edge connector. Without it nothing
    /// drives port 31. Real hardware is plugged only with the power off, so reset after changing this.
    /// </summary>
    public bool IsKempstonAttached
    {
        get => Model.HasBuiltInKempston || (Model.SupportsKempstonInterface && _kempstonPlugged);
        set => _kempstonPlugged = value;
    }

    public void AttachCpu(IInterruptible cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(uint address) => Memory.Read((ushort)address);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(uint address, byte value) => Memory.Write((ushort)address, value);

    public byte In(ushort port)
    {
        byte printerValue = 0xFF;
        bool printerResponds = _zxPrinter?.TryRead(port, out printerValue) ?? false;
        byte CombinePrinter(byte value) => printerResponds ? (byte)(value & printerValue) : value;

        if (_spectranet is not null && _spectranet.TryRead(port, out byte cardValue))
        {
            return CombinePrinter(cardValue);
        }

        // While TR-DOS is paged the disk controller owns port $1F, which it shares with Kempston.
        if (_betaDisk is not null && _betaDisk.TryRead(port, out byte diskValue))
        {
            return CombinePrinter(diskValue);
        }

        // Kempston: only A5 is decoded (software uses IN 31; Fuse calls this "loose" decoding).
        // It takes priority when the same address also selects the ULA keyboard.
        if (IsKempstonAttached && (port & 0x20) == 0)
        {
            return CombinePrinter(_kempstonByte);
        }

        if (_interface1 is not null && _interface1.TryRead(port, out byte interfaceValue))
        {
            return CombinePrinter(interfaceValue);
        }

        if (Model.IsTimex)
        {
            return CombinePrinter(ReadTimexPort(port));
        }

        if (Fdc is not null)
        {
            if ((port & 0xF002) == 0x2000)
            {
                return CombinePrinter(Fdc.ReadStatus());
            }

            if ((port & 0xF002) == 0x3000)
            {
                return CombinePrinter(Fdc.ReadData());
            }
        }

        if (Ay is not null && (port & 0xC002) == 0xC000)
        {
            return CombinePrinter(Ay.ReadRegister(Ay.SelectedRegister));
        }

        if ((port & 1) == 0)
        {
            return CombinePrinter(Ula.ReadPort(port));
        }

        return CombinePrinter(0xFF);
    }

    public void Out(ushort port, byte value)
    {
        _zxPrinter?.TryWrite(port, value);

        if (_spectranet is not null)
        {
            if (_spectranet.TryWrite(port, value))
            {
                return;
            }

            if ((port & 1) == 0)
            {
                _spectranet.LastUlaWrite = value;
            }
        }

        // The Interface 1 ports never overlap the ULA, paging or AY ports (those have A3 and A4 high).
        if (_interface1 is not null && _interface1.TryWrite(port, value))
        {
            return;
        }

        if (_betaDisk is not null && _betaDisk.TryWrite(port, value))
        {
            return;
        }

        if (Model.IsTimex)
        {
            WriteTimexPort(port, value);
            return;
        }

        if (Model.HasPlus3SpecialPaging)
        {
            if ((port & 0xF002) == 0x1000)
            {
                Memory.WriteSpecialPlus3(value);
                Fdc?.SetMotor((value & 0x08) != 0);
            }

            if ((port & 0xC002) == 0x4000)
            {
                Memory.WritePaging128(value);
            }

            if ((port & 0xF002) == 0x3000)
            {
                Fdc?.WriteData(value);
            }
        }
        else if (Model.Has128Paging && (port & 0x8002) == 0)
        {
            Memory.WritePaging128(value);
        }

        if (Ay is not null)
        {
            if ((port & 0xC002) == 0xC000)
            {
                Ay.Out(0, value);
            }
            else if ((port & 0xC002) == 0x8000)
            {
                Ay.Out(1, value);
            }
        }

        if ((port & 1) == 0)
        {
            Ula.WritePort(value);
        }
    }

    // Timex ports are decoded on the whole low byte (Fuse peripherals/scld.c, ula.c, machines_periph.c).
    private byte ReadTimexPort(ushort port)
    {
        switch (port & 0xFF)
        {
            case 0xFE:
                return Ula.ReadPort(port);
            case 0xF4:
                return Memory.TimexHsr;
            case 0xFF:
                return Ula.TimexDec;
            case 0xF5 when Ay is not null:
                return Ay.SelectedRegister == 14 ? (byte)0xFF : Ay.ReadRegister(Ay.SelectedRegister);
            case 0xF6 when Ay is not null:
                if (Ay.SelectedRegister != 14)
                {
                    return Ay.ReadRegister(Ay.SelectedRegister);
                }

                // TS2068 joysticks (Fuse machines/tc2068.c): address bits 8 and 9 pick the stick, closed
                // contacts pull their bit low. Register 14 shows through only while port A is an output.
                byte value = (Ay.ReadRegister(7) & 0x40) != 0 ? Ay.ReadRegister(14) : (byte)0xFF;
                if ((port & 0x0100) != 0) value &= (byte)~_timexStick1;
                if ((port & 0x0200) != 0) value &= (byte)~_timexStick2;
                return value;
            default:
                return 0xFF;
        }
    }

    private void WriteTimexPort(ushort port, byte value)
    {
        switch (port & 0xFF)
        {
            case 0xFE:
                Ula.WritePort(value);
                break;
            case 0xF4:
                Memory.TimexHsr = value;
                break;
            case 0xFF:
                Ula.TimexDec = value;
                Memory.TimexExrom = (value & 0x80) != 0;
                break;
            case 0xF5:
                Ay?.Out(0, value);
                break;
            case 0xF6:
                Ay?.Out(1, value);
                break;
        }
    }

    public void Reset()
    {
        Memory.Reset();
        _interface1?.Reset();
        _betaDisk?.Reset();
        _spectranet?.Reset();
        _zxPrinter?.Reset();
        Ula.Reset();
        Keyboard.Reset();
        Tape.Reset();
        Ay?.Reset();
        Fdc?.Reset();

        _ayRemainder = 0;
        _sampleAccumulator = 0;
        _beeperTargetSum = 0;
        _sampleCyclesAccumulated = 0;
        _beeperLp = 0;
        _beeperDc = 0;
        _lastSample = 0;
        _pcm.Clear();

        RefreshFrame();
        _cpu?.SetIrq(false);
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        Keyboard.Advance(cycles);
        Tape.Advance(cycles);
        Ula.EarLevel = Tape.EarLevel;
        Fdc?.Advance(cycles);
        _betaDisk?.Tick(cycles);
        _spectranet?.Advance(cycles);
        _zxPrinter?.Advance(cycles);

        AdvanceAudioAndAy(cycles);

        Ula.Advance(cycles, Memory.GetScreenBankSpan(), _backFrame, out bool frameCompleted);
        if (frameCompleted)
        {
            lock (_frameLock)
            {
                (_frontFrame, _backFrame) = (_backFrame, _frontFrame);
                _frameVersion++;
            }
        }

        _cpu?.SetIrq(Ula.InterruptActive);
    }

    public ZxBusStateSnapshot CaptureState() => new(
        Model.Id,
        Memory.CaptureState(),
        Ula.CaptureState(),
        Ay?.CaptureState(),
        _ayRemainder,
        _sampleAccumulator);

    public void RestoreState(ZxBusStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.ModelId, Model.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Model mismatch: expected {Model.Id}, got {snapshot.ModelId}.");
        }

        Memory.RestoreState(snapshot.Memory);
        Ula.RestoreState(snapshot.Ula);
        Keyboard.Reset();
        if (Ay is not null && snapshot.Ay is not null)
        {
            Ay.RestoreState(snapshot.Ay);
        }
        else
        {
            Ay?.Reset();
        }

        _ayRemainder = snapshot.AyRemainder;
        _sampleAccumulator = snapshot.SampleAccumulator;
        _zxPrinter?.Reset();
        _beeperTargetSum = 0;
        _sampleCyclesAccumulated = 0;
        _beeperLp = 0;
        _beeperDc = 0;
        _lastSample = 0;
        _pcm.Clear();

        RefreshFrame();
        _cpu?.SetIrq(Ula.InterruptActive);
    }

    public void RefreshFrame()
    {
        Ula.RenderFrame(Memory.GetScreenBankSpan(), _backFrame);
        lock (_frameLock)
        {
            Array.Copy(_backFrame, _frontFrame, _frontFrame.Length);
            _frameVersion++;
        }
    }

    // --- Video ---

    public (int Width, int Height) FrameSize => (ZxUla.FrameWidth, ZxUla.FrameHeight);

    public long FrameVersion
    {
        get
        {
            lock (_frameLock)
            {
                return _frameVersion;
            }
        }
    }

    public long CopyFrameTo(Span<uint> argb)
    {
        lock (_frameLock)
        {
            _frontFrame.CopyTo(argb);
            return _frameVersion;
        }
    }

    public int Columns => TextColumns;

    public int Rows => TextRows;

    public ReadOnlySpan<byte> TextCells => BlankTextCells;

    public long CopyTextCellsTo(Span<byte> destination)
    {
        destination.Fill((byte)' ');
        return FrameVersion;
    }

    // --- Audio ---

    public int SampleRate => _pcm.SampleRate;

    public int ReadSamples(Span<short> destination)
    {
        int count = _pcm.Read(destination);
        if (count > 0)
        {
            _lastSample = destination[count - 1];
        }

        destination[count..].Fill(_lastSample);
        return count;
    }

    // --- Joystick (Kempston) ---

    public int JoystickPorts => Model.HasTimexJoysticks ? 2 : 1;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, JoystickPorts);
        if (port == 1) _joystick1 = buttons;
        else _joystick2 = buttons;

        // 000FUDLR, 1 = closed contact. An eight-way stick cannot close opposite contacts together.
        const JoystickButtons Horizontal = JoystickButtons.Left | JoystickButtons.Right;
        const JoystickButtons Vertical = JoystickButtons.Up | JoystickButtons.Down;
        if ((buttons & Horizontal) == Horizontal) buttons &= ~Horizontal;
        if ((buttons & Vertical) == Vertical) buttons &= ~Vertical;

        byte value = 0;
        if ((buttons & JoystickButtons.Right) != 0)
        {
            value |= 0x01;
        }

        if ((buttons & JoystickButtons.Left) != 0)
        {
            value |= 0x02;
        }

        if ((buttons & JoystickButtons.Down) != 0)
        {
            value |= 0x04;
        }

        if ((buttons & JoystickButtons.Up) != 0)
        {
            value |= 0x08;
        }

        if ((buttons & JoystickButtons.Fire) != 0)
        {
            value |= 0x10;
        }

        if (Model.HasTimexJoysticks)
        {
            // Timex wiring (Fuse peripherals/joystick.c): up, down, left, right on bits 0-3, fire on bit 7.
            byte stick = (byte)(((value & 0x08) >> 3) | ((value & 0x04) >> 1) | ((value & 0x02) << 1)
                | ((value & 0x01) << 3) | ((value & 0x10) << 3));
            if (port == 1) _timexStick1 = stick;
            else _timexStick2 = stick;
        }
        else
        {
            _kempstonByte = value;
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, JoystickPorts);
        return port == 1 ? _joystick1 : _joystick2;
    }

    private void AdvanceAudioAndAy(long cycles)
    {
        long clockHz = Model.ClockHz;
        double beeperTarget = Ula.SpeakerOutput ? 12000.0 : (Ula.MicOutput ? 2000.0 : 0.0);

        Span<short> pcmBatch = stackalloc short[128];
        int batchCount = 0;

        while (cycles > 0)
        {
            long remainingToSample = clockHz - _sampleAccumulator;
            long cyclesToSample = (remainingToSample + SampleRateHz - 1) / SampleRateHz;

            if (cycles < cyclesToSample)
            {
                AdvanceAySubChunk(cycles);
                _beeperTargetSum += beeperTarget * cycles;
                _sampleCyclesAccumulated += cycles;
                _sampleAccumulator += cycles * SampleRateHz;
                break;
            }

            AdvanceAySubChunk(cyclesToSample);
            _beeperTargetSum += beeperTarget * cyclesToSample;
            _sampleCyclesAccumulated += cyclesToSample;
            _sampleAccumulator += cyclesToSample * SampleRateHz - clockHz;
            cycles -= cyclesToSample;

            float avgBeeper = (float)(_beeperTargetSum / _sampleCyclesAccumulated);
            _beeperTargetSum = 0;
            _sampleCyclesAccumulated = 0;

            _beeperLp += (avgBeeper - _beeperLp) * 0.45f;
            _beeperDc += (_beeperLp - _beeperDc) * 0.002f;
            float beeper = _beeperLp - _beeperDc;

            float aySample = Ay is not null ? Ay.Output * 0.75f : 0f;
            int mixed = (int)(beeper + aySample);
            pcmBatch[batchCount++] = (short)Math.Clamp(mixed, short.MinValue, short.MaxValue);

            if (batchCount == pcmBatch.Length)
            {
                _pcm.Write(pcmBatch);
                batchCount = 0;
            }
        }

        if (batchCount > 0)
        {
            _pcm.Write(pcmBatch[..batchCount]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AdvanceAySubChunk(long cpuCycles)
    {
        if (Ay is null)
        {
            return;
        }

        _ayRemainder += cpuCycles;
        long ayTicks = _ayRemainder >> 1;
        if (ayTicks > 0)
        {
            _ayRemainder &= 1;
            Ay.Advance(ayTicks);
        }
    }

    private static byte[] CreateBlankTextCells()
    {
        byte[] cells = new byte[TextColumns * TextRows];
        Array.Fill(cells, (byte)' ');
        return cells;
    }
}
