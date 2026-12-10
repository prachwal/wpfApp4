using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Paula;

/// <summary>Format Amiga MOD (4-kanałowe moduły ProTracker/NoiseTracker 31 próbek oraz SoundTracker 15 próbek).</summary>
public sealed class ModFormat : IMusicFormat
{
    public string Name => "Amiga MOD";

    public MusicChip Chip => MusicChip.Paula;

    public IReadOnlyList<string> Extensions { get; } = [".mod"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) => ModModule.Probe(data, fileName);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        var module = ModModule.Parse(data);
        return new ModPlayer(module);
    }
}

/// <summary>Odtwarzacz modułów Amiga MOD napędzany układem <see cref="AmigaPaulaAudio"/> z zegarem PAL (7,09379 MHz).</summary>
public sealed class ModPlayer : IMusicPlayer, IChipRevisionSelectable
{
    private const double CpuClock = 7_093_790.0;
    private const int OutputRate = 44_100;
    private const int DefaultSpeed = 6;
    private const int DefaultBpm = 125;
    private const int VoiceScratchSize = 4096;
    private const double MaxMeasureSeconds = 30.0 * 60.0;

    private static readonly string[] Voices = ["AUD0 (L)", "AUD1 (P)", "AUD2 (P)", "AUD3 (L)"];

    private sealed class ChannelState
    {
        public byte SampleIndex;
        public byte Finetune;
        public byte Volume;
        public ushort Period;
        public ushort PortaTarget;
        public byte PortaSpeed;
        public byte VibratoSpeed;
        public byte VibratoDepth;
        public byte VibratoPos;
        public byte VibratoWaveform;
        public byte TremoloSpeed;
        public byte TremoloDepth;
        public byte TremoloPos;
        public byte TremoloWaveform;
        public int SampleOffset;
        public int PatternLoopRow;
        public int PatternLoopCount;
        public bool NoteDelayPending;
        public int NoteDelayTicks;
        public ModCell CurrentCell;

        public void Reset()
        {
            SampleIndex = 0;
            Finetune = 0;
            Volume = 0;
            Period = 0;
            PortaTarget = 0;
            PortaSpeed = 0;
            VibratoSpeed = 0;
            VibratoDepth = 0;
            VibratoPos = 0;
            VibratoWaveform = 0;
            TremoloSpeed = 0;
            TremoloDepth = 0;
            TremoloPos = 0;
            TremoloWaveform = 0;
            SampleOffset = 0;
            PatternLoopRow = 0;
            PatternLoopCount = 0;
            NoteDelayPending = false;
            NoteDelayTicks = 0;
            CurrentCell = default;
        }
    }

    private readonly ModModule _module;
    private readonly AmigaPaulaAudio _paula = new();
    private readonly ChannelState[] _channels = [new(), new(), new(), new()];
    private short[][]? _voiceScratch;

    private ushort _dmacon = 0x0200;
    private bool _songFilterEnabled;
    private int _orderPos;
    private int _row;
    private int _tick;
    private int _speed = DefaultSpeed;
    private int _bpm = DefaultBpm;
    private int _patternDelay;
    private bool _inPatternDelay;
    private bool _hasJump;
    private bool _hasBreak;
    private int _jumpOrder;
    private int _jumpRow;
    private bool _isPatternLoopJump;
    private int _patternLoopTargetRow;
    private double _cyclesUntilTick;
    private double _sampleCycleBudget;
    private long _renderedSamples;

    internal ModPlayer(ModModule module)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _paula.Attach(ReadChipRam, static (_, _) => { });

        TimeSpan? duration = MeasureDuration();
        int activeSamples = 0;
        for (int i = 1; i < _module.Samples.Length; i++)
        {
            if (_module.Samples[i].LengthBytes > 0) activeSamples++;
        }

        string format = _module.Is15Sample ? "SoundTracker (15)" : $"Amiga MOD ({_module.Tag})";
        string details = $"{_module.PatternCount} wz., {_module.SongLength} poz., {activeSamples} pr.";
        Info = new MusicInfo(_module.Title, "", "", format, MusicChip.Paula, 1, 1, duration, Details: details);
        Restart();
    }

    public MusicInfo Info { get; }

    public int SampleRate => OutputRate;

    public IReadOnlyList<string> VoiceNames => Voices;

    public int CurrentSong => 1;

    public TimeSpan Position => TimeSpan.FromSeconds((double)_renderedSamples / OutputRate);

    public bool Ended => false;

    public IReadOnlyList<string> AvailableChipRevisions => PaulaRevision.Available;

    public string SelectedChipRevision { get; private set; } = PaulaRevision.Auto;

    public void SelectChipRevision(string revision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revision);
        SelectedChipRevision = revision;
        ApplyFilter();
    }

    public void SelectSong(int song)
    {
        if (song != 1) throw new ArgumentOutOfRangeException(nameof(song), "Moduł MOD ma jeden utwór.");
        Restart();
    }

    public void Restart()
    {
        _paula.Reset();
        _paula.EnableVoiceCapture();
        _dmacon = 0x0200;
        _paula.SetControl(_dmacon, 0);
        _songFilterEnabled = false;
        ApplyFilter();

        foreach (ChannelState ch in _channels) ch.Reset();
        _orderPos = 0;
        _row = 0;
        _tick = 0;
        _speed = DefaultSpeed;
        _bpm = DefaultBpm;
        _patternDelay = 0;
        _inPatternDelay = false;
        _hasJump = false;
        _hasBreak = false;
        _jumpOrder = 0;
        _jumpRow = 0;
        _isPatternLoopJump = false;
        _patternLoopTargetRow = 0;
        _cyclesUntilTick = 0;
        _sampleCycleBudget = 0;
        _renderedSamples = 0;
    }

    public void Render(short[] master, short[][]? voices, int count)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, master.Length);

        if (voices is not null)
        {
            for (int ch = 0; ch < 4 && ch < voices.Length; ch++)
            {
                ArgumentNullException.ThrowIfNull(voices[ch]);
                ArgumentOutOfRangeException.ThrowIfGreaterThan(count, voices[ch].Length);
            }
        }

        int done = 0;
        while (done < count)
        {
            int remaining = count - done;
            int chunk = voices is not null ? Math.Min(remaining, VoiceScratchSize) : remaining;
            int got = ReadFromPaula(master.AsSpan(done, chunk), voices, done, chunk);
            if (got > 0)
            {
                done += got;
                _renderedSamples += got;
                continue;
            }

            // Krokujemy układ Paula po ~1 próbce wyjściowej (ok. 161 cykli CPU), aby ProduceFrame nie gubił przebiegu między tikami.
            _sampleCycleBudget += CpuClock / OutputRate;
            long stepCycles = (long)_sampleCycleBudget;
            _sampleCycleBudget -= stepCycles;

            while (stepCycles > 0)
            {
                if (_cyclesUntilTick <= 0)
                {
                    long triggerCycles = StepTick(dryRun: false, visited: null, out _);
                    _cyclesUntilTick += CpuClock * 2.5 / _bpm;
                    if (triggerCycles > 0)
                    {
                        _cyclesUntilTick -= triggerCycles;
                        stepCycles = Math.Max(0, stepCycles - triggerCycles);
                        if (stepCycles == 0) break;
                    }
                }

                long slice = Math.Min(stepCycles, Math.Max(1L, (long)Math.Floor(_cyclesUntilTick)));
                _paula.Advance(slice);
                _cyclesUntilTick -= slice;
                stepCycles -= slice;
            }
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => PaulaRevision.ReadRegisters(_paula);

    public void Dispose() { }

    /// <summary>Wykonuje suchy bieg utworu do pierwszego zapętlenia (limit 30 min), po czym przywraca stan początkowy.</summary>
    internal TimeSpan? MeasureDuration()
    {
        Restart();
        bool[] visited = new bool[128 * ModModule.RowsPerPattern];
        double totalSeconds = 0;
        TimeSpan? duration = null;

        while (totalSeconds < MaxMeasureSeconds)
        {
            totalSeconds += 2.5 / _bpm;
            if (StepTickDryRun(visited))
            {
                duration = TimeSpan.FromSeconds(totalSeconds);
                break;
            }
        }

        Restart();
        return duration;
    }

    private byte ReadChipRam(uint address) =>
        address < (uint)_module.ChipRam.Length ? _module.ChipRam[address] : (byte)0;

    private int ReadFromPaula(Span<short> masterSpan, short[][]? voices, int voiceOffset, int maxFrames)
    {
        if (voices is null)
        {
            return _paula.ReadMonoAndVoices(masterSpan, null, maxFrames);
        }

        _voiceScratch ??= [new short[VoiceScratchSize], new short[VoiceScratchSize], new short[VoiceScratchSize], new short[VoiceScratchSize]];
        int got = _paula.ReadMonoAndVoices(masterSpan, _voiceScratch, maxFrames);
        if (got > 0)
        {
            for (int ch = 0; ch < 4 && ch < voices.Length; ch++)
            {
                _voiceScratch[ch].AsSpan(0, got).CopyTo(voices[ch].AsSpan(voiceOffset, got));
            }
        }

        return got;
    }

    private void ApplyFilter() => _paula.SetFilterEnabled(PaulaRevision.ResolveFilter(SelectedChipRevision, _songFilterEnabled));

    private bool StepTickDryRun(bool[] visited)
    {
        StepTick(dryRun: true, visited, out bool looped);
        return looped;
    }

    private long StepTick(bool dryRun, bool[]? visited, out bool looped)
    {
        looped = false;
        long triggerCyclesUsed = 0;

        byte triggerMask = 0;
        byte sampleOffsetMask = 0;

        if (_tick == 0)
        {
            if (!_inPatternDelay)
            {
                if (dryRun && visited is not null)
                {
                    visited[_orderPos * ModModule.RowsPerPattern + _row] = true;
                }

                _hasJump = false;
                _hasBreak = false;
                _isPatternLoopJump = false;

                int pattern = _module.OrderTable[_orderPos];
                for (int ch = 0; ch < ModModule.Channels; ch++)
                {
                    ChannelState state = _channels[ch];
                    ModCell cell = _module.GetCell(pattern, _row, ch);
                    state.CurrentCell = cell;
                    state.NoteDelayPending = false;

                    bool isTonePorta = cell.Effect is 3 or 5;
                    bool isNoteDelay = cell.Effect == 0xE && (cell.Param >> 4) == 0xD && (cell.Param & 0x0F) > 0;

                    if (cell.Effect == 9)
                    {
                        if (cell.Param != 0) state.SampleOffset = cell.Param * 256;
                        sampleOffsetMask |= (byte)(1 << ch);
                    }

                    if (isNoteDelay)
                    {
                        state.NoteDelayTicks = cell.Param & 0x0F;
                        state.NoteDelayPending = true;
                    }
                    else
                    {
                        TriggerOrUpdateNote(ch, state, cell, isTonePorta, ref triggerMask);
                    }

                    ApplyTickZeroEffect(ch, state, cell, isTonePorta, dryRun);
                }
            }
        }
        else
        {
            for (int ch = 0; ch < ModModule.Channels; ch++)
            {
                ChannelState state = _channels[ch];
                ModCell cell = state.CurrentCell;

                if (state.NoteDelayPending && _tick == state.NoteDelayTicks)
                {
                    state.NoteDelayPending = false;
                    bool isTonePorta = cell.Effect is 3 or 5;
                    if (cell.Effect == 9) sampleOffsetMask |= (byte)(1 << ch);
                    TriggerOrUpdateNote(ch, state, cell, isTonePorta, ref triggerMask);
                }

                ApplyContinuousEffect(ch, state, cell, ref triggerMask);
            }
        }

        if (!dryRun)
        {
            triggerCyclesUsed = CommitToPaula(triggerMask, sampleOffsetMask);
        }

        _tick++;
        if (_tick >= _speed)
        {
            _tick = 0;
            if (_patternDelay > 0)
            {
                _patternDelay--;
                _inPatternDelay = true;
            }
            else
            {
                _inPatternDelay = false;
                if (_isPatternLoopJump)
                {
                    _row = _patternLoopTargetRow;
                    _isPatternLoopJump = false;
                }
                else if (_hasJump || _hasBreak)
                {
                    int nextOrder = _jumpOrder;
                    int nextRow = _jumpRow;
                    bool wrapped = nextOrder >= _module.SongLength;
                    if (wrapped) nextOrder = 0;

                    if (dryRun && (wrapped || (visited is not null && visited[nextOrder * ModModule.RowsPerPattern + nextRow])))
                    {
                        looped = true;
                        return triggerCyclesUsed;
                    }

                    _orderPos = nextOrder;
                    _row = nextRow;
                }
                else
                {
                    _row++;
                    if (_row >= ModModule.RowsPerPattern)
                    {
                        _row = 0;
                        _orderPos++;
                        if (_orderPos >= _module.SongLength)
                        {
                            _orderPos = 0;
                            if (dryRun)
                            {
                                looped = true;
                                return triggerCyclesUsed;
                            }
                        }
                    }
                }
            }
        }

        return triggerCyclesUsed;
    }

    private void TriggerOrUpdateNote(int ch, ChannelState state, ModCell cell, bool isTonePorta, ref byte triggerMask)
    {
        if (cell.Sample is > 0 and <= 31)
        {
            state.SampleIndex = cell.Sample;
            ModSample sample = _module.Samples[cell.Sample];
            state.Finetune = sample.Finetune;
            state.Volume = sample.Volume;
        }

        if (cell.Period == 0) return;

        ushort tuned = ModTables.ApplyFinetune(cell.Period, state.Finetune);
        if (isTonePorta)
        {
            state.PortaTarget = tuned;
        }
        else
        {
            state.Period = tuned;
            if ((state.VibratoWaveform & 4) == 0) state.VibratoPos = 0;
            if ((state.TremoloWaveform & 4) == 0) state.TremoloPos = 0;
            if (state.SampleIndex > 0) triggerMask |= (byte)(1 << ch);
        }
    }

    private void ApplyTickZeroEffect(int ch, ChannelState state, ModCell cell, bool isTonePorta, bool dryRun)
    {
        byte param = cell.Param;
        switch (cell.Effect)
        {
            case 3:
                if (param != 0) state.PortaSpeed = param;
                break;
            case 4:
                if ((param >> 4) != 0) state.VibratoSpeed = (byte)(param >> 4);
                if ((param & 0x0F) != 0) state.VibratoDepth = (byte)(param & 0x0F);
                break;
            case 7:
                if ((param >> 4) != 0) state.TremoloSpeed = (byte)(param >> 4);
                if ((param & 0x0F) != 0) state.TremoloDepth = (byte)(param & 0x0F);
                break;
            case 0xB:
                _hasJump = true;
                _jumpOrder = param < _module.SongLength ? param : 0;
                if (!_hasBreak) _jumpRow = 0;
                break;
            case 0xC:
                state.Volume = Math.Min((byte)64, param);
                break;
            case 0xD:
                int bcdRow = ((param >> 4) * 10) + (param & 0x0F);
                _hasBreak = true;
                _jumpRow = bcdRow < ModModule.RowsPerPattern ? bcdRow : 0;
                if (!_hasJump) _jumpOrder = _orderPos + 1;
                break;
            case 0xE:
                ApplyExtendedTickZero(ch, state, cell, isTonePorta, dryRun);
                break;
            case 0xF:
                if (param is > 0 and < 0x20) _speed = param;
                else if (param >= 0x20) _bpm = param;
                break;
        }
    }

    private void ApplyExtendedTickZero(int ch, ChannelState state, ModCell cell, bool isTonePorta, bool dryRun)
    {
        int sub = cell.Param >> 4;
        int val = cell.Param & 0x0F;
        switch (sub)
        {
            case 0x0:
                _songFilterEnabled = (val & 1) == 0;
                if (!dryRun) ApplyFilter();
                break;
            case 0x1:
                if (state.Period > 0) state.Period = (ushort)Math.Max(ModTables.MinPeriod, state.Period - val);
                break;
            case 0x2:
                if (state.Period > 0) state.Period = (ushort)Math.Min(ModTables.MaxPeriod, state.Period + val);
                break;
            case 0x4:
                state.VibratoWaveform = (byte)val;
                break;
            case 0x5:
                state.Finetune = (byte)val;
                if (cell.Period > 0 && !isTonePorta)
                {
                    state.Period = ModTables.ApplyFinetune(cell.Period, state.Finetune);
                }
                break;
            case 0x6:
                if (val == 0)
                {
                    state.PatternLoopRow = _row;
                }
                else
                {
                    if (state.PatternLoopCount == 0) state.PatternLoopCount = val;
                    else state.PatternLoopCount--;

                    if (state.PatternLoopCount > 0)
                    {
                        _isPatternLoopJump = true;
                        _patternLoopTargetRow = state.PatternLoopRow;
                    }
                }
                break;
            case 0x7:
                state.TremoloWaveform = (byte)val;
                break;
            case 0xA:
                state.Volume = (byte)Math.Min(64, state.Volume + val);
                break;
            case 0xB:
                state.Volume = (byte)Math.Max(0, state.Volume - val);
                break;
            case 0xC:
                if (val == 0) state.Volume = 0;
                break;
            case 0xE:
                if (!_inPatternDelay) _patternDelay = val;
                break;
        }
    }

    private void ApplyContinuousEffect(int ch, ChannelState state, ModCell cell, ref byte triggerMask)
    {
        byte param = cell.Param;
        switch (cell.Effect)
        {
            case 1:
                if (state.Period > 0) state.Period = (ushort)Math.Max(ModTables.MinPeriod, state.Period - param);
                break;
            case 2:
                if (state.Period > 0) state.Period = (ushort)Math.Min(ModTables.MaxPeriod, state.Period + param);
                break;
            case 3:
                DoTonePorta(state);
                break;
            case 4:
                state.VibratoPos = (byte)((state.VibratoPos + state.VibratoSpeed) & 63);
                break;
            case 5:
                DoTonePorta(state);
                DoVolumeSlide(state, param);
                break;
            case 6:
                state.VibratoPos = (byte)((state.VibratoPos + state.VibratoSpeed) & 63);
                DoVolumeSlide(state, param);
                break;
            case 7:
                state.TremoloPos = (byte)((state.TremoloPos + state.TremoloSpeed) & 63);
                break;
            case 0xA:
                DoVolumeSlide(state, param);
                break;
            case 0xE:
                int sub = param >> 4;
                int val = param & 0x0F;
                if (sub == 0x9 && val > 0 && _tick % val == 0 && state.SampleIndex > 0 && state.Period > 0)
                {
                    triggerMask |= (byte)(1 << ch);
                }
                else if (sub == 0xC && _tick == val)
                {
                    state.Volume = 0;
                }
                break;
        }
    }

    private static void DoTonePorta(ChannelState state)
    {
        if (state.PortaTarget == 0 || state.Period == 0 || state.PortaSpeed == 0) return;
        if (state.Period < state.PortaTarget)
        {
            state.Period = (ushort)Math.Min(state.PortaTarget, state.Period + state.PortaSpeed);
        }
        else if (state.Period > state.PortaTarget)
        {
            state.Period = (ushort)Math.Max(state.PortaTarget, state.Period - state.PortaSpeed);
        }
    }

    private static void DoVolumeSlide(ChannelState state, byte param)
    {
        int up = param >> 4;
        int down = param & 0x0F;
        if (up > 0) state.Volume = (byte)Math.Min(64, state.Volume + up);
        else if (down > 0) state.Volume = (byte)Math.Max(0, state.Volume - down);
    }

    private long CommitToPaula(byte triggerMask, byte sampleOffsetMask)
    {
        long cyclesUsed = 0;
        // Wyliczamy efektywne okresy i głośności (z uwzględnieniem arpeggio, wibrata i tremola).
        Span<ushort> effPeriods = stackalloc ushort[4];
        Span<byte> effVolumes = stackalloc byte[4];
        for (int ch = 0; ch < 4; ch++)
        {
            ChannelState state = _channels[ch];
            ushort per = state.Period;
            byte vol = state.Volume;
            ModCell cell = state.CurrentCell;

            if (per > 0)
            {
                if (cell.Effect == 0 && cell.Param != 0)
                {
                    int semi = (_tick % 3) switch
                    {
                        1 => cell.Param >> 4,
                        2 => cell.Param & 0x0F,
                        _ => 0,
                    };
                    if (semi > 0)
                    {
                        int baseIdx = ModTables.FindClosestNoteIndex(per);
                        per = ModTables.GetPeriod(state.Finetune, Math.Min(ModTables.NoteCount - 1, baseIdx + semi));
                    }
                }
                else if (cell.Effect is 4 or 6)
                {
                    int delta = ModTables.WaveformValue(state.VibratoWaveform, state.VibratoPos) * state.VibratoDepth >> 7;
                    per = (ushort)Math.Clamp(per + delta, ModTables.MinPeriod, ModTables.MaxPeriod);
                }
            }

            if (cell.Effect == 7)
            {
                int delta = ModTables.WaveformValue(state.TremoloWaveform, state.TremoloPos) * state.TremoloDepth >> 6;
                vol = (byte)Math.Clamp(vol + delta, 0, 64);
            }

            effPeriods[ch] = per;
            effVolumes[ch] = vol;
        }

        if (triggerMask != 0)
        {
            // 1. Wyłączamy bity DMA kanałów wyzwalanych i robimy krok 1 cyklu, aby AdvanceDma ustawił DmaActive = false.
            ushort offMask = (ushort)((_dmacon & ~triggerMask) | 0x0200);
            _paula.SetControl(offMask, 0);
            _paula.Advance(1);
            cyclesUsed += 1;

            byte activeTriggerMask = 0;
            for (int ch = 0; ch < 4; ch++)
            {
                if ((triggerMask & (1 << ch)) == 0) continue;

                ChannelState state = _channels[ch];
                ModSample sample = _module.Samples[state.SampleIndex];
                int offsetBytes = (sampleOffsetMask & (1 << ch)) != 0 ? state.SampleOffset : 0;
                int playableBytes = sample.LengthBytes - offsetBytes;
                if (playableBytes < 2) continue;

                uint startAddr = sample.ChipRamOffset + (uint)offsetBytes;
                ushort startWords = (ushort)(playableBytes / 2);

                WriteChannelLocation(ch, startAddr);
                _paula.WriteRegister((ushort)(0x0A4 + ch * 0x10), startWords);
                _paula.WriteRegister((ushort)(0x0A6 + ch * 0x10), effPeriods[ch]);
                _paula.WriteRegister((ushort)(0x0A8 + ch * 0x10), effVolumes[ch]);
                activeTriggerMask |= (byte)(1 << ch);
            }

            // 2. Włączamy bity DMA i robimy krok 2 cykli, aby Paula zatrzasnęła adres startowy i długość próbki.
            _dmacon = (ushort)(offMask | activeTriggerMask);
            _paula.SetControl(_dmacon, 0);
            _paula.Advance(2);
            cyclesUsed += 2;

            // 3. Zapisujemy wskaźniki pętli (lub ciszy pod adresem 0), które Paula przeładuje po końcu próby jednorazowej.
            for (int ch = 0; ch < 4; ch++)
            {
                if ((activeTriggerMask & (1 << ch)) == 0) continue;
                ModSample sample = _module.Samples[_channels[ch].SampleIndex];
                WriteChannelLocation(ch, sample.LoopStartOffset);
                _paula.WriteRegister((ushort)(0x0A4 + ch * 0x10), (ushort)(sample.LoopLengthBytes / 2));
            }
        }

        // Aktualizujemy bieżące rejestry okresu i głośności kanałów bez wyzwalania DMA.
        for (int ch = 0; ch < 4; ch++)
        {
            if ((triggerMask & (1 << ch)) != 0) continue;
            if (effPeriods[ch] > 0)
            {
                _paula.WriteRegister((ushort)(0x0A6 + ch * 0x10), effPeriods[ch]);
            }

            _paula.WriteRegister((ushort)(0x0A8 + ch * 0x10), effVolumes[ch]);
        }

        return cyclesUsed;
    }

    private void WriteChannelLocation(int ch, uint address)
    {
        ushort baseOff = (ushort)(0x0A0 + ch * 0x10);
        _paula.WriteRegister(baseOff, (ushort)((address >> 16) & 0x07));
        _paula.WriteRegister((ushort)(baseOff + 2), (ushort)(address & 0xFFFF));
    }
}
