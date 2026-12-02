using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Atari800.Chips;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Sap;

/// <summary>
/// Ograniczony odtwarzacz SAP dla mono TYPE B i C. Procesor 6502 i POKEY są z wpfApp4 (bez kopii).
/// Stereo i COVOX są odrzucane czytelnym błędem.
/// </summary>
public sealed class SapFormat : IMusicFormat
{
    public string Name => "SAP (Atari POKEY)";
    public MusicChip Chip => MusicChip.Pokey;
    public IReadOnlyList<string> Extensions { get; } = [".sap"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) =>
        data.StartsWith("SAP\r\n"u8) || data.StartsWith("SAP\n"u8);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);

        try
        {
            ReadOnlySpan<byte> xexHeader = [0xFF, 0xFF];
            var blockOffset = data.AsSpan().IndexOf(xexHeader);
            if (blockOffset < 0)
            {
                throw new MusicFormatException("Plik SAP nie zawiera bloków XEX.");
            }

            var header = Encoding.Latin1.GetString(data, 0, blockOffset);
            if (!header.StartsWith("SAP\n", StringComparison.Ordinal)
                && !header.StartsWith("SAP\r\n", StringComparison.Ordinal))
            {
                throw new MusicFormatException("Nieprawidłowy nagłówek SAP.");
            }

            var tags = ParseTags(header);
            var type = GetTag(tags, "TYPE").ToUpperInvariant();
            if (tags.ContainsKey("STEREO"))
            {
                throw new MusicFormatException("SAP stereo (dwa układy POKEY) nie jest obsługiwane.");
            }

            if (tags.ContainsKey("COVOX"))
            {
                throw new MusicFormatException("Rozszerzenie COVOX w SAP nie jest obsługiwane.");
            }

            if (type is not ("B" or "C"))
            {
                throw new MusicFormatException($"Typ SAP „{type}” nie jest obsługiwany (obsługiwane są B i C).");
            }

            var init = type == "B" ? GetHexTag(tags, "INIT") : (ushort)0;
            var player = GetHexTag(tags, "PLAYER");
            var music = type == "C" ? GetHexTag(tags, "MUSIC") : (ushort)0;
            var songs = GetNumberTag(tags, "SONGS", 1);
            var startSong = GetNumberTag(tags, "DEFSONG", 0);
            var ntsc = tags.ContainsKey("NTSC");
            var fastPlay = GetNumberTag(tags, "FASTPLAY", ntsc ? 262 : 312);
            if (songs is < 1 or > 256 || startSong < 0 || startSong >= songs
                || fastPlay is < 1 or > 32767)
            {
                throw new MusicFormatException("Nieprawidłowa liczba podutworów, DEFSONG lub FASTPLAY w SAP.");
            }

            var clockHz = ntsc ? 1_789_772.5 : 1_773_447;
            var bus = new SapBus(clockHz, data.AsSpan(blockOffset));
            var region = ntsc ? "NTSC" : "PAL";
            var info = new MusicInfo(
                Unquote(GetTag(tags, "NAME")),
                Unquote(GetTag(tags, "AUTHOR")),
                Unquote(GetTag(tags, "DATE")),
                $"SAP TYPE {type}",
                MusicChip.Pokey,
                songs,
                startSong + 1,
                ParseDuration(GetTag(tags, "TIME")),
                Details: $"{region}, FASTPLAY {fastPlay} linii");

            return new SapPlayer(info, bus, type, init, player, music, startSong, fastPlay);
        }
        catch (MusicFormatException)
        {
            throw;
        }
        catch (Exception exception) when (exception is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new MusicFormatException("Uszkodzony plik SAP.", exception);
        }
    }

    private static Dictionary<string, string> ParseTags(string header)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in header.Split('\n').Skip(1))
        {
            var fields = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length > 0)
            {
                tags[fields[0]] = fields.Length == 2 ? fields[1].Trim() : "";
            }
        }

        return tags;
    }

    private static string GetTag(IReadOnlyDictionary<string, string> tags, string key) =>
        tags.GetValueOrDefault(key, "");

    private static int GetNumberTag(Dictionary<string, string> tags, string key, int fallback) =>
        tags.TryGetValue(key, out var value)
        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static ushort GetHexTag(Dictionary<string, string> tags, string key) =>
        tags.TryGetValue(key, out var value)
        && ushort.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new MusicFormatException($"Brak lub błędny tag {key} w SAP.");

    private static string Unquote(string value) =>
        value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;

    private static TimeSpan? ParseDuration(string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var timeParts = parts[0].Split(':');
        if (timeParts.Length != 2
            || !double.TryParse(timeParts[1], CultureInfo.InvariantCulture, out var seconds)
            || !int.TryParse(timeParts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
        {
            return null;
        }

        return TimeSpan.FromSeconds(minutes * 60 + seconds);
    }
}

internal sealed class SapBus : IBus
{
    private readonly byte[] _ram = new byte[65536];
    private byte[] _initialRam = [];

    public SapBus(double clockHz, ReadOnlySpan<byte> payload)
    {
        Pokey = new AtariPokey(clockHz);
        LoadBlocks(payload);
        _initialRam = (byte[])_ram.Clone();
    }

    public AtariPokey Pokey { get; }

    public void ResetMemory() => _initialRam.CopyTo(_ram, 0);

    public byte Read(uint address) => address is >= 0xD200 and < 0xD300
        ? Pokey.Read(address - 0xD200)
        : _ram[address & 0xFFFF];

    public void Write(uint address, byte value)
    {
        if (address is >= 0xD200 and < 0xD300)
        {
            Pokey.Write(address - 0xD200, value);
        }
        else
        {
            _ram[address & 0xFFFF] = value;
        }
    }

    private void LoadBlocks(ReadOnlySpan<byte> payload)
    {
        var offset = 0;
        var firstBlock = true;
        var blockCount = 0;
        while (offset < payload.Length)
        {
            if (payload[offset] == 0xFF && offset + 1 < payload.Length && payload[offset + 1] == 0xFF)
            {
                offset += 2;
            }
            else if (firstBlock)
            {
                throw new MusicFormatException("Pierwszy blok XEX SAP musi zaczynać się od FF FF.");
            }

            firstBlock = false;
            if (offset + 4 > payload.Length)
            {
                throw new MusicFormatException("Niepełny nagłówek bloku XEX w SAP.");
            }

            var start = payload[offset] | payload[offset + 1] << 8;
            var end = payload[offset + 2] | payload[offset + 3] << 8;
            offset += 4;
            var length = end - start + 1;
            if (end < start || offset + length > payload.Length)
            {
                throw new MusicFormatException("Nieprawidłowy lub ucięty blok XEX w SAP.");
            }

            payload.Slice(offset, length).CopyTo(_ram.AsSpan(start));
            offset += length;
            blockCount++;
        }

        if (blockCount == 0)
        {
            throw new MusicFormatException("Plik SAP nie zawiera bloków pamięci.");
        }
    }
}

internal sealed class SapPlayer : IMusicPlayer
{
    private const int Rate = 44100;
    private const int MaxInitCycles = 2_000_000;

    private readonly short[] _sample = new short[1];
    private readonly SapBus _bus;
    private readonly Cpu6502 _cpu;
    private readonly string _type;
    private readonly ushort _init;
    private readonly ushort _player;
    private readonly ushort _music;
    private readonly int _fastPlay;
    private double _cycles;
    private int _lineCycles;
    private int _song;
    private long _samples;
    private bool _ended;

    public SapPlayer(MusicInfo info, SapBus bus, string type, ushort init, ushort player, ushort music, int song, int fastPlay)
    {
        Info = info;
        _bus = bus;
        _cpu = new Cpu6502(bus);
        _type = type;
        _init = init;
        _player = player;
        _music = music;
        _fastPlay = fastPlay;
        SelectSong(song + 1);
    }

    public MusicInfo Info { get; }
    public int SampleRate => Rate;
    public IReadOnlyList<string> VoiceNames { get; } = [];
    public int CurrentSong => _song + 1;
    public TimeSpan Position => TimeSpan.FromSeconds((double)_samples / Rate);
    public bool Ended => _ended;

    public void SelectSong(int song)
    {
        if (song < 1 || song > Info.Songs)
        {
            throw new ArgumentOutOfRangeException(nameof(song));
        }

        _song = song - 1;
        Restart();
    }

    public void Restart()
    {
        _bus.ResetMemory();
        _bus.Pokey.Reset();
        _cpu.Reset();
        _cpu.SetRegister("SP", 0xFF);
        _cycles = 0;
        _lineCycles = 0;
        _samples = 0;
        _ended = false;
        _bus.Pokey.Write(0x0F, 3);

        if (_type == "B")
        {
            _cpu.SetRegister("A", _song);
            Call(_init, MaxInitCycles);
        }
        else
        {
            InitializeTypeC();
        }

        if (_ended)
        {
            throw new MusicFormatException("Procedura inicjalizacyjna SAP nie zakończyła się instrukcją RTS w limicie cykli.");
        }
    }

    // perf-reviewed 2026-12-02: pętla próbek bez alokacji (Span/tablica _sample z konstruktora); wywołania 6502 co klatkę FASTPLAY,
    // nie co próbkę. Nie mierzono (nowy format, brak wcześniejszej wersji do porównania); ewentualny koszt to Pokey.Advance.
    public void Render(short[] master, short[][]? voices, int count)
    {
        for (var index = 0; index < count; index++)
        {
            if (_ended)
            {
                master.AsSpan(index, count - index).Clear();
                return;
            }

            _cycles += _bus.Pokey.ClockFrequencyHz / Rate;
            var step = (int)_cycles;
            _cycles -= step;
            _bus.Pokey.Advance(step);
            _lineCycles += step;

            var intervalCycles = _fastPlay * 114;
            if (_lineCycles >= intervalCycles)
            {
                _lineCycles %= intervalCycles;
                var playerAddress = _type == "C" ? (ushort)(_player + 6) : _player;
                Call(playerAddress, intervalCycles);
            }

            if (_ended)
            {
                master.AsSpan(index, count - index).Clear();
                return;
            }

            _bus.Pokey.ReadSamples(_sample);
            master[index] = _sample[0];
            _samples++;
        }
    }

    public IReadOnlyList<(string Name, byte Value)> ReadRegisters() =>
        Enumerable.Range(0, 9)
            .Select(index => ($"$D2{index:X2}", _bus.Pokey.ReadAudioRegister(index)))
            .ToArray();

    public void Dispose() { }

    private void InitializeTypeC()
    {
        _cpu.SetRegister("A", 0x70);
        _cpu.SetRegister("X", _music & 255);
        _cpu.SetRegister("Y", _music >> 8);
        Call((ushort)(_player + 3), MaxInitCycles);
        if (_ended)
        {
            return;
        }

        _cpu.SetRegister("A", 0);
        _cpu.SetRegister("X", _song);
        Call((ushort)(_player + 3), MaxInitCycles);
    }

    private void Call(ushort address, int cycleLimit)
    {
        _bus.Write(0x01FF, 0xFF);
        _bus.Write(0x01FE, 0xFE);
        _cpu.SetRegister("SP", 0xFD);
        _cpu.SetRegister("P", 0x24);
        _cpu.SetRegister("PC", address);

        var cycles = 0;
        while (cycles < cycleLimit)
        {
            if (_cpu.ProgramCounter == 0xFFFF)
            {
                return;
            }

            var step = _cpu.Step();
            if (step.Cycles == 0 || step.Halted)
            {
                break;
            }

            cycles += step.Cycles;
            if (_cpu.ProgramCounter == 0xFFFF)
            {
                return;
            }
        }

        _ended = true;
    }
}
