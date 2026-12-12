using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// 2A03 (2A07) audio unit: two pulse channels with sweep, triangle, noise, the frame counter, the non-linear mixer and the
/// $4000-$4017 register file. The DMC ($4010-$4013 and the DMC bits of $4015) and OAM DMA ($4014) are not here yet.
/// Sources: nesdev wiki "APU", "APU Frame Counter", "APU Pulse", "APU Sweep", "APU Triangle", "APU Noise", "APU Mixer",
/// "APU Length Counter", "APU Envelope", "APU Power Up" and blargg's apu tests (frame counter timing).
/// </summary>
/// <remarks>
/// Timing: <see cref="ClockCpuCycle"/> is one CPU cycle. <see cref="RunTo"/> runs the cycle that starts at master clock n * divisor as
/// soon as the bus asks for any time at or after that clock, so a register access sees the tick of its own cycle already done and
/// a write is seen by the tick of the next cycle. The frame counter counts CPU cycles (two per APU cycle): the nesdev steps at
/// 3728.5, 7456.5, 11185.5 and 14914.5 APU cycles are the cycle numbers 7457, 14913, 22371 and 29829 in the table below.
/// </remarks>
public sealed class Apu2A03 : IMasterClocked
{
    private const int StepNone = 0;
    private const int StepQuarter = 1;
    private const int StepHalf = 2; // quarter and half frame

    // Frame counter step cycles (CPU cycles after the counter restarts) and what each step does; 6 steps per mode.
    // NTSC: nesdev "APU Frame Counter"; the 4-step IRQ flag is set on steps 3-5 (cycles 29828-29830). PAL values as on nesdev.
    private static readonly int[][] StepCyclesNtsc = [[7457, 14913, 22371, 29828, 29829, 29830], [7457, 14913, 22371, 29829, 37281, 37282]];
    private static readonly int[][] StepCyclesPal = [[8313, 16627, 24939, 33252, 33253, 33254], [8313, 16627, 24939, 33253, 41565, 41566]];
    private static readonly int[] StepTypes = [StepQuarter, StepHalf, StepQuarter, StepNone, StepHalf, StepNone]; // both modes

    private const int NoPendingWrite = -1;

    /// <summary>
    /// Power up and reset: the counter behaves as if $4017 was written 9-12 clocks before the first instruction (blargg
    /// "09.reset_timing", apu_reset "4017_timing"). Cycles from the start of the 7-cycle reset sequence to the restart of the
    /// counter. Found by running those ROMs: the counter reads 6, 7 or 8 cycles at the first instruction (delay 2, 1, and a restart
    /// before the first tick) pass, 5 (delay 3) is "fourth step too late" and 10 is too early; 1 sits in the passing range.
    /// </summary>
    private const int ResetWriteDelay = 1;

    private readonly int[][] _stepCycles;
    private readonly PulseChannel _pulse1 = new(true);
    private readonly PulseChannel _pulse2 = new(false);
    private readonly TriangleChannel _triangle = new();
    private readonly NoiseChannel _noise;
    private readonly DmcChannel _dmc;
    private readonly long _cpuDivisor;
    private long _nextCycleClock;
    private long _cpuCycles;

    // Frame counter
    private int _frameCycle;
    private int _step;
    private int _nextStepCycle; // _stepCycles[mode][_step], cached for the per-cycle compare
    private bool _fiveStep;
    private bool _irqInhibit;
    private int _pendingWrite = NoPendingWrite;
    private int _writeDelay;
    private int _blockClock;
    private bool _frameIrq;
    private bool _channelWritten;

    // Mixer cache: the tnd part is recomputed only when one of its inputs changes.
    private int _lastTriangle = -1;
    private int _lastNoise = -1;
    private int _lastDmc = -1;
    private float _tndOutput;

    public Apu2A03(NesRegionTiming timing, INesMapper mapper)
    {
        ArgumentNullException.ThrowIfNull(timing);
        ArgumentNullException.ThrowIfNull(mapper);
        Timing = timing;
        Mapper = mapper;
        bool pal = timing.PalApuTables; // 2A07 tables; the Dendy clone keeps the 2A03 ones at the PAL clock
        _stepCycles = pal ? StepCyclesPal : StepCyclesNtsc;
        _noise = new NoiseChannel(pal ? ApuTables.NoisePeriodsPal : ApuTables.NoisePeriodsNtsc);
        _dmc = new DmcChannel(pal ? ApuTables.DmcRatesPal : ApuTables.DmcRatesNtsc);
        _cpuDivisor = timing.CpuDivisor;
        _nextCycleClock = 0;
        _pendingWrite = 0;
        _writeDelay = ResetWriteDelay;
        _nextStepCycle = _stepCycles[0][0];
    }

    public NesRegionTiming Timing { get; }

    public INesMapper Mapper { get; }

    public long Clock { get; private set; }

    public PulseChannel Pulse1 => _pulse1;

    public PulseChannel Pulse2 => _pulse2;

    public TriangleChannel Triangle => _triangle;

    public NoiseChannel Noise => _noise;

    public DmcChannel Dmc => _dmc;

    /// <summary>True while the DMC wants a sample byte; the machine answers with <see cref="CompleteDmcDma"/>.</summary>
    public bool DmcDmaPending => _dmc.DmaPending;

    /// <summary>The pending DMC fetch: sample address and load (after a $4015 write) or reload (buffer emptied by the output unit).</summary>
    public DmcDmaRequest DmcDmaRequest => _dmc.DmaRequest;

    /// <summary>The byte of the DMC fetch read by the machine's DMA.</summary>
    public void CompleteDmcDma(byte value) => _dmc.Complete(value);

    /// <summary>Receives one sample per CPU cycle in <see cref="RunTo"/>; null for none.</summary>
    public INesAudioSink? Sink { get; set; }

    /// <summary>The IRQ output of the APU: frame interrupt flag or DMC interrupt flag.</summary>
    public bool IrqLine => _frameIrq || _dmc.IrqFlag;

    /// <summary>CPU cycles run so far (the parity decides the $4017 write delay).</summary>
    public long CycleCount => _cpuCycles;

    /// <summary>CPU cycles since the frame counter restarted.</summary>
    public int FrameCounterCycle => _frameCycle;

    /// <summary>Cycles left until a pending $4017 write takes effect (0 when none is pending).</summary>
    public int PendingFrameCounterDelay => _pendingWrite == NoPendingWrite ? 0 : _writeDelay;

    // perf-reviewed 2026-12-11: allocation-free (0 B over 600 frames, NesPerformanceBenchmarkTests, Release): fields and small arrays
    // only, the next frame counter step is cached, the sink call is skipped when no sink is attached, the mixer's tnd part is cached
    // while its inputs do not change. Whole CPU+bus+PPU loop, rendering off, best of 5 x 120 frames, 3 invocations, other agents
    // building: without APU work 0.95-1.01 ms/frame; with the APU 1.09-1.17 ms/frame (one tick, ~5 ns per CPU cycle; the 0 ms/frame
    // placeholder was a no-op). Output() per cycle (sink attached) is not in these numbers: it is task 10's measurement.
    // perf-todo: the tick runs per CPU cycle; a batch of idle cycles (no pending write, no channel output change) could be skipped.
    public void RunTo(long masterClock)
    {
        var sink = Sink;
        while (_nextCycleClock <= masterClock)
        {
            ClockCpuCycle();
            _nextCycleClock += _cpuDivisor;
            sink?.Push(Output());
        }

        if (masterClock > Clock)
        {
            Clock = masterClock;
        }
    }

    /// <summary>Saves or loads the whole APU: frame counter, mixer cache and every channel. The sink and the mapper stay as they are.</summary>
    public void SyncState(NesStateIo io)
    {
        long clock = Clock;
        io.Sync(ref clock);
        Clock = clock;
        io.Sync(ref _nextCycleClock);
        io.Sync(ref _cpuCycles);
        io.Sync(ref _frameCycle);
        io.Sync(ref _step);
        io.Sync(ref _nextStepCycle);
        io.Sync(ref _fiveStep);
        io.Sync(ref _irqInhibit);
        io.Sync(ref _pendingWrite);
        io.Sync(ref _writeDelay);
        io.Sync(ref _blockClock);
        io.Sync(ref _frameIrq);
        io.Sync(ref _channelWritten);
        io.Sync(ref _lastTriangle);
        io.Sync(ref _lastNoise);
        io.Sync(ref _lastDmc);
        io.Sync(ref _tndOutput);
        _pulse1.SyncState(io);
        _pulse2.SyncState(io);
        _triangle.SyncState(io);
        _noise.SyncState(io);
        _dmc.SyncState(io);
    }

    /// <summary>One CPU cycle of the APU: frame counter, then the pending length and halt writes, then the channel timers.</summary>
    public void ClockCpuCycle()
    {
        _cpuCycles++;
        RunFrameCounter();

        if (_channelWritten)
        {
            _channelWritten = false;
            _pulse1.EndCycle();
            _pulse2.EndCycle();
            _triangle.EndCycle();
            _noise.EndCycle();
        }

        // Pulse and noise timers run on APU cycles, every second CPU cycle; the triangle timer runs on every CPU cycle.
        if ((_cpuCycles & 1) == 0)
        {
            _pulse1.ClockTimer();
            _pulse2.ClockTimer();
            _noise.ClockTimer();
        }

        _triangle.ClockTimer();

        // The DMC timer runs on the put cycles (odd), so the reload DMA it raises halts the CPU on a put cycle (nesdev "DMA").
        _dmc.ClockCpuCycle();
        if ((_cpuCycles & 1) != 0)
        {
            _dmc.ClockApuCycle();
        }
    }

    /// <summary>The sequencer of the frame counter (port of the behaviour documented on nesdev, checked with blargg's tests).</summary>
    private void RunFrameCounter()
    {
        _frameCycle++;
        if (_frameCycle >= _nextStepCycle)
        {
            if (!_irqInhibit && !_fiveStep && _step >= 3)
            {
                _frameIrq = true; // set on three consecutive cycles
            }

            int type = StepTypes[_step];
            if (type != StepNone && _blockClock == 0)
            {
                ClockFrame(type == StepHalf);
                _blockClock = 2; // a $4017 write cannot clock again on the next cycle
            }

            _step++;
            if (_step == 6)
            {
                _step = 0;
                _frameCycle = 0;
            }

            _nextStepCycle = _stepCycles[_fiveStep ? 1 : 0][_step];
        }

        if (_pendingWrite != NoPendingWrite && --_writeDelay == 0)
        {
            _fiveStep = (_pendingWrite & 0x80) != 0;
            _pendingWrite = NoPendingWrite;
            _step = 0;
            _frameCycle = 0;
            _nextStepCycle = _stepCycles[_fiveStep ? 1 : 0][0];
            if (_fiveStep && _blockClock == 0)
            {
                // nesdev: writing $4017 with bit 7 set clocks the quarter and half frame units at once.
                ClockFrame(true);
                _blockClock = 2;
            }
        }

        if (_blockClock > 0)
        {
            _blockClock--;
        }
    }

    private void ClockFrame(bool half)
    {
        _pulse1.ClockEnvelope();
        _pulse2.ClockEnvelope();
        _triangle.ClockLinear();
        _noise.ClockEnvelope();
        if (half)
        {
            _pulse1.ClockLength();
            _pulse2.ClockLength();
            _triangle.ClockLength();
            _noise.ClockLength();
            _pulse1.ClockSweep();
            _pulse2.ClockSweep();
        }
    }

    /// <summary>
    /// Register read. Only $4015 answers: length counter status in bits 0-3, DMC active (bit 4: bytes remaining),
    /// frame interrupt (bit 6), DMC interrupt (bit 7); bit 5 is the open bus. The read clears the frame interrupt flag; a read in
    /// the cycles in which the flag is being set sees it, and the sequencer sets it again on the next cycle (nesdev "APU Frame
    /// Counter": the flag is set three cycles in a row). Other addresses return the open bus.
    /// The caller must not update its bus latch with the value (the APU answers on the internal bus).
    /// </summary>
    public byte ReadRegister(ushort address, byte openBus = 0)
    {
        if (address != 0x4015)
        {
            return openBus;
        }

        int status = (openBus & 0x20)
            | (_pulse1.LengthCounter != 0 ? 0x01 : 0)
            | (_pulse2.LengthCounter != 0 ? 0x02 : 0)
            | (_triangle.LengthCounter != 0 ? 0x04 : 0)
            | (_noise.LengthCounter != 0 ? 0x08 : 0)
            | (_frameIrq ? 0x40 : 0)
            | (_dmc.BytesRemaining != 0 ? 0x10 : 0)
            | (_dmc.IrqFlag ? 0x80 : 0);
        _frameIrq = false;
        return (byte)status;
    }

    /// <summary>Register write for $4000-$4013, $4015 and $4017; $4014 (OAM DMA) and everything else is ignored here.</summary>
    public void WriteRegister(ushort address, byte value)
    {
        switch (address)
        {
            case >= 0x4000 and <= 0x4003:
                _pulse1.WriteRegister(address & 3, value);
                _channelWritten = true;
                break;
            case >= 0x4004 and <= 0x4007:
                _pulse2.WriteRegister(address & 3, value);
                _channelWritten = true;
                break;
            case >= 0x4008 and <= 0x400B:
                _triangle.WriteRegister(address & 3, value);
                _channelWritten = true;
                break;
            case >= 0x400C and <= 0x400F:
                _noise.WriteRegister(address & 3, value);
                _channelWritten = true;
                break;
            case >= 0x4010 and <= 0x4013:
                _dmc.WriteRegister(address, value);
                break;
            case 0x4015:
                _pulse1.SetEnabled((value & 0x01) != 0);
                _pulse2.SetEnabled((value & 0x02) != 0);
                _triangle.SetEnabled((value & 0x04) != 0);
                _noise.SetEnabled((value & 0x08) != 0);
                // The load DMA halts the CPU on the first get cycle (even cycle count) at least 3 cycles after the write
                // (nesdev "DMA": the 3rd or 4th CPU cycle after the write).
                _dmc.Enable((value & 0x10) != 0, (((_cpuCycles + 3) & 1) == 0) ? 3 : 4);
                _dmc.ClearIrq(); // any write to $4015 clears the DMC interrupt flag
                break;
            case 0x4017:
                WriteFrameCounter(value);
                break;
        }
    }

    private void WriteFrameCounter(byte value)
    {
        _pendingWrite = value;
        // Written during an APU cycle (even CPU cycle count): effect after 3 CPU cycles; between APU cycles: after 4.
        _writeDelay = (_cpuCycles & 1) != 0 ? 4 : 3;
        _irqInhibit = (value & 0x40) != 0;
        if (_irqInhibit)
        {
            _frameIrq = false;
        }
    }

    /// <summary>
    /// Reset button (nesdev "APU Power Up"): like writing 0 to $4015 for pulse and noise (the triangle length counter is
    /// unaffected), the frame interrupt flag clears, and the last value written to $4017 is written again.
    /// </summary>
    public void Reset()
    {
        _pulse1.SetEnabled(false);
        _pulse2.SetEnabled(false);
        _noise.SetEnabled(false);
        _triangle.DisableKeepingLength();
        _frameIrq = false;
        _dmc.Reset();
        _frameCycle = 0;
        _step = 0;
        _nextStepCycle = _stepCycles[_fiveStep ? 1 : 0][0];
        _blockClock = 0;
        _pendingWrite = (_fiveStep ? 0x80 : 0) | (_irqInhibit ? 0x40 : 0);
        _writeDelay = ResetWriteDelay;
    }

    /// <summary>Mixed output of all channels and the cartridge expansion audio, about 0.0 to 1.0 (nesdev "APU Mixer").</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Output()
    {
        int triangle = _triangle.Output();
        int noise = _noise.Output();
        int dmc = _dmc.Level;
        if (triangle != _lastTriangle || noise != _lastNoise || dmc != _lastDmc)
        {
            _lastTriangle = triangle;
            _lastNoise = noise;
            _lastDmc = dmc;
            _tndOutput = NesMixer.Tnd(triangle, noise, dmc);
        }

        return NesMixer.Pulse(_pulse1.Output() + _pulse2.Output()) + _tndOutput + Mapper.ExpansionAudio();
    }
}
