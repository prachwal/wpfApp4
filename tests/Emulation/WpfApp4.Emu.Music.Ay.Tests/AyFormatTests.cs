using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Ay;
using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Ay.Tests;

/// <summary>Testy formatu ZXAYEMUL na syntetycznych plikach budowanych w teście (bez plików z kolekcji).</summary>
public sealed class AyFormatTests
{
    private const int Rate = 44_100;

    [Fact]
    public void Load_ReadsMetadataAndDuration()
    {
        using IMusicPlayer player = new AyFormat().Load(TwoSongFile(), "a.ay");

        Assert.Equal("ZXAYEMUL", player.Info.Format);
        Assert.Equal("Composer", player.Info.Author);
        Assert.Equal("Misc", player.Info.Comment);
        Assert.Equal(MusicChip.Ay, player.Info.Chip);
        Assert.Equal(2, player.Info.Songs);
        Assert.Equal(1, player.CurrentSong);
        Assert.Equal(TimeSpan.FromSeconds(2), player.Info.Duration);
        Assert.Equal("Song one", player.Info.Title);
    }

    [Fact]
    public void Render_RunsInitAndInterruptRoutine_WritingAyRegisters()
    {
        using IMusicPlayer player = new AyFormat().Load(TwoSongFile(), "a.ay");

        Render(player, 20_000);

        var registers = player.ReadRegisters();
        Assert.Equal(254, registers[0].Value); // R0 wpisany przez przerwanie IM 1
        Assert.Equal(15, registers[8].Value);  // R8 wpisany przez init
    }

    [Fact]
    public void SelectSong_RunsSecondSongThroughIm2Vector_WhenInterruptAddressIsZero()
    {
        using IMusicPlayer player = new AyFormat().Load(TwoSongFile(), "a.ay");

        player.SelectSong(2);
        Render(player, 20_000);

        Assert.Equal(2, player.CurrentSong);
        Assert.Equal("Song two", player.Info.Title);
        Assert.Null(player.Info.Duration);
        Assert.Equal(127, player.ReadRegisters()[0].Value);
    }

    [Fact]
    public void Render_EndsAfterSongLength()
    {
        using IMusicPlayer player = new AyFormat().Load(TwoSongFile(), "a.ay");

        short[] master = Render(player, Rate * 3);

        Assert.True(player.Ended);
        Assert.Equal(2, player.Position.TotalSeconds, 3);
        Assert.All(master.AsSpan(Rate * 2 + 2_000).ToArray(), static x => Assert.Equal(0, x));
    }

    [Fact]
    public void Restart_ReproducesTheSameSamples()
    {
        using IMusicPlayer player = new AyFormat().Load(TwoSongFile(), "a.ay");
        short[] first = Render(player, 20_000);

        player.Restart();
        short[] second = Render(player, 20_000);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Load_RejectsNonEmulType()
    {
        byte[] file = TwoSongFile();
        "AMAD"u8.CopyTo(file.AsSpan(4));

        MusicFormatException ex = Assert.Throws<MusicFormatException>(() => new AyFormat().Load(file, "a.ay"));

        Assert.Contains("AMAD", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Probe_ReturnsFalse_ForRandomData()
    {
        byte[] data = new byte[100];
        new Random(1).NextBytes(data);

        Assert.False(new AyFormat().Probe(data, "a.ay"));
    }

    [Fact]
    public void Load_ThrowsMusicFormatException_ForEveryTruncation()
    {
        byte[] valid = TwoSongFile();

        for (int length = 0; length < valid.Length; length++)
        {
            byte[] cut = valid.AsSpan(0, length).ToArray();
            try
            {
                using IMusicPlayer player = new AyFormat().Load(cut, "a.ay");
                Render(player, 500);
            }
            catch (MusicFormatException)
            {
                // Ucięty plik ma być odrzucony komunikatem formatu, nie awarią.
            }
        }
    }

    [Fact]
    public void Load_ThrowsOnlyMusicFormatException_ForCorruptedBytes()
    {
        byte[] valid = TwoSongFile();
        Random random = new(9);

        for (int attempt = 0; attempt < 200; attempt++)
        {
            byte[] data = (byte[])valid.Clone();
            for (int i = 0; i < 4; i++) data[8 + random.Next(data.Length - 8)] = (byte)random.Next(256);

            try
            {
                using IMusicPlayer player = new AyFormat().Load(data, "a.ay");
                Render(player, 500);
            }
            catch (MusicFormatException)
            {
                // Oczekiwane dla uszkodzonych danych.
            }
        }
    }

    [Fact]
    public void Load_RejectsPointerOutsideFile()
    {
        byte[] data = TwoSongFile();
        BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(18), 0x7FF0);

        Assert.Throws<MusicFormatException>(() => new AyFormat().Load(data, "a.ay"));
    }

    private static short[] Render(IMusicPlayer player, int count)
    {
        short[] master = new short[count];
        player.Render(master, null, count);
        return master;
    }

    // Utwór 1: init 0x8000 ustawia mikser i głośność, przerwanie IM 1 (0x8100) wpisuje okres tonu 254; długość 100 klatek.
    // Utwór 2: przerwanie = 0 → IM 2; init 0x9000 ustawia I = 0x90, wektor 0x90FF → 0x9200, procedura wpisuje okres 127; długość 0 (bez końca).
    private static byte[] TwoSongFile()
    {
        byte[] init1 = Concat(OutReg(7, 0x3E), OutReg(8, 15), [0xC9]);
        byte[] play1 = Concat(OutReg(0, 254), OutReg(1, 0), [0xC9]);
        byte[] block1 = new byte[0x100 + play1.Length];
        init1.CopyTo(block1, 0);
        play1.CopyTo(block1, 0x100);

        byte[] block2 = new byte[0x200 + 32];
        Concat([0x3E, 0x90, 0xED, 0x47], OutReg(7, 0x3E), OutReg(8, 15), [0xC9]).CopyTo(block2, 0);
        block2[0xFF] = 0x00;
        block2[0x100] = 0x92;
        Concat(OutReg(0, 127), OutReg(1, 0), [0xC9]).CopyTo(block2, 0x200);

        return new AyFileBuilder("Composer", "Misc")
            .Song("Song one", 100, stack: 0xF000, init: 0x8000, interrupt: 0x8100, (0x8000, block1))
            .Song("Song two", 0, stack: 0xF000, init: 0x9000, interrupt: 0, (0x9000, block2))
            .Build();
    }

    // LD BC,0xFFFD; LD A,r; OUT (C),A; LD B,0xBF; LD A,v; OUT (C),A
    private static byte[] OutReg(byte register, byte value) => [0x01, 0xFD, 0xFF, 0x3E, register, 0xED, 0x79, 0x06, 0xBF, 0x3E, value, 0xED, 0x79];

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(static x => x).ToArray();

    /// <summary>Składa plik ZXAYEMUL ze wskaźnikami względnymi (16 bitów ze znakiem, big-endian, od położenia wskaźnika).</summary>
    private sealed class AyFileBuilder(string author, string misc)
    {
        private readonly List<(string Name, int Length, ushort Stack, ushort Init, ushort Interrupt, (ushort Address, byte[] Data)[] Blocks)> _songs = [];

        public AyFileBuilder Song(string name, int length, ushort stack, ushort init, ushort interrupt, params (ushort Address, byte[] Data)[] blocks)
        {
            _songs.Add((name, length, stack, init, interrupt, blocks));
            return this;
        }

        public byte[] Build()
        {
            List<byte> data = [];
            List<(int Field, Func<int> Target)> patches = [];
            Dictionary<string, int> strings = [];
            Dictionary<byte[], int> blockOffsets = new(ReferenceEqualityComparer.Instance);
            data.AddRange(Encoding.ASCII.GetBytes("ZXAYEMUL"));
            data.AddRange([3, 0, 0, 0]);
            patches.Add((12, () => strings[author]));
            patches.Add((14, () => strings[misc]));
            data.AddRange([0, 0, 0, 0]);
            data.Add((byte)(_songs.Count - 1));
            data.Add(0);
            patches.Add((18, () => 20));
            data.AddRange([0, 0]);
            int table = data.Count;
            data.AddRange(new byte[_songs.Count * 4]);
            for (int i = 0; i < _songs.Count; i++)
            {
                var song = _songs[i];
                patches.Add((table + i * 4, () => strings[song.Name]));
                int songData = data.Count;
                patches.Add((table + i * 4 + 2, () => songData));
                data.AddRange([0, 1, 2, 3, (byte)(song.Length >> 8), (byte)song.Length, 0, 0, 0, 0]);
                int points = songData + 14;
                patches.Add((data.Count, () => points));
                data.AddRange([0, 0]);
                int addresses = points + 6;
                patches.Add((data.Count, () => addresses));
                data.AddRange([0, 0]);
                data.AddRange(BigEndian(song.Stack));
                data.AddRange(BigEndian(song.Init));
                data.AddRange(BigEndian(song.Interrupt));
                foreach (var (address, block) in song.Blocks)
                {
                    data.AddRange(BigEndian(address));
                    data.AddRange(BigEndian((ushort)block.Length));
                    patches.Add((data.Count, () => blockOffsets[block]));
                    data.AddRange([0, 0]);
                }

                data.AddRange([0, 0]);
            }

            foreach (string text in new[] { author, misc }.Concat(_songs.Select(static x => x.Name)))
            {
                strings[text] = data.Count;
                data.AddRange(Encoding.ASCII.GetBytes(text));
                data.Add(0);
            }

            foreach (var block in _songs.SelectMany(static x => x.Blocks))
            {
                blockOffsets[block.Data] = data.Count;
                data.AddRange(block.Data);
            }

            byte[] result = data.ToArray();
            foreach (var (field, target) in patches) BinaryPrimitives.WriteInt16BigEndian(result.AsSpan(field), (short)(target() - field));
            return result;
        }

        private static byte[] BigEndian(ushort value) => [(byte)(value >> 8), (byte)value];
    }
}
