using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay;

/// <summary>
/// Format ZXAYEMUL (.ay): program Z80 z blokami pamięci i adresami init/przerwania, uruchamiany w mini-środowisku ZX Spectrum
/// (64 KiB RAM, AY na portach 0xFFFD/0xBFFD, przerwanie co 20 ms). Zapisy do AY są zbierane w klatki 50 Hz dla <see cref="AyFramePlayer"/>.
/// </summary>
public sealed class AyFormat : IMusicFormat
{
    public string Name => "ZXAYEMUL";

    public MusicChip Chip => MusicChip.Ay;

    public IReadOnlyList<string> Extensions { get; } = [".ay"];

    public bool Probe(ReadOnlySpan<byte> data, string fileName) => data.Length >= 8 && data[..4].SequenceEqual("ZXAY"u8);

    public IMusicPlayer Load(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (!Probe(data, fileName)) throw new MusicFormatException("To nie jest plik AY (brak sygnatury „ZXAY”).");
        var type = Encoding.ASCII.GetString(data, 4, 4);
        if (type != "EMUL") throw new MusicFormatException($"Plik AY typu „{type}” nie jest obsługiwany (tylko ZXAYEMUL).");
        if (data.Length < 20) throw new MusicFormatException("Plik AY jest ucięty.");
        var author = String(data, Pointer(data, 12));
        var comment = String(data, Pointer(data, 14));
        var count = data[16] + 1;
        var first = data[17] < count ? data[17] : 0;
        var table = Pointer(data, 18);
        var songs = new AySong[count];
        for (var i = 0; i < count; i++) songs[i] = ReadSong(data, table + i * 4);
        return new AyEmulPlayer(songs, author, comment, $"wersja pliku {data[8]}, odtwarzacza {data[9]}", first + 1);
    }

    private static AySong ReadSong(byte[] data, int entry)
    {
        var name = String(data, Pointer(data, entry));
        var song = Pointer(data, entry + 2);
        Need(data, song, 14);
        var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(song + 4));
        var registers = (ushort)((data[song + 8] << 8) | data[song + 9]);
        var points = Pointer(data, song + 10);
        Need(data, points, 6);
        var stack = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(points));
        var init = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(points + 2));
        var interrupt = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(points + 4));
        var blocks = new List<(ushort Address, byte[] Data)>();
        for (var position = Pointer(data, song + 12); ; position += 6)
        {
            Need(data, position, 2);
            var address = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position));
            if (address == 0) break;
            Need(data, position, 6);
            var size = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(position + 2));
            var offset = Pointer(data, position + 4);
            size = (ushort)Math.Min(Math.Min(size, 0x10000 - address), data.Length - offset);
            blocks.Add((address, data.AsSpan(offset, size).ToArray()));
        }

        if (blocks.Count == 0) throw new MusicFormatException($"Utwór „{name}” w pliku AY nie ma bloków pamięci.");
        if (init == 0) init = blocks[0].Address;
        return new AySong(name, length, registers, stack, init, interrupt, blocks);
    }

    // Wskaźniki w ZXAYEMUL są względne (16 bitów ze znakiem, big-endian) od położenia samego wskaźnika.
    private static int Pointer(byte[] data, int position)
    {
        Need(data, position, 2);
        var target = position + BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(position));
        if (target < 0 || target >= data.Length) throw new MusicFormatException("Plik AY ma wskaźnik poza danymi.");
        return target;
    }

    private static void Need(byte[] data, int position, int count)
    {
        if (position < 0 || position + count > data.Length) throw new MusicFormatException("Plik AY jest ucięty.");
    }

    private static string String(byte[] data, int position)
    {
        var rest = data.AsSpan(position);
        var length = rest.IndexOf((byte)0);
        return Encoding.Latin1.GetString(length < 0 ? rest : rest[..length]).Trim();
    }

    private sealed record AySong(string Name, int Length, ushort Registers, ushort Stack, ushort Init, ushort Interrupt, IReadOnlyList<(ushort Address, byte[] Data)> Blocks);

    /// <summary>Odtwarzacz z wyborem podutworu: każdy wybór buduje od nowa środowisko Z80 i <see cref="AyFramePlayer"/>.</summary>
    private sealed class AyEmulPlayer : IMusicPlayer
    {
        private readonly AySong[] _songs;
        private readonly string _author;
        private readonly string _comment;
        private readonly string _details;
        private readonly int _startSong;
        private AyFramePlayer _player = null!;

        public AyEmulPlayer(AySong[] songs, string author, string comment, string details, int startSong)
        {
            _songs = songs;
            _author = author;
            _comment = comment;
            _details = details;
            _startSong = startSong;
            SelectSong(startSong);
        }

        public MusicInfo Info => _player.Info;

        public int SampleRate => _player.SampleRate;

        public IReadOnlyList<string> VoiceNames => _player.VoiceNames;

        public int CurrentSong { get; private set; }

        public TimeSpan Position => _player.Position;

        public bool Ended => _player.Ended;

        public void SelectSong(int song)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(song, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(song, _songs.Length);
            var data = _songs[song - 1];
            var info = new MusicInfo(data.Name, _author, "", "ZXAYEMUL", MusicChip.Ay, _songs.Length, _startSong,
                data.Length > 0 ? TimeSpan.FromSeconds(data.Length / 50.0) : null, _comment, _details);
            _player = new AyFramePlayer(info, new ZxSpectrumAy(data));
            CurrentSong = song;
        }

        public void Restart() => _player.Restart();

        public void Render(short[] master, short[][]? voices, int count) => _player.Render(master, voices, count);

        public IReadOnlyList<(string Name, byte Value)> ReadRegisters() => _player.ReadRegisters();

        public void Dispose() => _player.Dispose();
    }

    /// <summary>
    /// Mini ZX Spectrum: Z80 3,5 MHz, 64 KiB RAM, AY na 0xFFFD (wybór rejestru) / 0xBFFD (dane), przerwanie na początku każdej klatki (69 888 taktów).
    /// Pamięć i program startowy jak w specyfikacji ZXAYEMUL: DI; CALL init; pętla IM 2 / IM 1; EI; HALT (dla IM 1 jeszcze CALL interrupt).
    /// </summary>
    // perf-reviewed 2026-12-02: Z80 i AY dostajemy z wpfApp4 (bez kopii). Pętla klatki działa raz na klatkę 50 Hz, nie na próbkę;
    // jedyne alokacje to Restart (nowy CpuZ80 przy wyborze podutworu). Próbki liczy AyFramePlayer. Nie mierzono (nie ma ścieżki gorącej).
    private sealed class ZxSpectrumAy(AySong song) : IAyFrameSource, IBus, IPortBus
    {
        private const int FrameCycles = 69_888;
        private const int InterruptCycles = 32;
        private readonly byte[] _memory = new byte[0x10000];
        private readonly byte[] _registers = new byte[14];
        private CpuZ80 _cpu = null!;
        private long _frameEnd;
        private int _frame;
        private int _selected;
        private bool _envelopeWritten;

        public double FrameRateHz => 50;

        public int ClockHz => Ay38910.DefaultClockHz;

        public bool NextFrame(Span<byte> registers)
        {
            if (_cpu is null) Restart();
            if (song.Length > 0 && _frame >= song.Length) return false;
            RunFrame();
            _registers.CopyTo(registers);
            if (!_envelopeWritten) registers[13] = 0xFF;
            _frame++;
            return true;
        }

        public void Restart()
        {
            Array.Fill(_memory, (byte)0xC9, 0x0000, 0x0100);
            Array.Fill(_memory, (byte)0xFF, 0x0100, 0x3F00);
            Array.Fill(_memory, (byte)0x00, 0x4000, 0xC000);
            _memory[0x38] = 0xFB; // EI
            byte[] stub = song.Interrupt == 0
                ? [0xF3, 0xCD, (byte)song.Init, (byte)(song.Init >> 8), 0xED, 0x5E, 0xFB, 0x76, 0x18, 0xFA]
                : [0xF3, 0xCD, (byte)song.Init, (byte)(song.Init >> 8), 0xED, 0x56, 0xFB, 0x76, 0xCD, (byte)song.Interrupt, (byte)(song.Interrupt >> 8), 0x18, 0xF7];
            stub.CopyTo(_memory, 0);
            foreach (var (address, data) in song.Blocks) data.CopyTo(_memory, address);
            Array.Clear(_registers);
            _selected = 0;
            _frame = 0;
            _cpu = new CpuZ80(this, this);
            _cpu.Reset();
            foreach (var pair in new[] { "AF", "BC", "DE", "HL", "AF'", "BC'", "DE'", "HL'", "IX", "IY" }) _cpu.SetRegister(pair, song.Registers);
            _cpu.SetRegister("I", 3);
            _cpu.SetRegister("SP", song.Stack);
            _cpu.SetRegister("PC", 0);
            _frameEnd = _cpu.TotalCycles;
        }

        public byte Read(uint address) => _memory[address & 0xFFFF];

        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;

        public byte In(ushort port) => (port & 0xC002) == 0xC000 ? (_selected < 14 ? _registers[_selected] : (byte)0xFF) : (byte)0xFF;

        public void Out(ushort port, byte value)
        {
            if ((port & 0xC002) == 0xC000) _selected = value & 0x0F;
            else if ((port & 0xC002) == 0x8000 && _selected < 14)
            {
                _registers[_selected] = _selected == 13 ? (byte)(value & 0x0F) : value;
                if (_selected == 13) _envelopeWritten = true;
            }
        }

        private void RunFrame()
        {
            _envelopeWritten = false;
            var start = _frameEnd;
            _frameEnd += FrameCycles;
            // Linia INT jest aktywna krótko na początku klatki; zdejmujemy ją, gdy procesor przyjmie przerwanie (IFF1 = 0).
            _cpu.SetIrq(true);
            while (_cpu.TotalCycles - start < InterruptCycles)
            {
                if (_cpu.Step().Cycles == 0) break;
                if (_cpu.GetRegister("IFF1") == 0) break;
            }

            _cpu.SetIrq(false);
            while (_cpu.TotalCycles < _frameEnd)
            {
                if (_cpu.Step().Cycles == 0) { _frameEnd = _cpu.TotalCycles; break; }
            }
        }
    }
}
