using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Trackers;

/// <summary>Skompilowane moduły Sound Trackera (<c>.stc</c>).</summary>
public sealed class StcFormat : IMusicFormat
{
    public string Name => "Sound Tracker (STC)";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".stc"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        if (!string.Equals(Path.GetExtension(fileName), ".stc", StringComparison.OrdinalIgnoreCase)) return false;
        if (data.Length < StcFrameSource.SamplesOffset + StcFrameSource.SampleSize) return false;
        var positions = data[1] | data[2] << 8;
        var ornaments = data[3] | data[4] << 8;
        var patterns = data[5] | data[6] << 8;
        return data[0] != 0 && positions < data.Length && ornaments < data.Length && patterns < data.Length;
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        var source = new StcFrameSource(data);
        return TrackerFrameSourceBase.CreatePlayer(source, source.Title, "", Name, "");
    }
}

/// <summary>
/// Odtwarzacz modułu STC klatka po klatce (wg AY_Emul: STC_PatternInterpreter / STC_GetRegisters):
/// 32-krokowe próbki z powtórzeniem, ornamenty indeksowane krokiem próbki, transpozycja pozycji, obwiednia, zawsze pętla na pozycję 0.
/// </summary>
public sealed class StcFrameSource : TrackerFrameSourceBase
{
    internal const int SamplesOffset = 27;
    internal const int SampleSize = 99;
    private const int OrnamentSize = 33;
    private const int PatternRecordSize = 7;

    private readonly int _initialDelay;
    private readonly int _positionsPointer;
    private readonly int _ornamentsPointer;
    private readonly int _patternsPointer;
    private readonly int _lastPosition;
    private readonly Channel[] _channels = [new(), new(), new()];

    private int _delayCounter;
    private int _position;
    private int _transposition;
    private int _noise;
    private int _envelopePeriod;
    private int _envelopeShape;

    public StcFrameSource(byte[] module) : base(module)
    {
        if (module.Length < SamplesOffset + SampleSize) throw new MusicFormatException("Plik jest za krótki na moduł Sound Trackera.");
        _initialDelay = module[0];
        _positionsPointer = Word(1);
        _ornamentsPointer = Word(3);
        _patternsPointer = Word(5);
        Title = Text(7, 18);
        if (_initialDelay == 0) throw new MusicFormatException("Uszkodzony moduł STC: tempo 0.");
        _lastPosition = Byte(_positionsPointer);
        for (var i = 0; i <= _lastPosition; i++)
        {
            var pattern = FindPattern(Byte(_positionsPointer + 1 + i * 2));
            _ = Byte(_positionsPointer + 2 + i * 2);
            for (var channel = 0; channel < 3; channel++)
            {
                if (Word(pattern + 1 + channel * 2) >= module.Length) throw new MusicFormatException("Uszkodzony moduł STC: wzorzec wskazuje poza plik.");
            }
        }

        FindOrnament(0);
        Reset();
    }

    public string Title { get; }

    protected override void Reset()
    {
        _delayCounter = 1;
        _position = 0;
        _noise = 0;
        _envelopePeriod = 0;
        foreach (var channel in _channels)
        {
            channel.SamplePointer = SamplesOffset + 1;
            channel.OrnamentPointer = FindOrnament(0);
            channel.Note = 0;
            channel.SampleTickCounter = -1;
            channel.PositionInSample = 0;
            channel.NoteSkipCounter = 0;
            channel.NotesToSkip = 0;
            channel.EnvelopeEnabled = false;
            channel.Ton = 0;
            channel.Amplitude = 0;
        }

        SetPosition();
    }

    protected override void PlayFrame(Span<byte> registers)
    {
        _envelopeShape = -1;
        _delayCounter = (_delayCounter - 1) & 0xFF;
        if (_delayCounter == 0)
        {
            _delayCounter = _initialDelay;
            for (var i = 0; i < 3; i++)
            {
                var channel = _channels[i];
                channel.NoteSkipCounter = (sbyte)(channel.NoteSkipCounter - 1);
                if (channel.NoteSkipCounter >= 0) continue;
                if (i == 0 && Byte(channel.Address) == 0xFF)
                {
                    if (_position == _lastPosition)
                    {
                        _position = 0;
                        OnLooped();
                    }
                    else
                    {
                        _position++;
                    }

                    SetPosition();
                }

                Interpret(channel);
                channel.NoteSkipCounter = channel.NotesToSkip;
            }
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

    private void SetPosition()
    {
        _transposition = Byte(_positionsPointer + 2 + _position * 2);
        var pattern = FindPattern(Byte(_positionsPointer + 1 + _position * 2));
        for (var i = 0; i < 3; i++) _channels[i].Address = Word(pattern + 1 + i * 2);
    }

    private int FindPattern(int number)
    {
        for (var record = _patternsPointer; ; record += PatternRecordSize)
        {
            var value = Byte(record);
            if (value == number) return record;
            if (value == 0xFF) throw new MusicFormatException($"Uszkodzony moduł STC: brak wzorca {number}.");
        }
    }

    private int FindOrnament(int number)
    {
        for (var record = _ornamentsPointer; record + OrnamentSize <= ModuleLength; record += OrnamentSize)
        {
            if (Byte(record) == number) return record + 1;
        }

        throw new MusicFormatException($"Uszkodzony moduł STC: brak ornamentu {number}.");
    }

    private int FindSample(int number)
    {
        for (var record = SamplesOffset; record + SampleSize <= ModuleLength; record += SampleSize)
        {
            if (Byte(record) == number) return record + 1;
        }

        throw new MusicFormatException($"Uszkodzony moduł STC: brak próbki {number}.");
    }

    private void Interpret(Channel channel)
    {
        while (true)
        {
            var command = Byte(channel.Address);
            switch (command)
            {
                case <= 0x5F:
                    channel.Note = command;
                    channel.SampleTickCounter = 32;
                    channel.PositionInSample = 0;
                    channel.Address++;
                    return;
                case <= 0x6F:
                    channel.SamplePointer = FindSample(command - 0x60);
                    break;
                case <= 0x7F:
                    channel.OrnamentPointer = FindOrnament(command - 0x70);
                    channel.EnvelopeEnabled = false;
                    break;
                case 0x80:
                    channel.SampleTickCounter = -1;
                    channel.Address++;
                    return;
                case 0x81:
                    channel.Address++;
                    return;
                case 0x82:
                    channel.OrnamentPointer = FindOrnament(0);
                    channel.EnvelopeEnabled = false;
                    break;
                case <= 0x8E:
                    _envelopeShape = command - 0x80;
                    channel.Address++;
                    _envelopePeriod = Byte(channel.Address);
                    channel.EnvelopeEnabled = true;
                    channel.OrnamentPointer = FindOrnament(0);
                    break;
                default:
                    channel.NotesToSkip = (sbyte)(command - 0xA1);
                    break;
            }

            channel.Address++;
        }
    }

    private void ChangeRegisters(Channel channel, ref int mixer)
    {
        if (channel.SampleTickCounter >= 0)
        {
            channel.SampleTickCounter--;
            channel.PositionInSample = (channel.PositionInSample + 1) & 0x1F;
            if (channel.SampleTickCounter == 0)
            {
                var repeat = Byte(channel.SamplePointer + 0x60);
                if (repeat != 0)
                {
                    channel.PositionInSample = repeat & 0x1F;
                    channel.SampleTickCounter = Byte(channel.SamplePointer + 0x61) + 1;
                }
                else
                {
                    channel.SampleTickCounter = -1;
                }
            }
        }

        if (channel.SampleTickCounter >= 0)
        {
            var step = (channel.PositionInSample - 1) & 0x1F;
            var line = channel.SamplePointer + step * 3;
            var b0 = Byte(line);
            var b1 = Byte(line + 1);
            if ((b1 & 0x80) != 0) mixer |= 0x40;
            else _noise = b1 & 0x1F;
            if ((b1 & 0x40) != 0) mixer |= 0x08;

            var note = (byte)(channel.Note + Byte(channel.OrnamentPointer + step) + _transposition);
            if (note > 95) note = 95;
            var shift = Byte(line + 2) + ((b0 & 0xF0) << 4);
            var ton = TrackerTables.SoundTracker[note];
            channel.Ton = ((b1 & 0x20) != 0 ? ton + shift : ton - shift) & 0xFFF;
            channel.Amplitude = (b0 & 0x0F) | (channel.EnvelopeEnabled ? 0x10 : 0);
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
        public int OrnamentPointer;
        public int Note;
        public int SampleTickCounter;
        public int PositionInSample;
        public int NoteSkipCounter;
        public int NotesToSkip;
        public bool EnvelopeEnabled;
        public int Ton;
        public int Amplitude;
    }
}
