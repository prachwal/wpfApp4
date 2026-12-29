using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaPaulaSnapshot(AmigaPaulaChannelSnapshot[] Channels, ushort Dmacon, ushort Adkcon, double ClockRemainder, short[] PendingAudio, int QueueRead, int QueueWrite, int QueueCount, bool FilterEnabled = false, double FilterLeft = 0, double FilterRight = 0, bool AnalogFilterEnabled = false, double AnalogLeft = 0, double AnalogRight = 0, int LineCycleRemainder = 0);
public sealed record AmigaPaulaChannelSnapshot(uint Location, ushort Length, ushort Period, byte Volume, ushort Data, uint CurrentAddress, int WordsLeft, long PeriodRemainder, short Sample, bool DmaActive, bool DataMode, int DataPhase, bool CpuActive, byte ModulatedVolume = 0, short ModulatedPeriod = 0, bool ModulatePeriodTurn = false, bool ModulatedVolumeReady = false, bool ModulatedPeriodReady = false, int DmaState = 0, ushort NextWord = 0, bool NextWordReady = false, bool DmaFetchRequested = false, ushort ActivePeriod = 0, long ActivePeriodCycles = 0);

/// <summary>OCS Paula's four 8-bit audio voices (HRM, Audio section and Appendix C DMA state machine, AUD0-AUD3).</summary>
public sealed class AmigaPaulaAudio : IDevice, IStereoAudioStreamSource
{
    public const int StateIdle = 0;     // 000
    public const int StateDmaReq1 = 1;  // 001
    public const int StatePlayHigh = 2; // 010
    public const int StatePlayLow = 3;  // 011
    public const int StateDmaReq2 = 5;  // 101

    private const double CpuClock = 7_093_790.0; // Paula color clock is every 2 CPU cycles
    private const int QueueFrames = 65_536;
    private const int TargetQueuedFrames = 2_205; // ~50 ms steady-state cushion at 44.1 kHz
    private const int MaxLiveQueuedFrames = 8_192; // ~186 ms max live latency cap
    private const ushort DmaEnableBit = 0x0200;
    private const int FirstAudioSlotCycle = 30; // colour clock $0F * 2 CPU cycles
    private readonly Lock _queueLock = new();
    private readonly Channel[] _channels = [new(), new(), new(), new()];
    private readonly short[] _queue = new short[QueueFrames * 2];
    private short[]? _voiceQueue;
    private Func<uint, byte>? _readMemory;
    private Action<int, bool>? _interrupt;
    private Func<int, bool>? _isInterruptPending;
    private int _queueRead, _queueWrite, _queueCount;
    private bool _dynamicRateControlEnabled;
    private double _effectiveSampleRate = 44_100.0;
    private int _drcUpdateCounter;
    public bool DynamicRateControlEnabled
    {
        get => _dynamicRateControlEnabled;
        set
        {
            _dynamicRateControlEnabled = value;
            UpdateEffectiveSampleRate();
        }
    }
    public int BufferedFrames { get { lock (_queueLock) return _queueCount; } }
    private int _lineCycleRemainder;
    private int _clockMultiplier = 1;
    private int _cpuCycleRemainder;
    private long _cyclesUntilNextEvent;
    private double _clockRemainder;
    private ushort _dmacon, _adkcon;
    private byte _lineAudioDmaMask;
    private bool _clockedSinceLineEnd;
    private bool _filterEnabled, _analogFilterEnabled, _anyChannelActive;
    public AmigaPaulaSerial? Serial { get; set; }
    internal int ClockMultiplier { get => _clockMultiplier; set => _clockMultiplier = Math.Max(1, value); }
    private double _analogLeft, _analogRight, _filteredLeft, _filteredRight;
    private sealed class Channel
    {
        public uint Location, CurrentAddress; public ushort Length, Period, Data, NextWord, ActivePeriod; public byte Volume, ModulatedVolume;
        public int WordsLeft, DataPhase, DmaState; public long PeriodRemainder, ActivePeriodCycles;
        public short Sample, ModulatedPeriod;
        public bool DmaActive, DataMode, CpuActive, NextWordReady, DmaFetchRequested, ModulatePeriodTurn, ModulatedVolumeReady, ModulatedPeriodReady;
    }
    public string Name => "Amiga Paula audio";
    public int SampleRate => 44_100;
    public void Attach(Func<uint, byte> readMemory, Action<int, bool> interrupt, Func<int, bool>? isInterruptPending = null) { _readMemory = readMemory ?? throw new ArgumentNullException(nameof(readMemory)); _interrupt = interrupt ?? throw new ArgumentNullException(nameof(interrupt)); _isInterruptPending = isInterruptPending; }
    public void SetControl(ushort dmacon, ushort adkcon)
    {
        _dmacon = dmacon; _adkcon = adkcon;
        bool masterOn = (dmacon & DmaEnableBit) != 0;
        bool anyActive = false;
        for (int i = 0; i < _channels.Length; i++)
        {
            Channel c = _channels[i];
            if (!masterOn || (dmacon & (1 << i)) == 0)
            {
                c.DmaActive = false;
                c.DmaState = StateIdle;
                c.NextWordReady = false;
                c.DmaFetchRequested = false;
                if (!c.CpuActive) c.Sample = 0;
            }
            else if (c.DmaState == StateIdle)
            {
                EnterDmaReq1(c);
            }
            if (c.DmaState != StateIdle || c.CpuActive) anyActive = true;
        }
        _anyChannelActive = anyActive;
        _lineAudioDmaMask = 0;
        _clockedSinceLineEnd = false;
        _cyclesUntilNextEvent = 0;
    }
    public void WriteRegister(ushort offset, ushort value)
    {
        if (offset < 0x0A0 || offset > 0x0DA) return;
        int channel = (offset - 0x0A0) / 0x10;
        Channel c = _channels[channel];
        switch ((offset - 0x0A0) & 0x0F)
        {
            case 0: c.Location = (c.Location & 0x0000_FFFF) | ((uint)(value & 0x1F) << 16); break;
            case 2: c.Location = (c.Location & 0x001F_0000) | value; break;
            case 4: c.Length = value; break;
            case 6: c.Period = value != 0 && value < 113 ? (ushort)113 : value; break;
            case 8: c.Volume = (byte)Math.Min(64, value & 0x7F); break;
            case 0xA:
                if ((_dmacon & DmaEnableBit) != 0 && (_dmacon & (1 << channel)) != 0)
                {
                    c.Data = value;
                    LatchModulation(c, channel, value);
                }
                else
                {
                    c.Data = value; c.Sample = unchecked((short)(sbyte)(value >> 8)); c.DataMode = true; c.CpuActive = true; c.DataPhase = 1; c.DmaActive = false; c.DmaState = StateIdle; c.NextWordReady = false; c.DmaFetchRequested = false; c.PeriodRemainder = 0;
                    _anyChannelActive = true;
                    LatchModulation(c, channel, value);
                }
                break;
        }
        _lineAudioDmaMask = 0;
        _clockedSinceLineEnd = false;
        _cyclesUntilNextEvent = 0;
    }
    // perf-reviewed 2026-12-27: idle channels take O(1) _anyChannelActive fast path with branch-avoided _lineCycleRemainder (0 B allocated); active channels step chronologically across scanline audio DMA slots and latched periods.
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        if (_clockMultiplier > 1)
        {
            long scaled = cycles + _cpuCycleRemainder;
            cycles = scaled / _clockMultiplier;
            _cpuCycleRemainder = (int)(scaled % _clockMultiplier);
            if (cycles == 0) return;
        }
        _clockedSinceLineEnd = true;
        if (Serial is { NeedsAdvance: true } serial) serial.Advance(cycles);

        if (!_anyChannelActive)
        {
            long nextLineCycle = _lineCycleRemainder + cycles;
            _lineCycleRemainder = nextLineCycle < AmigaProfile.CpuCyclesPerLine
                ? (int)nextLineCycle
                : (int)(nextLineCycle % AmigaProfile.CpuCyclesPerLine);
            _clockRemainder += cycles * _effectiveSampleRate / CpuClock;
            while (_clockRemainder >= 1.0) { _clockRemainder--; ProduceFrame(); }
            return;
        }

        bool masterOn = (_dmacon & DmaEnableBit) != 0;
        if (cycles < _cyclesUntilNextEvent)
        {
            long nextFastLineCycle = _lineCycleRemainder + cycles;
            _lineCycleRemainder = nextFastLineCycle < AmigaProfile.CpuCyclesPerLine
                ? (int)nextFastLineCycle
                : (int)(nextFastLineCycle % AmigaProfile.CpuCyclesPerLine);
            for (int i = 0; i < _channels.Length; i++)
            {
                Channel c = _channels[i];
                if (c.DmaState is StatePlayHigh or StatePlayLow)
                    c.PeriodRemainder += cycles;
                else if (c.CpuActive && !c.DmaActive && !(masterOn && (_dmacon & (1 << i)) != 0))
                    c.PeriodRemainder += cycles;
            }
            _cyclesUntilNextEvent -= cycles;
            _clockRemainder += cycles * _effectiveSampleRate / CpuClock;
            while (_clockRemainder >= 1.0) { _clockRemainder--; ProduceFrame(); }
            return;
        }

        long remaining = cycles;
        while (remaining > 0)
        {
            long step = remaining;
            for (int i = 0; i < _channels.Length; i++)
            {
                Channel c = _channels[i];
                if (NeedsAudioDmaSlot(c))
                {
                    int slotDist = CyclesUntilAudioSlot(_lineCycleRemainder, i);
                    if (slotDist < step) step = slotDist;
                }
                if (c.DmaState is StatePlayHigh or StatePlayLow)
                {
                    long periodDist = c.ActivePeriodCycles - c.PeriodRemainder;
                    if (periodDist < 1) periodDist = 1;
                    if (periodDist < step) step = periodDist;
                }
                else if (c.CpuActive && !c.DmaActive && !(masterOn && (_dmacon & (1 << i)) != 0))
                {
                    long periodDist = (c.Period == 0 ? 65_536L : c.Period) * 2 - c.PeriodRemainder;
                    if (periodDist < 1) periodDist = 1;
                    if (periodDist < step) step = periodDist;
                }
            }

            _clockRemainder += step * _effectiveSampleRate / CpuClock;
            while (_clockRemainder >= 1.0) { _clockRemainder--; ProduceFrame(); }

            int prevLineCycle = _lineCycleRemainder;
            long nextCycle = _lineCycleRemainder + step;
            _lineCycleRemainder = nextCycle < AmigaProfile.CpuCyclesPerLine
                ? (int)nextCycle
                : (int)(nextCycle % AmigaProfile.CpuCyclesPerLine);

            for (int i = 0; i < _channels.Length; i++)
            {
                Channel c = _channels[i];
                bool dmaOn = masterOn && (_dmacon & (1 << i)) != 0;
                bool wasPlaying = c.DmaState is StatePlayHigh or StatePlayLow;

                if (NeedsAudioDmaSlot(c) && CyclesUntilAudioSlot(prevLineCycle, i) == step)
                    ServiceAudioDmaSlot(c, i);

                if (wasPlaying)
                {
                    c.PeriodRemainder += step;
                    if (c.PeriodRemainder >= c.ActivePeriodCycles)
                    {
                        c.PeriodRemainder -= c.ActivePeriodCycles;
                        AdvancePlayPeriod(c, i, dmaOn);
                    }
                }
                else if (c.CpuActive && !c.DmaActive && !dmaOn)
                {
                    AdvanceCpuData(c, i, step);
                }
            }

            remaining -= step;
        }

        _anyChannelActive =
            _channels[0].DmaState != StateIdle || _channels[0].CpuActive
            || _channels[1].DmaState != StateIdle || _channels[1].CpuActive
            || _channels[2].DmaState != StateIdle || _channels[2].CpuActive
            || _channels[3].DmaState != StateIdle || _channels[3].CpuActive;

        if (!_anyChannelActive)
        {
            _lineAudioDmaMask = 0;
        _clockedSinceLineEnd = false;
        _cyclesUntilNextEvent = 0;
        }
        else
        {
            long nextEvent = long.MaxValue;
            for (int i = 0; i < _channels.Length; i++)
            {
                Channel c = _channels[i];
                if (NeedsAudioDmaSlot(c))
                {
                    int slotDist = CyclesUntilAudioSlot(_lineCycleRemainder, i);
                    if (slotDist < nextEvent) nextEvent = slotDist;
                }
                if (c.DmaState is StatePlayHigh or StatePlayLow)
                {
                    long periodDist = c.ActivePeriodCycles - c.PeriodRemainder;
                    if (periodDist < 1) periodDist = 1;
                    if (periodDist < nextEvent) nextEvent = periodDist;
                }
                else if (c.CpuActive && !c.DmaActive && !(masterOn && (_dmacon & (1 << i)) != 0))
                {
                    long periodDist = (c.Period == 0 ? 65_536L : c.Period) * 2 - c.PeriodRemainder;
                    if (periodDist < 1) periodDist = 1;
                    if (periodDist < nextEvent) nextEvent = periodDist;
                }
            }
            _cyclesUntilNextEvent = nextEvent;
        }
    }
    private static bool NeedsAudioDmaSlot(Channel c) =>
        c.DmaState == StateDmaReq1 || c.DmaState == StateDmaReq2 || ((c.DmaState is StatePlayHigh or StatePlayLow) && c.DmaFetchRequested);

    private static int CyclesUntilAudioSlot(int lineCycleRemainder, int channel)
    {
        int slotCycle = FirstAudioSlotCycle + (channel << 2);
        int dist = slotCycle - lineCycleRemainder;
        return dist <= 0 ? dist + AmigaProfile.CpuCyclesPerLine : dist;
    }

    private static void EnterDmaReq1(Channel c)
    {
        c.CurrentAddress = c.Location;
        c.WordsLeft = c.Length == 0 ? 65_536 : c.Length;
        c.PeriodRemainder = 0;
        c.ActivePeriod = c.Period;
        c.ActivePeriodCycles = 0;
        c.DmaActive = true;
        c.DataMode = false;
        c.CpuActive = false;
        c.DataPhase = 0;
        c.NextWord = 0;
        c.NextWordReady = false;
        c.DmaFetchRequested = true;
        c.ModulatePeriodTurn = false;
        c.ModulatedVolumeReady = false;
        c.ModulatedPeriodReady = false;
        c.DmaState = StateDmaReq1;
    }

    private void ServiceAudioDmaSlot(Channel c, int index)
    {
        if (c.DmaState == StateDmaReq1)
        {
            _lineAudioDmaMask |= (byte)(1 << index);
            c.NextWord = ReadChipWord(c.CurrentAddress);
            c.CurrentAddress += 2;
            c.WordsLeft--;
            c.NextWordReady = true;
            c.DmaFetchRequested = true;
            _interrupt?.Invoke(7 + index, true);
            c.DmaState = StateDmaReq2;
            return;
        }

        if (c.DmaState == StateDmaReq2)
        {
            _lineAudioDmaMask |= (byte)(1 << index);
            c.Data = c.NextWord;
            FetchNextWord(c, index);
            c.ActivePeriod = c.Period;
            c.ActivePeriodCycles = ComputePeriodCycles(c, index, c.ActivePeriod);
            c.PeriodRemainder = 0;
            c.Sample = unchecked((short)(sbyte)(c.Data >> 8));
            c.DataPhase = 1;
            LatchModulation(c, index, c.Data);
            c.DmaState = StatePlayHigh;
            return;
        }

        if (c.DmaState is StatePlayHigh or StatePlayLow && c.DmaFetchRequested)
        {
            _lineAudioDmaMask |= (byte)(1 << index);
            FetchNextWord(c, index);
        }
    }

    private void AdvancePlayPeriod(Channel c, int index, bool dmaOn)
    {
        if (c.DmaState == StatePlayHigh)
        {
            c.DmaState = StatePlayLow;
            c.DataPhase = 0;
            c.Sample = unchecked((short)(sbyte)c.Data);
            c.ActivePeriod = c.Period;
            c.ActivePeriodCycles = ComputePeriodCycles(c, index, c.ActivePeriod);
            return;
        }

        if (!dmaOn)
        {
            c.DmaState = StateIdle;
            c.DmaActive = false;
            c.NextWordReady = false;
            c.DmaFetchRequested = false;
            c.PeriodRemainder = 0;
            if (!c.CpuActive) c.Sample = 0;
            return;
        }

        if (c.NextWordReady)
        {
            c.Data = c.NextWord;
            c.NextWordReady = false;
        }
        c.DmaFetchRequested = true;
        c.Sample = unchecked((short)(sbyte)(c.Data >> 8));
        c.DataPhase = 1;
        LatchModulation(c, index, c.Data);
        c.ActivePeriod = c.Period;
        c.ActivePeriodCycles = ComputePeriodCycles(c, index, c.ActivePeriod);
        c.DmaState = StatePlayHigh;
    }

    private void FetchNextWord(Channel c, int index)
    {
        if (c.WordsLeft <= 0)
        {
            c.CurrentAddress = c.Location;
            c.WordsLeft = c.Length == 0 ? 65_536 : c.Length;
            _interrupt?.Invoke(7 + index, true);
        }
        c.NextWord = ReadChipWord(c.CurrentAddress);
        c.CurrentAddress += 2;
        c.WordsLeft--;
        c.NextWordReady = true;
        c.DmaFetchRequested = false;
    }

    private ushort ReadChipWord(uint address)
    {
        if (_readMemory is null) return 0;
        byte hi = _readMemory(address);
        byte lo = _readMemory(address + 1);
        return (ushort)((hi << 8) | lo);
    }

    private long ComputePeriodCycles(Channel c, int index, ushort activePeriod)
    {
        long period = (activePeriod == 0 ? 65_536L : activePeriod) * 2; // Advance receives CPU cycles
        if (index > 0 && (_adkcon & (1 << (index + 3))) != 0)
        {
            short mod = (_adkcon & (1 << (index - 1))) != 0
                ? (_channels[index - 1].ModulatedPeriodReady ? _channels[index - 1].ModulatedPeriod : (short)0)
                : (short)_channels[index - 1].Data;
            period = Math.Max(226, period + mod * 2);
        }
        return period;
    }

    private void AdvanceCpuData(Channel c, int index, long cycles)
    {
        if (!c.CpuActive || c.DmaActive || ((_dmacon & DmaEnableBit) != 0 && (_dmacon & (1 << index)) != 0)) return;
        long period = (c.Period == 0 ? 65_536L : c.Period) * 2;
        c.PeriodRemainder += cycles;
        while (c.CpuActive && c.PeriodRemainder >= period)
        {
            c.PeriodRemainder -= period;
            if (c.DataPhase == 1) { c.Sample = unchecked((short)(sbyte)c.Data); c.DataPhase = 0; }
            else if (_isInterruptPending is not null)
            {
                if (_isInterruptPending(index + 7)) c.CpuActive = false;
                else { _interrupt?.Invoke(index + 7, true); c.Sample = unchecked((short)(sbyte)(c.Data >> 8)); c.DataPhase = 1; LatchModulation(c, index, c.Data); }
            }
            else { c.CpuActive = false; _interrupt?.Invoke(index + 7, true); }
        }
    }
    private void LatchModulation(Channel c, int index, ushort word)
    {
        if (index >= 3) return;
        bool modVol = (_adkcon & (1 << index)) != 0, modPer = (_adkcon & (1 << (index + 4))) != 0;
        if (!modVol || !modPer) return;
        if (!c.ModulatePeriodTurn) { c.ModulatedVolume = (byte)Math.Min(64, word & 0x7F); c.ModulatedVolumeReady = true; }
        else { c.ModulatedPeriod = unchecked((short)word); c.ModulatedPeriodReady = true; }
        c.ModulatePeriodTurn = !c.ModulatePeriodTurn;
    }
    private void ProduceFrame()
    {
        int left = 0, right = 0;
        bool captureVoices = _voiceQueue is not null;
        int voiceBase = captureVoices ? _queueWrite * 2 : 0; // 4 shorts per frame vs 2 shorts per stereo frame
        for (int i = 0; i < _channels.Length; i++)
        {
            int volume = _channels[i].Volume;
            if (i < 3 && (_adkcon & (1 << i)) != 0)
            {
                if (captureVoices) _voiceQueue![voiceBase + i] = 0;
                continue; // modulating voice is consumed, not mixed
            }
            if (i > 0 && (_adkcon & (1 << (i - 1))) != 0)
            {
                volume = (_adkcon & (1 << (i + 3))) != 0
                    ? (_channels[i - 1].ModulatedVolumeReady ? _channels[i - 1].ModulatedVolume : volume)
                    : Math.Min(64, _channels[i - 1].Data & 0x7F);
            }
            int sample = _channels[i].Sample * volume * 256 / 64; // signed 8-bit source -> PCM16
            if (captureVoices) _voiceQueue![voiceBase + i] = (short)Math.Clamp(sample, short.MinValue, short.MaxValue);
            if (i is 0 or 3) left += sample; else right += sample;
        }
        // Two voices sum into each stereo side (0+3 left, 1+2 right): halve so two full-scale voices stay within PCM16 without clipping.
        left >>= 1;
        right >>= 1;
        // A500 motherboard fixed RC low-pass filter (360 ohm + 0.1 uF ~= 4.42 kHz, alpha ~= 0.467 at 44.1 kHz) sits in series before the switchable LED filter.
        if (_analogFilterEnabled) { _analogLeft = _analogLeft * 0.533 + left * 0.467; _analogRight = _analogRight * 0.533 + right * 0.467; left = (int)_analogLeft; right = (int)_analogRight; }
        if (_filterEnabled) { _filteredLeft = _filteredLeft * 0.634 + left * 0.366; _filteredRight = _filteredRight * 0.634 + right * 0.366; left = (int)_filteredLeft; right = (int)_filteredRight; }
        Enqueue((short)Math.Clamp(left, short.MinValue, short.MaxValue), (short)Math.Clamp(right, short.MinValue, short.MaxValue));
        if (_dynamicRateControlEnabled && ((++_drcUpdateCounter & 63) == 0))
            UpdateEffectiveSampleRate();
    }
    private void UpdateEffectiveSampleRate()
    {
        if (!_dynamicRateControlEnabled) { _effectiveSampleRate = SampleRate; return; }
        int queued = Volatile.Read(ref _queueCount);
        double skew = Math.Clamp((TargetQueuedFrames - queued) / (double)TargetQueuedFrames * 0.01, -0.01, 0.01);
        _effectiveSampleRate = SampleRate * (1.0 + skew);
    }

    private void Enqueue(short left, short right)
    {
        lock (_queueLock)
        {
            int cap = _dynamicRateControlEnabled ? MaxLiveQueuedFrames : QueueFrames;
            if (_queueCount >= cap) { _queueRead = (_queueRead + 2) % _queue.Length; _queueCount--; }
            _queue[_queueWrite] = left; _queue[(_queueWrite + 1) % _queue.Length] = right; _queueWrite = (_queueWrite + 2) % _queue.Length; _queueCount++;
        }
    }
    public int ReadStereoSamples(Span<short> interleaved)
    {
        lock (_queueLock)
        {
            int frames = Math.Min(interleaved.Length / 2, _queueCount);
            for (int i = 0; i < frames * 2; i++) { interleaved[i] = _queue[_queueRead]; _queueRead = (_queueRead + 1) % _queue.Length; }
            _queueCount -= frames;
            return frames;
        }
    }
    public int ReadSamples(Span<short> destination)
    {
        lock (_queueLock)
        {
            int frames = Math.Min(destination.Length, _queueCount);
            for (int i = 0; i < frames; i++) { destination[i] = _queue[_queueRead]; _queueRead = (_queueRead + 2) % _queue.Length; }
            _queueCount -= frames;
            return frames;
        }
    }
    /// <summary>Enables per-channel PCM capture for the music player without allocating in machine emulation.</summary>
    public void EnableVoiceCapture() { lock (_queueLock) _voiceQueue ??= new short[QueueFrames * 4]; }
    public int ReadMonoAndVoices(Span<short> master, short[][]? voices, int count)
    {
        lock (_queueLock)
        {
            int frames = Math.Min(count, _queueCount);
            for (int i = 0; i < frames; i++)
            {
                int read = _queueRead;
                int mixed = (_queue[read] + _queue[(read + 1) % _queue.Length]) >> 1;
                master[i] = (short)mixed;
                if (voices is not null && _voiceQueue is not null)
                {
                    int vBase = read * 2;
                    for (int ch = 0; ch < 4 && ch < voices.Length; ch++)
                        voices[ch][i] = _voiceQueue[vBase + ch];
                }
                _queueRead = (read + 2) % _queue.Length;
            }
            _queueCount -= frames;
            return frames;
        }
    }
    internal bool TryConsumeLineAudioDmaMask(out byte mask)
    {
        if (!_clockedSinceLineEnd) { mask = 0; return false; }
        mask = _lineAudioDmaMask;
        _lineAudioDmaMask = 0;
        _clockedSinceLineEnd = false;
        return true;
    }

    public ushort Dmacon => _dmacon;
    public bool FilterEnabled => _filterEnabled;
    public bool AnalogFilterEnabled => _analogFilterEnabled;
    public (ushort Period, byte Volume) GetChannelState(int channel) => (_channels[channel].Period, _channels[channel].Volume);
    public void Reset()
    {
        foreach (Channel c in _channels)
        {
            c.DmaActive = false; c.CpuActive = false; c.DataMode = false; c.DataPhase = 0; c.WordsLeft = 0; c.Sample = 0; c.PeriodRemainder = 0;
            c.ModulatedVolume = 0; c.ModulatedPeriod = 0; c.ModulatePeriodTurn = false; c.ModulatedVolumeReady = false; c.ModulatedPeriodReady = false;
            c.DmaState = StateIdle; c.NextWord = 0; c.NextWordReady = false; c.DmaFetchRequested = false; c.ActivePeriod = 0; c.ActivePeriodCycles = 0;
        }
        lock (_queueLock) _queueRead = _queueWrite = _queueCount = 0;
        _drcUpdateCounter = 0;
        UpdateEffectiveSampleRate();
        _lineCycleRemainder = 0; _cpuCycleRemainder = 0; _cyclesUntilNextEvent = 0; _clockRemainder = 0; _analogLeft = _analogRight = _filteredLeft = _filteredRight = 0; _dmacon = _adkcon = 0; _lineAudioDmaMask = 0; _clockedSinceLineEnd = false; _anyChannelActive = false;
    }
    public void SetFilterEnabled(bool enabled) => _filterEnabled = enabled;
    public void SetAnalogFilterEnabled(bool enabled) => _analogFilterEnabled = enabled;
    public AmigaPaulaSnapshot Capture()
    {
        short[] pending;
        int read, write, count;
        lock (_queueLock)
        {
            pending = _queue.ToArray();
            read = _queueRead;
            write = _queueWrite;
            count = _queueCount;
        }
        return new(_channels.Select(c => new AmigaPaulaChannelSnapshot(c.Location, c.Length, c.Period, c.Volume, c.Data, c.CurrentAddress, c.WordsLeft, c.PeriodRemainder, c.Sample, c.DmaActive, c.DataMode, c.DataPhase, c.CpuActive, c.ModulatedVolume, c.ModulatedPeriod, c.ModulatePeriodTurn, c.ModulatedVolumeReady, c.ModulatedPeriodReady, c.DmaState, c.NextWord, c.NextWordReady, c.DmaFetchRequested, c.ActivePeriod, c.ActivePeriodCycles)).ToArray(), _dmacon, _adkcon, _clockRemainder, pending, read, write, count, _filterEnabled, _filteredLeft, _filteredRight, _analogFilterEnabled, _analogLeft, _analogRight, _lineCycleRemainder);
    }
    public void Restore(AmigaPaulaSnapshot s)
    {
        _dmacon = s.Dmacon; _adkcon = s.Adkcon; _clockRemainder = s.ClockRemainder; _lineCycleRemainder = Math.Clamp(s.LineCycleRemainder, 0, AmigaProfile.CpuCyclesPerLine - 1);
        _filterEnabled = s.FilterEnabled; _filteredLeft = s.FilterLeft; _filteredRight = s.FilterRight; _analogFilterEnabled = s.AnalogFilterEnabled; _analogLeft = s.AnalogLeft; _analogRight = s.AnalogRight;
        Array.Copy(s.PendingAudio, _queue, Math.Min(s.PendingAudio.Length, _queue.Length));
        _queueRead = Math.Clamp(s.QueueRead, 0, _queue.Length - 1); _queueWrite = Math.Clamp(s.QueueWrite, 0, _queue.Length - 1); _queueCount = Math.Clamp(s.QueueCount, 0, QueueFrames);
        for (int i = 0; i < _channels.Length && i < s.Channels.Length; i++)
        {
            AmigaPaulaChannelSnapshot x = s.Channels[i]; Channel c = _channels[i];
            c.Location = x.Location; c.Length = x.Length; c.Period = x.Period; c.Volume = x.Volume; c.Data = x.Data; c.CurrentAddress = x.CurrentAddress; c.WordsLeft = x.WordsLeft; c.PeriodRemainder = x.PeriodRemainder;
            c.Sample = x.Sample; c.DmaActive = x.DmaActive; c.DataMode = x.DataMode; c.DataPhase = x.DataPhase; c.CpuActive = x.CpuActive;
            c.ModulatedVolume = x.ModulatedVolume; c.ModulatedPeriod = x.ModulatedPeriod; c.ModulatePeriodTurn = x.ModulatePeriodTurn; c.ModulatedVolumeReady = x.ModulatedVolumeReady; c.ModulatedPeriodReady = x.ModulatedPeriodReady;
            c.DmaState = x.DmaState; c.NextWord = x.NextWord; c.NextWordReady = x.NextWordReady; c.DmaFetchRequested = x.DmaFetchRequested; c.ActivePeriod = x.ActivePeriod; c.ActivePeriodCycles = x.ActivePeriodCycles;
            if (c.DmaActive && c.DmaState == StateIdle)
            {
                c.DmaState = c.DataPhase == 0 ? StatePlayHigh : StatePlayLow;
                c.ActivePeriod = c.Period;
                c.ActivePeriodCycles = ComputePeriodCycles(c, i, c.ActivePeriod);
                c.NextWordReady = false;
                c.DmaFetchRequested = true;
            }
            else if (c.DmaState is StatePlayHigh or StatePlayLow && c.ActivePeriodCycles <= 0)
            {
                c.ActivePeriod = c.ActivePeriod == 0 ? c.Period : c.ActivePeriod;
                c.ActivePeriodCycles = ComputePeriodCycles(c, i, c.ActivePeriod);
            }
        }
        _anyChannelActive =
            _channels[0].DmaState != StateIdle || _channels[0].CpuActive
            || _channels[1].DmaState != StateIdle || _channels[1].CpuActive
            || _channels[2].DmaState != StateIdle || _channels[2].CpuActive
            || _channels[3].DmaState != StateIdle || _channels[3].CpuActive;
        _lineAudioDmaMask = 0;
        _clockedSinceLineEnd = false;
        _cyclesUntilNextEvent = 0;
    }
}
