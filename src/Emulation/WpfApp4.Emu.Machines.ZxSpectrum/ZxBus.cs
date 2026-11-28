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

    public ZxBus(ZxSpectrumModel model, ZxMemory memory, ZxUla ula, ZxKeyboard keyboard, ZxTapeDeck tape)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Memory = memory ?? throw new ArgumentNullException(nameof(memory));
        Ula = ula ?? throw new ArgumentNullException(nameof(ula));
        Keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        Tape = tape ?? throw new ArgumentNullException(nameof(tape));
        _builtInAy = model.HasAy ? new Ay38910(model.ClockHz / 2) : null;
        Fdc = model.HasPlus3SpecialPaging ? new Upd765(driveCount: 2, cpuClockHz: model.ClockHz) : null;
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
            if (_cpu is CpuZ80 z80)
            {
                z80.OpcodeFetchObserver = value;
            }
        }
    }

    /// <summary>The sound chip on the bus: built into 128K models, or the one on an attached Melodik.</summary>
    public Ay38910? Ay => _builtInAy ?? _melodikAy;

    /// <summary>Melodik is for machines that have no AY of their own (48K).</summary>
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

    public Upd765? Fdc { get; }

    /// <summary>
    /// Whether the Kempston joystick interface is plugged into the edge connector. Without it nothing
    /// drives port 31. Real hardware is plugged only with the power off, so reset after changing this.
    /// </summary>
    public bool IsKempstonAttached { get; set; } = true;

    public void AttachCpu(IInterruptible cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Read(uint address) => Memory.Read((ushort)address);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Write(uint address, byte value) => Memory.Write((ushort)address, value);

    public byte In(ushort port)
    {
        // Kempston: only A5 is decoded (software uses IN 31; Fuse calls this "loose" decoding).
        // It takes priority when the same address also selects the ULA keyboard.
        if (IsKempstonAttached && (port & 0x20) == 0)
        {
            return _kempstonByte;
        }

        if (_interface1 is not null && _interface1.TryRead(port, out byte interfaceValue))
        {
            return interfaceValue;
        }

        if (Fdc is not null)
        {
            if ((port & 0xF002) == 0x2000)
            {
                return Fdc.ReadStatus();
            }

            if ((port & 0xF002) == 0x3000)
            {
                return Fdc.ReadData();
            }
        }

        if (Ay is not null && (port & 0xC002) == 0xC000)
        {
            return Ay.ReadRegister(Ay.SelectedRegister);
        }

        if ((port & 1) == 0)
        {
            return Ula.ReadPort(port);
        }

        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        // The Interface 1 ports never overlap the ULA, paging or AY ports (those have A3 and A4 high).
        if (_interface1 is not null && _interface1.TryWrite(port, value))
        {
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

    public void Reset()
    {
        Memory.Reset();
        _interface1?.Reset();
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
        Fdc?.Tick((int)Math.Min(cycles, int.MaxValue));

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

    public int JoystickPorts => 1;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(port, 1);
        _joystick1 = buttons;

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

        _kempstonByte = value;
    }

    public JoystickButtons GetJoystick(int port)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(port, 1);
        return _joystick1;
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
