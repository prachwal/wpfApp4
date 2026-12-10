using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Emu.Music.Paula;

namespace WpfApp4.Emu.Music.Paula.Tests;

public sealed class SvxFormatTests
{
    private const int Rate = 44_100;

    [Fact]
    public void Probe_AcceptsForm8Svx_AndRejectsOtherIffOrRandom()
    {
        var format = new SvxFormat();
        byte[] valid = BuildSvx([10, 0xF6, 10, 0xF6]);
        Assert.True(format.Probe(valid, "sample.8svx"));
        Assert.True(format.Probe(valid, "sample.iff"));

        byte[] ilbm = (byte[])valid.Clone();
        "ILBM"u8.CopyTo(ilbm.AsSpan(8));
        Assert.False(format.Probe(ilbm, "pic.iff"));

        Assert.False(format.Probe(new byte[8], "short.8svx"));
        Assert.False(format.Probe(new byte[64], "zeros.8svx"));
    }

    [Fact]
    public void Load_ParsesMetadataChunksAndVhdrParameters()
    {
        byte[] pcm = CreateWave(200, 64);
        byte[] file = BuildSvx(
            pcm,
            samplesPerSec: 11_025,
            volume: 0x8000, // połowa głośności = 32
            name: "Kick",
            auth: "Paula",
            copyright: "1988",
            anno: "OddLen!");

        using IMusicPlayer player = new SvxFormat().Load(file, "kick.8svx");

        Assert.Equal("Kick", player.Info.Title);
        Assert.Equal("Paula", player.Info.Author);
        Assert.Equal("1988", player.Info.Released);
        Assert.Equal("OddLen!", player.Info.Comment);
        Assert.Equal(MusicChip.Paula, player.Info.Chip);
        Assert.Equal(["AUD0 (L)"], player.VoiceNames);
        Assert.NotNull(player.Info.Duration);
        Assert.InRange(player.Info.Duration!.Value.TotalSeconds, 200.0 / 11_025 - 0.001, 200.0 / 11_025 + 0.001);

        Assert.Equal(32, GetRegister(player, "AUD0VOL"));
    }

    [Fact]
    public void Render_OneShotPcmPlaysAndEndsWithSilence()
    {
        byte[] pcm = CreateWave(160, 80); // 160 / 8000 Hz = 20 ms (~882 próbek przy 44.1 kHz)
        byte[] file = BuildSvx(pcm, samplesPerSec: 8000, oneShotHi: 160, repeatHi: 0);

        using IMusicPlayer player = new SvxFormat().Load(file, "oneshot.8svx");
        var master = new short[4096];
        var voices = new[] { new short[4096] };

        player.Render(master, voices, master.Length);

        Assert.True(player.Ended);
        Assert.Contains(master[..800], static s => s != 0);
        Assert.Contains(voices[0][..800], static s => s != 0);
        Assert.All(master[1200..], static s => Assert.Equal(0, s));
        Assert.All(voices[0][1200..], static s => Assert.Equal(0, s));
    }

    [Fact]
    public void Render_LoopingSampleNeverEndsAndHasNullDuration()
    {
        byte[] pcm = CreateWave(64, 70);
        byte[] file = BuildSvx(pcm, samplesPerSec: 8000, oneShotHi: 0, repeatHi: 64);

        using IMusicPlayer player = new SvxFormat().Load(file, "loop.8svx");

        Assert.Null(player.Info.Duration);
        var master = new short[8192];
        player.Render(master, null, master.Length);

        Assert.False(player.Ended);
        Assert.Contains(master[4096..], static s => s != 0);
    }

    [Fact]
    public void Render_FibonacciDeltaDecompressesAndPlays()
    {
        // Nagłówek Fibonacci: pad=0, init=0, potem 32 bajty kodów (64 próbki) naprzemiennie +21 (kod 15) i -21 (kod 1)
        var body = new byte[2 + 32];
        body[0] = 0;
        body[1] = 0;
        for (int i = 2; i < body.Length; i++)
        {
            body[i] = 0xF1; // high nibble = 15 (+21), low nibble = 1 (-21)
        }

        byte[] file = BuildSvx(body, samplesPerSec: 8000, oneShotHi: 64, repeatHi: 0, compression: 1);
        using IMusicPlayer player = new SvxFormat().Load(file, "fib.8svx");

        Assert.Contains("Fibonacci", player.Info.Format, StringComparison.Ordinal);
        var master = new short[1024];
        player.Render(master, null, master.Length);

        Assert.Contains(master, static s => s != 0);
    }

    [Fact]
    public void ChipRevision_Restart_AndReadRegisters_WorkCorrectly()
    {
        byte[] pcm = CreateWave(128, 70);
        byte[] file = BuildSvx(pcm, samplesPerSec: 8000, oneShotHi: 128, repeatHi: 0);

        using IMusicPlayer player = new SvxFormat().Load(file, "rev.8svx");
        var rev = Assert.IsAssignableFrom<IChipRevisionSelectable>(player);
        Assert.Equal(["Auto", "A500 (Filtr LED)", "A1200 (Bez filtra)"], rev.AvailableChipRevisions);

        rev.SelectChipRevision("A500 (Filtr LED)");
        Assert.Equal(1, GetRegister(player, "FILTER"));

        rev.SelectChipRevision("A1200 (Bez filtra)");
        Assert.Equal(0, GetRegister(player, "FILTER"));

        var first = new short[2048];
        var second = new short[2048];
        player.Render(first, null, first.Length);
        Assert.True(player.Ended);

        player.Restart();
        Assert.False(player.Ended);
        Assert.Equal(TimeSpan.Zero, player.Position);

        player.Render(second, null, second.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Load_ThrowsMusicFormatException_ForInvalidOrTruncatedFiles()
    {
        byte[] valid = BuildSvx(CreateWave(32, 50), name: "Test");
        var format = new SvxFormat();

        for (int cut = 0; cut < valid.Length; cut++)
        {
            Assert.Throws<MusicFormatException>(() => format.Load(valid[..cut], "trunc.8svx"));
        }

        byte[] badComp = BuildSvx(CreateWave(32, 50), compression: 2);
        Assert.Throws<MusicFormatException>(() => format.Load(badComp, "comp2.8svx"));

        byte[] badRate = BuildSvx(CreateWave(32, 50), samplesPerSec: 0);
        Assert.Throws<MusicFormatException>(() => format.Load(badRate, "rate0.8svx"));
    }

    private static byte GetRegister(IMusicPlayer player, string name) =>
        player.ReadRegisters().First(r => r.Name == name).Value;

    private static byte[] CreateWave(int lengthBytes, sbyte amplitude)
    {
        var data = new byte[lengthBytes];
        for (int i = 0; i < lengthBytes; i++)
        {
            data[i] = unchecked((byte)((i & 2) == 0 ? amplitude : (sbyte)-amplitude));
        }

        return data;
    }

    private static byte[] BuildSvx(
        byte[] body,
        uint oneShotHi = 0,
        uint repeatHi = 0,
        ushort samplesPerSec = 8000,
        byte compression = 0,
        uint volume = 0x10000,
        string? name = null,
        string? auth = null,
        string? copyright = null,
        string? anno = null)
    {
        if (oneShotHi == 0 && repeatHi == 0 && compression == 0)
        {
            oneShotHi = (uint)body.Length;
        }

        using var ms = new MemoryStream();
        ms.Write("FORM"u8);
        ms.Write(new byte[4]); // rozmiar wypełnimy na końcu
        ms.Write("8SVX"u8);

        var vhdr = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(0, 4), oneShotHi);
        BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(4, 4), repeatHi);
        BinaryPrimitives.WriteUInt16BigEndian(vhdr.AsSpan(12, 2), samplesPerSec);
        vhdr[14] = 1; // ctOctave
        vhdr[15] = compression;
        BinaryPrimitives.WriteUInt32BigEndian(vhdr.AsSpan(16, 4), volume);
        WriteChunk(ms, "VHDR"u8, vhdr);

        if (name is not null) WriteChunk(ms, "NAME"u8, Encoding.ASCII.GetBytes(name));
        if (auth is not null) WriteChunk(ms, "AUTH"u8, Encoding.ASCII.GetBytes(auth));
        if (copyright is not null) WriteChunk(ms, "(c) "u8, Encoding.ASCII.GetBytes(copyright));
        if (anno is not null) WriteChunk(ms, "ANNO"u8, Encoding.ASCII.GetBytes(anno));
        WriteChunk(ms, "BODY"u8, body);

        byte[] result = ms.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4, 4), (uint)(result.Length - 8));
        return result;
    }

    private static void WriteChunk(MemoryStream ms, ReadOnlySpan<byte> id, byte[] payload)
    {
        ms.Write(id);
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)payload.Length);
        ms.Write(len);
        ms.Write(payload);
        if ((payload.Length & 1) != 0)
        {
            ms.WriteByte(0);
        }
    }
}
