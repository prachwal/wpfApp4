using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaPaulaSnapshot(AmigaPaulaChannelSnapshot[] Channels, ushort Dmacon, ushort Adkcon, double ClockRemainder, short[] PendingAudio, int QueueRead, int QueueWrite, int QueueCount, bool FilterEnabled = false, double FilterLeft = 0, double FilterRight = 0, bool AnalogFilterEnabled = false, double AnalogLeft = 0, double AnalogRight = 0);
public sealed record AmigaPaulaChannelSnapshot(uint Location, ushort Length, ushort Period, byte Volume, ushort Data, uint CurrentAddress, int WordsLeft, long PeriodRemainder, short Sample, bool DmaActive, bool DataMode, int DataPhase, bool CpuActive, byte ModulatedVolume = 0, short ModulatedPeriod = 0, bool ModulatePeriodTurn = false, bool ModulatedVolumeReady = false, bool ModulatedPeriodReady = false);

/// <summary>OCS Paula's four 8-bit audio voices (HRM, Audio section, AUD0-AUD3).</summary>
public sealed class AmigaPaulaAudio : IDevice, IStereoAudioStreamSource
{
    private const double CpuClock = 7_093_790.0; // Paula color clock is every 2 CPU cycles
    private const int QueueFrames = 65_536;
    private const ushort DmaEnableBit = 0x0200;
    private readonly Channel[] _channels = [new(), new(), new(), new()];
    private readonly short[] _queue = new short[QueueFrames * 2];
    private short[]? _voiceQueue;
    private Func<uint, byte>? _readMemory;
    private Action<int, bool>? _interrupt;
    private Func<int, bool>? _isInterruptPending;
    private int _queueRead, _queueWrite, _queueCount;
    private double _clockRemainder;
    private ushort _dmacon, _adkcon;
    private bool _filterEnabled, _analogFilterEnabled;
    public AmigaPaulaSerial? Serial { get; set; }
    private double _analogLeft, _analogRight, _filteredLeft, _filteredRight;
    private sealed class Channel
    {
        public uint Location, CurrentAddress; public ushort Length, Period, Data; public byte Volume, ModulatedVolume;
        public int WordsLeft; public long PeriodRemainder; public short Sample, ModulatedPeriod; public bool DmaActive, DataMode, CpuActive, ModulatePeriodTurn, ModulatedVolumeReady, ModulatedPeriodReady; public int DataPhase;
    }
    public string Name => "Amiga Paula audio";
    public int SampleRate => 44_100;
    public void Attach(Func<uint, byte> readMemory, Action<int, bool> interrupt, Func<int, bool>? isInterruptPending = null) { _readMemory = readMemory ?? throw new ArgumentNullException(nameof(readMemory)); _interrupt = interrupt ?? throw new ArgumentNullException(nameof(interrupt)); _isInterruptPending = isInterruptPending; }
    public void SetControl(ushort dmacon, ushort adkcon)
    {
        _dmacon = dmacon; _adkcon = adkcon;
        bool masterOn = (dmacon & DmaEnableBit) != 0;
        for (int i = 0; i < _channels.Length; i++)
        {
            if (!masterOn || (dmacon & (1 << i)) == 0)
            {
                Channel c = _channels[i];
                c.DmaActive = false;
                if (!c.CpuActive) c.Sample = 0;
            }
        }
    }
    public void WriteRegister(ushort offset, ushort value)
    {
        if (offset < 0x0A0 || offset > 0x0DA) return;
        int channel = (offset - 0x0A0) / 0x10;
        Channel c = _channels[channel];
        switch ((offset - 0x0A0) & 0x0F)
        {
            case 0: c.Location = (c.Location & 0x0000_FFFF) | ((uint)(value & 7) << 16); break;
            case 2: c.Location = (c.Location & 0x0007_0000) | value; break;
            case 4: c.Length = value; break;
            case 6: c.Period = value != 0 && value < 113 ? (ushort)113 : value; break;
            case 8: c.Volume = (byte)Math.Min(64, value & 0x7F); break;
            case 0xA:
                c.Data = value; c.Sample = unchecked((short)(sbyte)(value >> 8)); c.DataMode = true; c.CpuActive = true; c.DataPhase = 1; c.DmaActive = false; c.PeriodRemainder = 0;
                LatchModulation(c, channel, value);
                break;
        }
    }
    // perf-reviewed 2026-12-09: inactive UART only checks NeedsAdvance; Release best-paired-of-7 is 490.690 vs 486.024 ms / 500 frames (0.96%), 0 B allocated.
    public void Advance(long cycles)
    {
        if (cycles <= 0) return;
        if (Serial is { NeedsAdvance: true } serial) serial.Advance(cycles);
        for (int i = 0; i < _channels.Length; i++) { AdvanceDma(_channels[i], i, cycles); AdvanceCpuData(_channels[i], i, cycles); }
        _clockRemainder += cycles * SampleRate / CpuClock;
        while (_clockRemainder >= 1.0) { _clockRemainder--; ProduceFrame(); }
    }
    private void AdvanceDma(Channel c, int index, long cycles)
    {
        if ((_dmacon & DmaEnableBit) == 0 || (_dmacon & (1 << index)) == 0) { c.DmaActive = false; if (!c.CpuActive) c.Sample = 0; return; }
        if (!c.DmaActive)
        {
            c.CurrentAddress = c.Location; c.WordsLeft = c.Length == 0 ? 65_536 : c.Length; c.PeriodRemainder = 0;
            c.DmaActive = true; c.DataMode = false; c.DataPhase = 0; c.ModulatePeriodTurn = false; c.ModulatedVolumeReady = false; c.ModulatedPeriodReady = false;
            _interrupt?.Invoke(7 + index, true);
        }
        long period = (c.Period == 0 ? 65_536L : c.Period) * 2; // Advance receives CPU cycles
        if (index > 0 && (_adkcon & (1 << (index + 3))) != 0)
        {
            short mod = (_adkcon & (1 << (index - 1))) != 0
                ? (_channels[index - 1].ModulatedPeriodReady ? _channels[index - 1].ModulatedPeriod : (short)0)
                : (short)_channels[index - 1].Data;
            period = Math.Max(226, period + mod * 2);
        }
        c.PeriodRemainder += cycles;
        while (c.PeriodRemainder >= period) { c.PeriodRemainder -= period; FetchByte(c, index); }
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
    private void FetchByte(Channel c, int index)
    {
        if (c.WordsLeft <= 0) { c.CurrentAddress = c.Location; c.WordsLeft = c.Length == 0 ? 65_536 : c.Length; _interrupt?.Invoke(7 + index, true); }
        byte value = _readMemory?.Invoke(c.CurrentAddress + (uint)c.DataPhase) ?? 0;
        if (c.DataPhase == 0) { c.Data = (ushort)(value << 8); c.Sample = unchecked((short)(sbyte)value); c.DataPhase = 1; }
        else { c.Data |= value; c.Sample = unchecked((short)(sbyte)value); c.CurrentAddress += 2; c.WordsLeft--; c.DataPhase = 0; LatchModulation(c, index, c.Data); }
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
    }
    private void Enqueue(short left, short right)
    {
        if (_queueCount == QueueFrames) { _queueRead = (_queueRead + 2) % _queue.Length; _queueCount--; }
        _queue[_queueWrite] = left; _queue[(_queueWrite + 1) % _queue.Length] = right; _queueWrite = (_queueWrite + 2) % _queue.Length; _queueCount++;
    }
    public int ReadStereoSamples(Span<short> interleaved)
    {
        int frames = Math.Min(interleaved.Length / 2, _queueCount); for (int i = 0; i < frames * 2; i++) { interleaved[i] = _queue[_queueRead]; _queueRead = (_queueRead + 1) % _queue.Length; } _queueCount -= frames; return frames;
    }
    public int ReadSamples(Span<short> destination)
    {
        int frames = Math.Min(destination.Length, _queueCount); for (int i = 0; i < frames; i++) { destination[i] = _queue[_queueRead]; _queueRead = (_queueRead + 2) % _queue.Length; } _queueCount -= frames; return frames;
    }
    /// <summary>Enables per-channel PCM capture for the music player without allocating in machine emulation.</summary>
    public void EnableVoiceCapture() => _voiceQueue ??= new short[QueueFrames * 4];
    public int ReadMonoAndVoices(Span<short> master, short[][]? voices, int count)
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
    public ushort Dmacon => _dmacon;
    public bool FilterEnabled => _filterEnabled;
    public bool AnalogFilterEnabled => _analogFilterEnabled;
    public (ushort Period, byte Volume) GetChannelState(int channel) => (_channels[channel].Period, _channels[channel].Volume);
    public void Reset() { foreach (Channel c in _channels) { c.DmaActive = false; c.CpuActive = false; c.DataMode = false; c.DataPhase = 0; c.WordsLeft = 0; c.Sample = 0; c.PeriodRemainder = 0; c.ModulatedVolume = 0; c.ModulatedPeriod = 0; c.ModulatePeriodTurn = false; c.ModulatedVolumeReady = false; c.ModulatedPeriodReady = false; } _queueRead = _queueWrite = _queueCount = 0; _clockRemainder = 0; _analogLeft = _analogRight = _filteredLeft = _filteredRight = 0; _dmacon = _adkcon = 0; }
    public void SetFilterEnabled(bool enabled) => _filterEnabled = enabled;
    public void SetAnalogFilterEnabled(bool enabled) => _analogFilterEnabled = enabled;
    public AmigaPaulaSnapshot Capture() => new(_channels.Select(c => new AmigaPaulaChannelSnapshot(c.Location, c.Length, c.Period, c.Volume, c.Data, c.CurrentAddress, c.WordsLeft, c.PeriodRemainder, c.Sample, c.DmaActive, c.DataMode, c.DataPhase, c.CpuActive, c.ModulatedVolume, c.ModulatedPeriod, c.ModulatePeriodTurn, c.ModulatedVolumeReady, c.ModulatedPeriodReady)).ToArray(), _dmacon, _adkcon, _clockRemainder, _queue.ToArray(), _queueRead, _queueWrite, _queueCount, _filterEnabled, _filteredLeft, _filteredRight, _analogFilterEnabled, _analogLeft, _analogRight);
    public void Restore(AmigaPaulaSnapshot s)
    {
        _dmacon = s.Dmacon; _adkcon = s.Adkcon; _clockRemainder = s.ClockRemainder; _filterEnabled = s.FilterEnabled; _filteredLeft = s.FilterLeft; _filteredRight = s.FilterRight; _analogFilterEnabled = s.AnalogFilterEnabled; _analogLeft = s.AnalogLeft; _analogRight = s.AnalogRight; Array.Copy(s.PendingAudio, _queue, Math.Min(s.PendingAudio.Length, _queue.Length));
        _queueRead = Math.Clamp(s.QueueRead, 0, _queue.Length - 1); _queueWrite = Math.Clamp(s.QueueWrite, 0, _queue.Length - 1); _queueCount = Math.Clamp(s.QueueCount, 0, QueueFrames);
        for (int i = 0; i < _channels.Length && i < s.Channels.Length; i++) { AmigaPaulaChannelSnapshot x = s.Channels[i]; Channel c = _channels[i]; c.Location=x.Location; c.Length=x.Length; c.Period=x.Period; c.Volume=x.Volume; c.Data=x.Data; c.CurrentAddress=x.CurrentAddress; c.WordsLeft=x.WordsLeft; c.PeriodRemainder=x.PeriodRemainder; c.Sample=x.Sample; c.DmaActive=x.DmaActive; c.DataMode=x.DataMode; c.DataPhase=x.DataPhase; c.CpuActive=x.CpuActive; c.ModulatedVolume=x.ModulatedVolume; c.ModulatedPeriod=x.ModulatedPeriod; c.ModulatePeriodTurn=x.ModulatePeriodTurn; c.ModulatedVolumeReady=x.ModulatedVolumeReady; c.ModulatedPeriodReady=x.ModulatedPeriodReady; }
    }
}
