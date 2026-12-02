using System.Text;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Emu.Music.Sap;

namespace WpfApp4.Emu.Music.Sap.Tests;

/// <summary>Testy formatu SAP na syntetycznych plikach budowanych w teście (bez plików z kolekcji).</summary>
public sealed class SapFormatTests
{
    // Program TYPE B: INIT na $2000 zapisuje A do $D200 i wraca; PLAYER na $2100 to samo RTS.
    private static readonly byte[] InitStoreA = [0x8D, 0x00, 0xD2, 0x60];

    // Program TYPE C na PLAYER=$2100: +0 pusty skok, +3 init (A do $D200, X do $D201), +6 play (INC $80; RTS).
    private static readonly byte[] TypeCCode = [0x60, 0x60, 0x60, 0x8D, 0x00, 0xD2, 0x8E, 0x01, 0xD2, 0x60, 0xE6, 0x80, 0x60];

    [Fact]
    public void Probe_AcceptsSapSignatureOnly()
    {
        Assert.True(new SapFormat().Probe("SAP\r\nTYPE B\r\n"u8, "a.sap"));
        Assert.True(new SapFormat().Probe("SAP\nTYPE B\n"u8, "a.sap"));
        Assert.False(new SapFormat().Probe("SAX\r\nTYPE B\r\n"u8, "a.sap"));
    }

    [Fact]
    public void TypeB_RunsInitWithSongNumberAndWritesPokey()
    {
        using IMusicPlayer player = new SapFormat().Load(TypeB(songs: 3, defSong: 2), "a.sap");

        Assert.Equal("SAP TYPE B", player.Info.Format);
        Assert.Equal(MusicChip.Pokey, player.Info.Chip);
        Assert.Equal(3, player.Info.StartSong);
        Assert.Equal(2, player.ReadRegisters()[0].Value); // INIT dostaje numer podutworu w A i zapisuje go do $D200
    }

    [Fact]
    public void TypeC_RunsTwoInitCallsEndingWithSongIndex()
    {
        using IMusicPlayer player = new SapFormat().Load(TypeC(defSong: 1), "a.sap");

        var registers = player.ReadRegisters();
        Assert.Equal(0, registers[0].Value); // D200: drugie wywołanie init ustawia A = 0
        Assert.Equal(1, registers[1].Value); // D201: X = numer podutworu
    }

    [Fact]
    public void Render_ProducesSamplesAndAdvancesPlayer()
    {
        using IMusicPlayer player = new SapFormat().Load(TypeB(), "a.sap");
        var master = new short[1024];

        player.Render(master, null, master.Length);

        Assert.Equal(44_100, player.SampleRate);
        Assert.True(player.Position > TimeSpan.Zero);
    }

    [Fact]
    public void Truncation_AtAnyLength_ThrowsOnlyFormatException()
    {
        var file = TypeB();
        var thrown = 0;
        for (var cut = 0; cut < file.Length; cut++)
        {
            try
            {
                new SapFormat().Load(file[..cut], "a.sap").Dispose();
                Assert.Fail($"Obcięcie do {cut} bajtów nie zostało odrzucone.");
            }
            catch (MusicFormatException)
            {
                thrown++;
            }
        }

        Assert.Equal(file.Length, thrown);
    }

    [Fact]
    public void Load_RejectsBadHeader()
    {
        var file = Encoding.ASCII.GetBytes("SAX\r\nTYPE B\r\nINIT 2000\r\nPLAYER 2100\r\n").Concat(Block(0x2000, InitStoreA)).ToArray();

        Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
    }

    [Fact]
    public void Load_RejectsFileWithoutXexBlocks()
    {
        var file = Encoding.ASCII.GetBytes("SAP\r\nTYPE B\r\nINIT 2000\r\nPLAYER 2100\r\n");

        Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
    }

    [Fact]
    public void Load_RejectsStereo()
    {
        var file = Sap("TYPE B\r\nSTEREO\r\nINIT 2000\r\nPLAYER 2100\r\n", Block(0x2000, InitStoreA), Block(0x2100, [0x60]));

        var ex = Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
        Assert.Contains("stereo", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_RejectsCovox()
    {
        var file = Sap("TYPE B\r\nCOVOX\r\nINIT 2000\r\nPLAYER 2100\r\n", Block(0x2000, InitStoreA), Block(0x2100, [0x60]));

        var ex = Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
        Assert.Contains("COVOX", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_RejectsUnsupportedType()
    {
        var file = Sap("TYPE A\r\nINIT 2000\r\nPLAYER 2100\r\n", Block(0x2000, InitStoreA), Block(0x2100, [0x60]));

        var ex = Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
        Assert.Contains("Typ SAP", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsBlockPointingPastEndOfFile()
    {
        // Blok deklaruje $2000-$20FF (256 bajtów), a w pliku jest tylko 10.
        var file = Sap("TYPE B\r\nINIT 2000\r\nPLAYER 2100\r\n", new byte[] { 0xFF, 0xFF, 0x00, 0x20, 0xFF, 0x20, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 });

        Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
    }

    [Fact]
    public void Load_RejectsBlockWithEndBeforeStart()
    {
        var file = Sap("TYPE B\r\nINIT 2000\r\nPLAYER 2100\r\n", new byte[] { 0xFF, 0xFF, 0x00, 0x21, 0x00, 0x20, 0x60 });

        Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
    }

    [Fact]
    public void Load_RejectsInitWithoutRts()
    {
        // INIT na $2000 to JMP $2000: nigdy nie wraca, więc limit cykli musi to zgłosić.
        var file = Sap("TYPE B\r\nINIT 2000\r\nPLAYER 2100\r\n", Block(0x2000, [0x4C, 0x00, 0x20]), Block(0x2100, [0x60]));

        Assert.Throws<MusicFormatException>(() => new SapFormat().Load(file, "a.sap"));
    }

    [Fact]
    public void Songs_SelectingSongChangesInitArgument()
    {
        using var player = new SapFormat().Load(TypeB(songs: 3, defSong: 2), "a.sap");
        Assert.Equal(3, player.CurrentSong);
        Assert.Equal(2, player.ReadRegisters()[0].Value);

        player.SelectSong(1);

        Assert.Equal(1, player.CurrentSong);
        Assert.Equal(0, player.ReadRegisters()[0].Value);
    }

    [Fact]
    public void Restart_ReproducesTheSameSamples()
    {
        using var player = new SapFormat().Load(TypeB(), "a.sap");
        var first = new short[2048];
        var second = new short[2048];

        player.Render(first, null, first.Length);
        player.Restart();
        player.Render(second, null, second.Length);

        Assert.Equal(first, second);
    }

    private static byte[] TypeB(int songs = 1, int defSong = 0) =>
        Sap($"TYPE B\r\nINIT 2000\r\nPLAYER 2100\r\nSONGS {songs}\r\nDEFSONG {defSong}\r\n", Block(0x2000, PadToPlayer(InitStoreA)));

    private static byte[] TypeC(int defSong) =>
        Sap($"TYPE C\r\nPLAYER 2100\r\nMUSIC 2200\r\nSONGS 2\r\nDEFSONG {defSong}\r\n", Block(0x2100, TypeCCode));

    // Jeden blok $2000-$2100 zawiera init (na początku) i RTS odtwarzacza na $2100.
    private static byte[] PadToPlayer(byte[] init)
    {
        var data = new byte[0x101];
        init.CopyTo(data, 0);
        data[0x100] = 0x60;
        return data;
    }

    private static byte[] Block(ushort start, byte[] data)
    {
        var end = start + data.Length - 1;
        return [0xFF, 0xFF, (byte)start, (byte)(start >> 8), (byte)end, (byte)(end >> 8), .. data];
    }

    private static byte[] Sap(string tags, params byte[][] blocks)
    {
        var header = Encoding.ASCII.GetBytes("SAP\r\n" + tags);
        return header.Concat(blocks.SelectMany(b => b)).ToArray();
    }
}
