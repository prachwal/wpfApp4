using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Trackers;

/// <summary>Moduły Pro Trackera 2.x (<c>.pt2</c>).</summary>
public sealed class Pt2Format : IMusicFormat
{
    public string Name => "Pro Tracker 2.x";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".pt2"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".pt2", StringComparison.OrdinalIgnoreCase)) return false;
        if (data.Length <= Pt2FrameSource.PositionsOffset) return false;
        var patterns = data[0x63] | data[0x64] << 8;
        return data[0] != 0 && data[1] != 0 && data[2] < data[1] && patterns < data.Length;
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        var source = new Pt2FrameSource(data);
        return TrackerFrameSourceBase.CreatePlayer(source, source.Title, "", Name, "");
    }
}

/// <summary>
/// Odtwarzacz modułu PT2 klatka po klatce: próbki 3-bajtowe (maski T/N, szum, przesunięcie tonu, amplituda), ornamenty, głośność kanału,
/// glissando, portamento, dodatek do szumu, zmiana tempa, obwiednia, pętla na pozycję z nagłówka.
/// Układ pliku i kody poleceń wg opisu formatu (ZXTune/AY_Emul); szczegóły glissanda i skali głośności są przybliżeniem oryginalnego odtwarzacza.
/// </summary>
public sealed class Pt2FrameSource : TrackerFrameSourceBase
{
    internal const int PositionsOffset = 0x83;
    private const int SamplesTable = 0x03;
    private const int OrnamentsTable = 0x43;

    private readonly int _initialDelay;
    private readonly int _positionCount;
    private readonly int _loopPosition;
    private readonly int _patternsPointer;
    private readonly Channel[] _channels = [new(), new(), new()];

    private int _delay;
    private int _delayCounter;
    private int _position;
    private int _noise;
    private int _envelopePeriod;
    private int _envelopeShape;

    public Pt2FrameSource(byte[] module) : base(module)
    {
        if (module.Length <= PositionsOffset) throw new MusicFormatException("Plik jest za krótki na moduł Pro Trackera 2.");
        _initialDelay = module[0];
        _positionCount = module[1];
        _loopPosition = module[2];
        _patternsPointer = Word(0x63);
        Title = Text(0x65, 30);
        if (_initialDelay == 0) throw new MusicFormatException("Uszkodzony moduł PT2: tempo 0.");
        if (_positionCount == 0) throw new MusicFormatException("Uszkodzony moduł PT2: pusta lista pozycji.");
        if (_loopPosition >= _positionCount) throw new MusicFormatException("Uszkodzony moduł PT2: pozycja pętli poza listą pozycji.");
        for (var i = 0; i < _positionCount; i++)
        {
            var pattern = Byte(PositionsOffset + i);
            for (var channel = 0; channel < 3; channel++)
            {
                if (Word(_patternsPointer + pattern * 6 + channel * 2) >= module.Length) throw new MusicFormatException($"Uszkodzony moduł PT2: wzorzec {pattern} wskazuje poza plik.");
            }
        }

        Reset();
    }

    public string Title { get; }

    protected override void Reset()
    {
        _delay = _initialDelay;
        _delayCounter = 1;
        _position = 0;
        _noise = 0;
        _envelopePeriod = 0;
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
            for (var i = 0; i < 3; i++)
            {
                var channel = _channels[i];
                channel.NoteSkipCounter = (channel.NoteSkipCounter - 1) & 0xFF;
                if (channel.NoteSkipCounter != 0) continue;
                if (i == 0 && Byte(channel.Address) == 0)
                {
                    if (++_position == _positionCount)
                    {
                        _position = _loopPosition;
                        OnLooped();
                    }

                    SetPatterns();
                }

                Interpret(channel);
            }

            _delayCounter = _delay;
        }

        var mixer = 0;
        foreach (var channel in _channels) ChangeRegisters(channel, ref mixer);

        WriteRegisters(
            registers,
            _channels[0].Ton, _channels[1].Ton, _channels[2].Ton,
            _noise,
            mixer,
            _channels[0].Amplitude, _channels[1].Amplitude, _channels[2].Amplitude,
            _envelopePeriod,
            _envelopeShape);
    }

    private void SetPatterns()
    {
        var pattern = Byte(PositionsOffset + _position);
        for (var i = 0; i < 3; i++) _channels[i].Address = Word(_patternsPointer + pattern * 6 + i * 2);
    }

    private void SetSample(Channel channel, int number)
    {
        var pointer = Word(SamplesTable + number * 2);
        channel.SampleLength = Byte(pointer);
        channel.SampleLoop = Byte(pointer + 1);
        channel.SamplePointer = pointer + 2;
    }

    private void SetOrnament(Channel channel, int number)
    {
        var pointer = Word(OrnamentsTable + number * 2);
        channel.OrnamentLength = Byte(pointer);
        channel.OrnamentLoop = Byte(pointer + 1);
        channel.OrnamentPointer = pointer + 2;
    }

    private void Interpret(Channel channel)
    {
        var portamentoStep = -1;
        var glissandoSet = false;
        while (true)
        {
            var command = Byte(channel.Address++);
            if (command >= 0xE1)
            {
                SetSample(channel, command - 0xE0);
            }
            else if (command == 0xE0)
            {
                channel.Enabled = false;
                channel.PositionInSample = 0;
                channel.PositionInOrnament = 0;
                channel.Sliding = 0;
                channel.Glissade = 0;
                channel.TargetNote = -1;
                break;
            }
            else if (command >= 0x80)
            {
                var previous = channel.Note;
                channel.Note = command - 0x80;
                channel.PositionInSample = 0;
                channel.PositionInOrnament = 0;
                channel.Sliding = 0;
                channel.Enabled = true;
                if (portamentoStep >= 0)
                {
                    var delta = TrackerTables.SoundTracker[channel.Note] - TrackerTables.SoundTracker[previous];
                    channel.TargetNote = channel.Note;
                    channel.Note = previous;
                    channel.Glissade = delta >= 0 ? portamentoStep : -portamentoStep;
                }
                else if (!glissandoSet)
                {
                    channel.Glissade = 0;
                    channel.TargetNote = -1;
                }

                break;
            }
            else if (command == 0x7F)
            {
                channel.EnvelopeEnabled = false;
            }
            else if (command >= 0x71)
            {
                _envelopeShape = command - 0x70;
                _envelopePeriod = Word(channel.Address);
                channel.Address += 2;
                channel.EnvelopeEnabled = true;
            }
            else if (command == 0x70)
            {
                break;
            }
            else if (command >= 0x60)
            {
                SetOrnament(channel, command - 0x60);
                channel.PositionInOrnament = 0;
            }
            else if (command >= 0x20)
            {
                channel.NotesToSkip = command - 0x20;
            }
            else if (command >= 0x10)
            {
                channel.Volume = command - 0x10;
            }
            else if (command == 0x0F)
            {
                _delay = Byte(channel.Address++);
            }
            else if (command == 0x0E)
            {
                channel.Glissade = (sbyte)Byte(channel.Address++);
                channel.TargetNote = -1;
                glissandoSet = true;
            }
            else if (command == 0x0D)
            {
                portamentoStep = Math.Abs((int)(sbyte)Byte(channel.Address));
                channel.Address += 3;
            }
            else if (command == 0x0C)
            {
                channel.Glissade = 0;
                channel.TargetNote = -1;
                glissandoSet = true;
            }
            else
            {
                channel.NoiseAdd = (sbyte)Byte(channel.Address++);
            }
        }

        channel.NoteSkipCounter = channel.NotesToSkip;
    }

    private void ChangeRegisters(Channel channel, ref int mixer)
    {
        if (channel.Enabled)
        {
            var line = channel.SamplePointer + channel.PositionInSample * 3;
            var b0 = Byte(line);
            var b1 = Byte(line + 1);
            var vibrato = (b1 & 0x0F) << 8 | Byte(line + 2);
            if ((b0 & 0x04) == 0) vibrato = -vibrato;

            var note = Math.Clamp(channel.Note + (sbyte)Byte(channel.OrnamentPointer + channel.PositionInOrnament), 0, 95);
            channel.Ton = (TrackerTables.SoundTracker[note] + channel.Sliding + vibrato) & 0xFFF;

            if (channel.Glissade != 0)
            {
                channel.Sliding = (short)(channel.Sliding + channel.Glissade);
                if (channel.TargetNote >= 0)
                {
                    var delta = TrackerTables.SoundTracker[channel.TargetNote] - TrackerTables.SoundTracker[channel.Note];
                    if ((channel.Glissade < 0 && channel.Sliding <= delta) || (channel.Glissade > 0 && channel.Sliding >= delta))
                    {
                        channel.Note = channel.TargetNote;
                        channel.TargetNote = -1;
                        channel.Sliding = 0;
                        channel.Glissade = 0;
                    }
                }
            }

            channel.Amplitude = TrackerTables.Volume35[channel.Volume * 16 + (b1 >> 4)] | (channel.EnvelopeEnabled ? 0x10 : 0);
            mixer |= (b0 & 0x02) << 2 | (b0 & 0x01) << 6;
            if ((b0 & 0x01) == 0) _noise = ((b0 >> 3) + channel.NoiseAdd) & 0x1F;

            if (++channel.PositionInSample >= channel.SampleLength) channel.PositionInSample = channel.SampleLoop;
            if (++channel.PositionInOrnament >= channel.OrnamentLength) channel.PositionInOrnament = channel.OrnamentLoop;
        }
        else
        {
            channel.Amplitude = 0;
        }

        mixer >>= 1;
    }

    private sealed class Channel
    {
        public int Address;
        public int SamplePointer;
        public int SampleLength;
        public int SampleLoop;
        public int OrnamentPointer;
        public int OrnamentLength;
        public int OrnamentLoop;
        public int PositionInSample;
        public int PositionInOrnament;
        public int Volume;
        public int Note;
        public int TargetNote;
        public int NotesToSkip;
        public int NoteSkipCounter;
        public bool Enabled;
        public bool EnvelopeEnabled;
        public int Sliding;
        public int Glissade;
        public int NoiseAdd;
        public int Ton;
        public int Amplitude;

        public void Clear()
        {
            PositionInSample = 0;
            PositionInOrnament = 0;
            Volume = 15;
            Note = 0;
            TargetNote = -1;
            NotesToSkip = 1;
            NoteSkipCounter = 1;
            Enabled = false;
            EnvelopeEnabled = false;
            Sliding = 0;
            Glissade = 0;
            NoiseAdd = 0;
            Ton = 0;
            Amplitude = 0;
        }
    }
}
