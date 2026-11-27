using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Trackers;

/// <summary>Moduły Pro Trackera 3.x i Vortex Trackera II (<c>.pt3</c>).</summary>
public sealed class Pt3Format : IMusicFormat
{
    public string Name => "Pro Tracker 3.x";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".pt3"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) =>
        data.Length > Pt3FrameSource.PositionsOffset && Pt3FrameSource.HasSignature(data);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        var source = new Pt3FrameSource(data);
        var details = $"wersja 3.{source.Version}, tablica nut {source.NoteTable}" + (source.IsTurboSound ? "; Turbo Sound: odtwarzany jest tylko pierwszy moduł (jeden układ AY)" : "");
        return TrackerFrameSourceBase.CreatePlayer(source, source.Title, source.Author, Name, details);
    }
}

/// <summary>
/// Odtwarzacz modułu PT3 klatka po klatce — przeniesienie odtwarzacza Vortex Trackera II / AY_Emul (PT3_PatternInterpreter, PT3_ChangeRegisters):
/// próbki (ton, szum, obwiednia, akumulacja), ornamenty, glissando, portamento, vibrato (on/off), przesuw obwiedni, zmiana tempa.
/// Arytmetyka 8/16-bitowa jak w oryginale (przepełnienia celowo zachowane).
/// </summary>
public sealed class Pt3FrameSource : TrackerFrameSourceBase
{
    internal const int PositionsOffset = 0xC9;
    private const int SamplesTable = 0x69;
    private const int OrnamentsTable = 0xA9;

    private readonly int _initialDelay;
    private readonly int _positionCount;
    private readonly int _loopPosition;
    private readonly int _patternsPointer;
    private readonly ushort[] _notes;
    private readonly byte[] _volumes;
    private readonly Channel[] _channels = [new(), new(), new()];

    private int _delay;
    private int _delayCounter;
    private int _position;
    private int _noiseBase;
    private int _addToNoise;
    private int _envelopeBase;
    private int _envelopeShape;
    private int _envelopeDelay;
    private int _currentEnvelopeDelay;
    private int _envelopeSlideAdd;
    private int _currentEnvelopeSlide;

    public Pt3FrameSource(byte[] module) : base(module)
    {
        if (module.Length <= PositionsOffset) throw new MusicFormatException("Plik jest za krótki na moduł Pro Trackera 3.");
        if (!HasSignature(module)) throw new MusicFormatException("Brak sygnatury „ProTracker 3.” / „Vortex Tracker II” — to nie jest moduł PT3.");

        Version = module[0] == 'P' && module[13] is >= (byte)'0' and <= (byte)'9' ? module[13] - '0' : 6;
        Title = Text(0x1E, 32);
        Author = Text(0x42, 32);
        NoteTable = module[0x63];
        _initialDelay = module[0x64];
        _positionCount = module[0x65];
        _loopPosition = module[0x66];
        _patternsPointer = Word(0x67);
        IsTurboSound = module.Length > 4 && module.AsSpan(module.Length - 4).SequenceEqual("02TS"u8);

        if (_initialDelay == 0) throw new MusicFormatException("Uszkodzony moduł PT3: tempo 0.");
        if (_positionCount == 0) throw new MusicFormatException("Uszkodzony moduł PT3: pusta lista pozycji.");
        if (_loopPosition >= _positionCount) throw new MusicFormatException("Uszkodzony moduł PT3: pozycja pętli poza listą pozycji.");
        for (var i = 0; i < _positionCount; i++)
        {
            var entry = Byte(PositionsOffset + i);
            if (entry % 3 != 0) throw new MusicFormatException($"Uszkodzony moduł PT3: niepoprawny wpis pozycji {i}.");
            for (var channel = 0; channel < 3; channel++)
            {
                if (Word(_patternsPointer + entry * 2 + channel * 2) >= module.Length) throw new MusicFormatException($"Uszkodzony moduł PT3: wzorzec {entry / 3} wskazuje poza plik.");
            }
        }

        _notes = NoteTable switch
        {
            0 => Version <= 3 ? TrackerTables.ProTracker33 : TrackerTables.ProTracker34,
            1 => TrackerTables.SoundTracker,
            2 => Version <= 3 ? TrackerTables.Asm33 : TrackerTables.Asm34,
            _ => TrackerTables.Real,
        };
        _volumes = Version <= 4 ? TrackerTables.Volume33 : TrackerTables.Volume35;
        Reset();
    }

    public string Title { get; }

    public string Author { get; }

    /// <summary>Podwersja PT3 (cyfra po „3.”); Vortex Tracker = 6.</summary>
    public int Version { get; }

    /// <summary>Numer tablicy nut z nagłówka: 0 Pro Tracker, 1 Sound Tracker, 2 ASM, 3 Real.</summary>
    public int NoteTable { get; }

    /// <summary>Plik zawiera dwa moduły Turbo Sound (stopka „02TS”).</summary>
    public bool IsTurboSound { get; }

    internal static bool HasSignature(ReadOnlySpan<byte> data) =>
        data.StartsWith("ProTracker 3."u8) || data.StartsWith("Vortex Tracker II"u8);

    /// <summary>Okres tonu nuty 0…95 wg tablicy z nagłówka i wersji.</summary>
    public int NotePeriod(int note) => _notes[Math.Clamp(note, 0, 95)];

    protected override void Reset()
    {
        _delay = _initialDelay;
        _delayCounter = 1;
        _position = 0;
        _noiseBase = 0;
        _addToNoise = 0;
        _envelopeBase = 0;
        _envelopeDelay = 0;
        _currentEnvelopeDelay = 0;
        _envelopeSlideAdd = 0;
        _currentEnvelopeSlide = 0;
        foreach (var channel in _channels)
        {
            channel.Clear();
            SetOrnament(channel, 0);
            SetSample(channel, 1);
        }

        SetPatterns();
    }

    protected override void PlayFrame(Span<byte> registers)
    {
        _envelopeShape = -1;
        _delayCounter = (_delayCounter - 1) & 0xFF;
        if (_delayCounter == 0)
        {
            var a = _channels[0];
            a.NoteSkipCounter = (a.NoteSkipCounter - 1) & 0xFF;
            if (a.NoteSkipCounter == 0)
            {
                if (Byte(a.Address) == 0)
                {
                    if (++_position == _positionCount)
                    {
                        _position = _loopPosition;
                        OnLooped();
                    }

                    SetPatterns();
                    _noiseBase = 0;
                }

                Interpret(a);
            }

            for (var i = 1; i < 3; i++)
            {
                var channel = _channels[i];
                channel.NoteSkipCounter = (channel.NoteSkipCounter - 1) & 0xFF;
                if (channel.NoteSkipCounter == 0) Interpret(channel);
            }

            _delayCounter = _delay;
        }

        var addToEnvelope = 0;
        var mixer = 0;
        foreach (var channel in _channels) ChangeRegisters(channel, ref addToEnvelope, ref mixer);

        WriteRegisters(
            registers,
            _channels[0].Ton, _channels[1].Ton, _channels[2].Ton,
            _noiseBase + _addToNoise,
            mixer,
            _channels[0].Amplitude, _channels[1].Amplitude, _channels[2].Amplitude,
            (_envelopeBase + (sbyte)addToEnvelope + _currentEnvelopeSlide) & 0xFFFF,
            _envelopeShape);

        if (_currentEnvelopeDelay > 0 && --_currentEnvelopeDelay == 0)
        {
            _currentEnvelopeDelay = _envelopeDelay;
            _currentEnvelopeSlide = (short)(_currentEnvelopeSlide + _envelopeSlideAdd);
        }
    }

    private void SetPatterns()
    {
        var entry = Byte(PositionsOffset + _position);
        for (var i = 0; i < 3; i++) _channels[i].Address = Word(_patternsPointer + entry * 2 + i * 2);
    }

    private void SetOrnament(Channel channel, int number)
    {
        var pointer = Word(OrnamentsTable + number * 2);
        channel.OrnamentLoop = Byte(pointer);
        channel.OrnamentLength = Byte(pointer + 1);
        channel.OrnamentPointer = pointer + 2;
    }

    private void SetSample(Channel channel, int number)
    {
        var pointer = Word(SamplesTable + number * 2);
        channel.SampleLoop = Byte(pointer);
        channel.SampleLength = Byte(pointer + 1);
        channel.SamplePointer = pointer + 2;
    }

    private void Interpret(Channel channel)
    {
        var previousNote = channel.Note;
        var previousSliding = channel.CurrentTonSliding;
        int counter = 0, flag1 = 0, flag2 = 0, flag3 = 0, flag4 = 0, flag5 = 0, flag8 = 0, flag9 = 0;
        var quit = false;
        do
        {
            var command = Byte(channel.Address);
            switch (command)
            {
                case >= 0xF0:
                    SetOrnament(channel, command - 0xF0);
                    channel.Address++;
                    SetSample(channel, Byte(channel.Address) / 2);
                    channel.EnvelopeEnabled = false;
                    channel.PositionInOrnament = 0;
                    break;
                case >= 0xD1:
                    SetSample(channel, command - 0xD0);
                    break;
                case 0xD0:
                    quit = true;
                    break;
                case >= 0xC1:
                    channel.Volume = command - 0xC0;
                    break;
                case 0xC0:
                    channel.ResetNote();
                    channel.Enabled = false;
                    quit = true;
                    break;
                case >= 0xB2:
                    channel.EnvelopeEnabled = true;
                    _envelopeShape = command - 0xB1;
                    _envelopeBase = Byte(channel.Address + 1) << 8 | Byte(channel.Address + 2);
                    channel.Address += 2;
                    channel.PositionInOrnament = 0;
                    _currentEnvelopeSlide = 0;
                    _currentEnvelopeDelay = 0;
                    break;
                case 0xB1:
                    channel.Address++;
                    channel.NotesToSkip = Byte(channel.Address);
                    break;
                case 0xB0:
                    channel.EnvelopeEnabled = false;
                    channel.PositionInOrnament = 0;
                    break;
                case >= 0x50:
                    channel.Note = command - 0x50;
                    channel.ResetNote();
                    channel.Enabled = true;
                    quit = true;
                    break;
                case >= 0x40:
                    SetOrnament(channel, command - 0x40);
                    channel.PositionInOrnament = 0;
                    break;
                case >= 0x20:
                    _noiseBase = command - 0x20;
                    break;
                case >= 0x10:
                    if (command == 0x10)
                    {
                        channel.EnvelopeEnabled = false;
                    }
                    else
                    {
                        _envelopeShape = command - 0x10;
                        _envelopeBase = Byte(channel.Address + 1) << 8 | Byte(channel.Address + 2);
                        channel.Address += 2;
                        channel.EnvelopeEnabled = true;
                        _currentEnvelopeSlide = 0;
                        _currentEnvelopeDelay = 0;
                    }

                    channel.Address++;
                    SetSample(channel, Byte(channel.Address) / 2);
                    channel.PositionInOrnament = 0;
                    break;
                case 9: flag9 = ++counter; break;
                case 8: flag8 = ++counter; break;
                case 5: flag5 = ++counter; break;
                case 4: flag4 = ++counter; break;
                case 3: flag3 = ++counter; break;
                case 2: flag2 = ++counter; break;
                case 1: flag1 = ++counter; break;
                default: break; // 0x00, 0x06, 0x07, 0x0A…0x0F: bez działania
            }

            channel.Address++;
        }
        while (!quit);

        // Parametry efektów leżą za nutą, w kolejności odwrotnej do kodów efektów.
        for (; counter > 0; counter--)
        {
            if (counter == flag1)
            {
                channel.TonSlideDelay = Byte(channel.Address);
                channel.TonSlideCount = channel.TonSlideDelay;
                channel.TonSlideStep = (short)Word(channel.Address + 1);
                channel.Address += 3;
                channel.SimpleGlissando = true;
                channel.CurrentOnOff = 0;
                if (channel.TonSlideCount == 0 && Version >= 7) channel.TonSlideCount++;
            }
            else if (counter == flag2)
            {
                channel.SimpleGlissando = false;
                channel.CurrentOnOff = 0;
                channel.TonSlideDelay = Byte(channel.Address);
                channel.TonSlideCount = channel.TonSlideDelay;
                var step = Math.Abs((int)(short)Word(channel.Address + 3));
                channel.Address += 5;
                channel.TonDelta = NotePeriod(channel.Note) - NotePeriod(previousNote);
                channel.SlideToNote = channel.Note;
                channel.Note = previousNote;
                if (Version >= 6) channel.CurrentTonSliding = previousSliding;
                channel.TonSlideStep = channel.TonDelta - channel.CurrentTonSliding < 0 ? -step : step;
            }
            else if (counter == flag3)
            {
                channel.PositionInSample = Byte(channel.Address++);
            }
            else if (counter == flag4)
            {
                channel.PositionInOrnament = Byte(channel.Address++);
            }
            else if (counter == flag5)
            {
                channel.OnOffDelay = Byte(channel.Address);
                channel.OffOnDelay = Byte(channel.Address + 1);
                channel.Address += 2;
                channel.CurrentOnOff = channel.OnOffDelay;
                channel.TonSlideCount = 0;
                channel.CurrentTonSliding = 0;
            }
            else if (counter == flag8)
            {
                _envelopeDelay = Byte(channel.Address);
                _currentEnvelopeDelay = _envelopeDelay;
                _envelopeSlideAdd = (short)Word(channel.Address + 1);
                channel.Address += 3;
            }
            else if (counter == flag9)
            {
                _delay = Byte(channel.Address++);
            }
        }

        channel.NoteSkipCounter = channel.NotesToSkip;
    }

    private void ChangeRegisters(Channel channel, ref int addToEnvelope, ref int mixer)
    {
        if (channel.Enabled)
        {
            var line = channel.SamplePointer + channel.PositionInSample * 4;
            var b0 = Byte(line);
            var b1 = Byte(line + 1);
            var ton = (Word(line + 2) + channel.TonAccumulator) & 0xFFFF;
            if ((b1 & 0x40) != 0) channel.TonAccumulator = ton;

            var note = (byte)(channel.Note + Byte(channel.OrnamentPointer + channel.PositionInOrnament));
            if ((sbyte)note < 0) note = 0;
            else if (note > 95) note = 95;
            channel.Ton = (ton + channel.CurrentTonSliding + _notes[note]) & 0xFFF;

            if (channel.TonSlideCount > 0 && --channel.TonSlideCount == 0)
            {
                channel.CurrentTonSliding = (short)(channel.CurrentTonSliding + channel.TonSlideStep);
                channel.TonSlideCount = channel.TonSlideDelay;
                if (!channel.SimpleGlissando
                    && ((channel.TonSlideStep < 0 && channel.CurrentTonSliding <= channel.TonDelta) || (channel.TonSlideStep >= 0 && channel.CurrentTonSliding >= channel.TonDelta)))
                {
                    channel.Note = channel.SlideToNote;
                    channel.TonSlideCount = 0;
                    channel.CurrentTonSliding = 0;
                }
            }

            if ((b0 & 0x80) != 0)
            {
                if ((b0 & 0x40) != 0)
                {
                    if (channel.CurrentAmplitudeSliding < 15) channel.CurrentAmplitudeSliding++;
                }
                else if (channel.CurrentAmplitudeSliding > -15)
                {
                    channel.CurrentAmplitudeSliding--;
                }
            }

            var amplitude = Math.Clamp((b1 & 0x0F) + channel.CurrentAmplitudeSliding, 0, 15);
            amplitude = _volumes[channel.Volume * 16 + amplitude];
            if ((b0 & 1) == 0 && channel.EnvelopeEnabled) amplitude |= 0x10;
            channel.Amplitude = amplitude;

            if ((b1 & 0x80) != 0)
            {
                var offset = (sbyte)((((b0 & 0x20) != 0 ? (b0 >> 1) | 0xF0 : (b0 >> 1) & 0x0F) + channel.CurrentEnvelopeSliding) & 0xFF);
                if ((b1 & 0x20) != 0) channel.CurrentEnvelopeSliding = offset;
                addToEnvelope = (sbyte)((addToEnvelope + offset) & 0xFF);
            }
            else
            {
                _addToNoise = ((b0 >> 1) + channel.CurrentNoiseSliding) & 0xFF;
                if ((b1 & 0x20) != 0) channel.CurrentNoiseSliding = _addToNoise;
            }

            mixer |= (b1 >> 1) & 0x48;
            if (++channel.PositionInSample >= channel.SampleLength) channel.PositionInSample = channel.SampleLoop;
            if (++channel.PositionInOrnament >= channel.OrnamentLength) channel.PositionInOrnament = channel.OrnamentLoop;
        }
        else
        {
            channel.Amplitude = 0;
        }

        mixer >>= 1;
        if (channel.CurrentOnOff > 0 && --channel.CurrentOnOff == 0)
        {
            channel.Enabled = !channel.Enabled;
            channel.CurrentOnOff = channel.Enabled ? channel.OnOffDelay : channel.OffOnDelay;
        }
    }

    private sealed class Channel
    {
        public int Address;
        public int SamplePointer;
        public int SampleLoop;
        public int SampleLength;
        public int OrnamentPointer;
        public int OrnamentLoop;
        public int OrnamentLength;
        public int PositionInSample;
        public int PositionInOrnament;
        public int Volume;
        public int Note;
        public int SlideToNote;
        public int NotesToSkip;
        public int NoteSkipCounter;
        public bool Enabled;
        public bool EnvelopeEnabled;
        public bool SimpleGlissando;
        public int Ton;
        public int Amplitude;
        public int TonAccumulator;
        public int CurrentAmplitudeSliding;
        public int CurrentNoiseSliding;
        public int CurrentEnvelopeSliding;
        public int TonSlideCount;
        public int TonSlideDelay;
        public int TonSlideStep;
        public int TonDelta;
        public int CurrentTonSliding;
        public int CurrentOnOff;
        public int OnOffDelay;
        public int OffOnDelay;

        public void ResetNote()
        {
            PositionInSample = 0;
            PositionInOrnament = 0;
            CurrentAmplitudeSliding = 0;
            CurrentNoiseSliding = 0;
            CurrentEnvelopeSliding = 0;
            TonSlideCount = 0;
            CurrentTonSliding = 0;
            TonAccumulator = 0;
            CurrentOnOff = 0;
        }

        public void Clear()
        {
            ResetNote();
            Note = 0;
            SlideToNote = 0;
            Volume = 15;
            NotesToSkip = 1;
            NoteSkipCounter = 1;
            Enabled = false;
            EnvelopeEnabled = false;
            SimpleGlissando = false;
            Ton = 0;
            Amplitude = 0;
            TonSlideDelay = 0;
            TonSlideStep = 0;
            TonDelta = 0;
            OnOffDelay = 0;
            OffOnDelay = 0;
        }
    }
}
