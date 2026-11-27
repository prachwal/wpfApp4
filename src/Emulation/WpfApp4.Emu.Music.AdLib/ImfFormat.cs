using System.Text;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.AdLib;

/// <summary>
/// Format IMF (id Software Music Format; Commander Keen, Wolfenstein 3D, Blake Stone…) i WLF: strumień czteroajtowych zdarzeń
/// „rejestr OPL2, wartość, opóźnienie (słowo, w tikach)”. Typ 1 zaczyna się słowem z długością danych, po danych mogą być znaczniki
/// (tytuł, autor, uwagi). Tempo nie jest zapisane w pliku: 560 Hz dla .imf (Keen), 700 Hz dla .wlf (Wolfenstein).
/// </summary>
public sealed class ImfFormat : IMusicFormat
{
    public string Name => "IMF (AdLib)";

    public MusicChip Chip => MusicChip.AdLib;

    public IReadOnlyList<string> Extensions { get; } = [".imf", ".wlf"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName)
    {
        var extension = Path.GetExtension(fileName ?? "");
        return data.Length >= 8 && (extension.Equals(".imf", StringComparison.OrdinalIgnoreCase) || extension.Equals(".wlf", StringComparison.OrdinalIgnoreCase));
    }

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 8) throw new MusicFormatException("Plik IMF jest za krótki.");
        int start, end;
        var header = data[0] | data[1] << 8;
        if (header == 0) { start = 0; end = data.Length & ~3; }                       // typ 0: same zdarzenia
        else { start = 2; end = Math.Min(data.Length, 2 + header); end = start + ((end - start) & ~3); }   // typ 1: długość w nagłówku
        if (end - start < 4) throw new MusicFormatException("Plik IMF nie zawiera zdarzeń.");

        var wolf = Path.GetExtension(fileName ?? "").Equals(".wlf", StringComparison.OrdinalIgnoreCase);
        var rate = wolf ? 700 : 560;
        long ticks = 0;
        for (var position = start; position < end; position += 4) ticks += data[position + 2] | data[position + 3] << 8;

        string title = "", author = "", comment = "";
        if (header != 0 && end + 1 < data.Length)
        {
            // po danych: bajt 0x1A (EOF), potem pola zakończone zerem: tytuł, autor, uwagi
            var tags = Encoding.Latin1.GetString(data, end, data.Length - end).Split('\0');
            var texts = tags.Select(static tag => tag.Trim('\u001A', ' ', '\r', '\n')).Where(static tag => tag.Length is > 0 and < 200 && tag.All(static c => c >= ' ')).ToArray();
            if (texts.Length > 0) title = texts[0];
            if (texts.Length > 1) author = texts[1];
            if (texts.Length > 2) comment = texts[2];
        }
        if (title.Length == 0) title = Path.GetFileNameWithoutExtension(fileName ?? "");

        var info = new MusicInfo(title, author, "", Name, MusicChip.AdLib, 1, 1, TimeSpan.FromSeconds((double)ticks / rate), comment,
            $"Zdarzeń: {(end - start) / 4}, tempo {rate} Hz");
        return new ImfPlayer(info, data, start, end, rate);
    }
}

/// <summary>Odtwarzacz IMF: zdarzenia trafiają do <see cref="AdLibOpl2"/> w rytmie tempa pliku, układ jest emulowany próbka po próbce (44,1 kHz).</summary>
public sealed class ImfPlayer : IMusicPlayer
{
    private const long Clock = 4_772_727;
    private const int OutputRate = AdLibOpl2.OutputSampleRate;
    private readonly byte[] _data;
    private readonly int _start, _end, _rate;
    private readonly byte[] _registers = new byte[256];
    private AdLibOpl2 _opl = new(Clock);
    private int _position;
    private long _delay;
    private long _ticks;
    private double _samplesUntilTick;
    private long _cycleRemainder;
    private bool _ended;

    public ImfPlayer(MusicInfo info, byte[] data, int start, int end, int rate)
    {
        Info = info;
        _data = data;
        _start = start;
        _end = end;
        _rate = rate;
        Restart();
    }

    public MusicInfo Info { get; }
    public int SampleRate => OutputRate;
    public IReadOnlyList<string> VoiceNames { get; } = [];
    public int CurrentSong => 1;
    public TimeSpan Position => TimeSpan.FromSeconds((double)_ticks / _rate);
    public bool Ended => _ended;

    public void SelectSong(int song)
    {
        if (song != 1) throw new ArgumentOutOfRangeException(nameof(song), "Ten format ma jeden utwór.");
        Restart();
    }

    public void Restart()
    {
        _opl = new AdLibOpl2(Clock);
        Array.Clear(_registers);
        Write(0x01, 0x20);
        _position = _start;
        _delay = 0;
        _ticks = 0;
        _samplesUntilTick = 0;
        _cycleRemainder = 0;
        _ended = false;
    }

    private void Write(int register, int value)
    {
        _registers[register & 0xFF] = (byte)value;
        _opl.Out(0x388, (byte)register);
        _opl.Out(0x389, (byte)value);
    }

    private void Tick()
    {
        if (_delay > 0) { _delay--; _ticks++; }
        while (_delay == 0)
        {
            if (_position + 4 > _end) { _ended = true; return; }
            Write(_data[_position], _data[_position + 1]);
            _delay = _data[_position + 2] | _data[_position + 3] << 8;
            _position += 4;
        }
    }

    public void Render(short[] master, short[][]? voices, int count)
    {
        ArgumentNullException.ThrowIfNull(master);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, master.Length);
        var done = 0;
        while (done < count)
        {
            if (_ended) { Array.Clear(master, done, count - done); return; }
            if (_samplesUntilTick <= 0)
            {
                Tick();
                if (_ended) continue;
                _samplesUntilTick += (double)OutputRate / _rate;
            }
            var chunk = Math.Min(count - done, Math.Max(1, (int)Math.Ceiling(_samplesUntilTick)));
            _cycleRemainder += chunk * Clock;
            _opl.Advance(_cycleRemainder / OutputRate);
            _cycleRemainder %= OutputRate;
            _opl.ReadSamples(master.AsSpan(done, chunk));
            done += chunk;
            _samplesUntilTick -= chunk;
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters()
    {
        var list = new List<(string, byte)> { ("BD", _registers[0xBD]) };
        for (var channel = 0; channel < 9; channel++)
        {
            list.Add(($"A{channel}", _registers[0xA0 + channel]));
            list.Add(($"B{channel}", _registers[0xB0 + channel]));
            list.Add(($"C{channel}", _registers[0xC0 + channel]));
        }
        return list;
    }

    public void Dispose() { }
}
