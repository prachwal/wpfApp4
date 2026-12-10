using System.Buffers.Binary;
using System.Text;
using WpfApp4.Emu.Music.Contracts;
using WpfApp4.Emu.Music.Paula;

namespace WpfApp4.Emu.Music.Paula.Tests;

public sealed class ModFormatTests
{
    private const int Rate = 44_100;

    [Theory]
    [InlineData("M.K.", "song.mod", true)]
    [InlineData("M!K!", "mod.song", true)]
    [InlineData("FLT4", "song.mod", true)]
    [InlineData("4CHN", "song.mod", true)]
    [InlineData("4FLT", "song.mod", true)]
    [InlineData("6CHN", "song.mod", true)]
    [InlineData("8CHN", "song.mod", true)]
    [InlineData("FLT8", "song.mod", true)]
    [InlineData("CD81", "song.mod", true)]
    [InlineData("OCTA", "song.mod", true)]
    [InlineData("TDZ1", "song.mod", true)]
    [InlineData("TDZ8", "song.mod", true)]
    public void Probe_AcceptsValid4ChAndKnownMultiChTags(string tag, string fileName, bool expected)
    {
        byte[] data = BuildMod31(tag: tag);
        Assert.Equal(expected, new ModFormat().Probe(data, fileName));
    }

    [Theory]
    [InlineData("6CHN")]
    [InlineData("8CHN")]
    [InlineData("FLT8")]
    [InlineData("CD81")]
    [InlineData("OCTA")]
    [InlineData("TDZ1")]
    [InlineData("TDZ8")]
    public void Load_RejectsMultiChannelModWithClearPolishMessage(string tag)
    {
        byte[] data = BuildMod31(tag: tag);

        var ex = Assert.Throws<MusicFormatException>(() => new ModFormat().Load(data, "multi.mod"));
        Assert.Contains("4-kanałowe", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Probe_AcceptsValid15SampleSoundTracker_AndRejectsInvalid()
    {
        byte[] valid = BuildMod15();
        var format = new ModFormat();

        Assert.True(format.Probe(valid, "st.mod"));
        Assert.False(format.Probe(valid, "st.bin"));

        byte[] badVol = (byte[])valid.Clone();
        badVol[20 + 25] = 65;
        Assert.False(format.Probe(badVol, "st.mod"));

        byte[] badLen = (byte[])valid.Clone();
        badLen[470] = 0;
        Assert.False(format.Probe(badLen, "st.mod"));

        byte[] badPat = (byte[])valid.Clone();
        badPat[472] = 64; // patternCount = 65 > 64
        Assert.False(format.Probe(badPat, "st.mod"));

        Assert.False(format.Probe(valid.AsSpan(..(600 + 1024 - 1)), "st.mod"));
        Assert.False(format.Probe(new byte[16], "tiny.mod"));
    }

    [Fact]
    public void Load_ParsesMetadata_15SampleAnd31Sample()
    {
        byte[] mod31 = BuildMod31(title: "Test Mod 31");
        using IMusicPlayer p31 = new ModFormat().Load(mod31, "test.mod");

        Assert.Equal("Test Mod 31", p31.Info.Title);
        Assert.Equal(MusicChip.Paula, p31.Info.Chip);
        Assert.Equal(1, p31.Info.Songs);
        Assert.Equal(1, p31.CurrentSong);
        Assert.Equal(["AUD0 (L)", "AUD1 (P)", "AUD2 (P)", "AUD3 (L)"], p31.VoiceNames);
        Assert.NotNull(p31.Info.Duration);
        Assert.Equal(TimeSpan.Zero, p31.Position);

        byte[] mod15 = BuildMod15(title: "SoundTracker 15");
        using IMusicPlayer p15 = new ModFormat().Load(mod15, "st.mod");
        Assert.Equal("SoundTracker 15", p15.Info.Title);
        Assert.Contains("SoundTracker", p15.Info.Format, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_RejectsTruncatedFiles()
    {
        byte[] mod = BuildMod31();
        var format = new ModFormat();

        Assert.Throws<MusicFormatException>(() => format.Load([], "a.mod"));
        Assert.Throws<MusicFormatException>(() => format.Load(mod[..500], "a.mod"));
        Assert.Throws<MusicFormatException>(() => format.Load(mod[..1500], "a.mod"));
    }

    [Fact]
    public void Render_ProducesAudioAndSeparatesVoices()
    {
        byte[] square = CreateWaveSample(64, 64);
        byte[] mod = BuildMod31(
            sample1: square,
            configurePattern: (pat, writeCell) =>
            {
                // Kanał 0 i 2 grają nutę C-2 (okres 428), kanały 1 i 3 są ciche.
                writeCell(0, 0, 0, 1, 428, 0, 0);
                writeCell(0, 0, 2, 1, 428, 0, 0);
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "voices.mod");
        var master = new short[4096];
        var voices = new[] { new short[4096], new short[4096], new short[4096], new short[4096] };

        player.Render(master, voices, master.Length);

        Assert.Contains(master, static s => s != 0);
        Assert.Contains(voices[0], static s => s != 0);
        Assert.All(voices[1], static s => Assert.Equal(0, s));
        Assert.Contains(voices[2], static s => s != 0);
        Assert.All(voices[3], static s => Assert.Equal(0, s));
        Assert.True(player.Position > TimeSpan.Zero);
    }

    [Fact]
    public void Render_OneShotSamplePlaysThenBecomesSilent_WhileLoopingSampleContinues()
    {
        // Krótka próbka: 32 bajty przy okresie 214 -> ok. 32 * 428 = 13696 cykli (~1.9 ms = ~85 ramek przy 44.1 kHz).
        byte[] wave = CreateWaveSample(32, 60);

        byte[] oneShotMod = BuildMod31(
            sample1: wave,
            loopStartWords: 0,
            loopLengthWords: 1,
            configurePattern: (_, writeCell) => writeCell(0, 0, 0, 1, 214, 0, 0));

        using IMusicPlayer oneShot = new ModFormat().Load(oneShotMod, "oneshot.mod");
        var buf1 = new short[4096];
        oneShot.Render(buf1, null, buf1.Length);

        Assert.Contains(buf1[..500], static s => s != 0);
        Assert.All(buf1[1000..], static s => Assert.Equal(0, s));

        byte[] loopMod = BuildMod31(
            sample1: wave,
            loopStartWords: 0,
            loopLengthWords: 16,
            configurePattern: (_, writeCell) => writeCell(0, 0, 0, 1, 214, 0, 0));

        using IMusicPlayer looping = new ModFormat().Load(loopMod, "loop.mod");
        var buf2 = new short[4096];
        looping.Render(buf2, null, buf2.Length);

        Assert.Contains(buf2[2000..], static s => s != 0);
    }

    [Fact]
    public void ChipRevision_AndLedFilterEffect_ControlFilterRegister()
    {
        byte[] wave = CreateWaveSample(64, 60);
        byte[] mod = BuildMod31(
            sample1: wave,
            configurePattern: (_, writeCell) =>
            {
                writeCell(0, 0, 0, 1, 428, 0xE, 0x00); // E00: filtr LED ON
                writeCell(0, 4, 0, 0, 0, 0xE, 0x01);   // E01: filtr LED OFF
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "filter.mod");
        var rev = Assert.IsAssignableFrom<IChipRevisionSelectable>(player);
        Assert.Equal(["Auto", "A500 (Filtr LED)", "A1200 (Bez filtra)"], rev.AvailableChipRevisions);
        Assert.Equal("Auto", rev.SelectedChipRevision);

        var master = new short[1024];
        // Wiersz 0 (E00) -> filtr ON
        player.Render(master, null, master.Length);
        Assert.Equal(1, GetRegister(player, "FILTER"));

        // Przejście przez wiersz 4 (E01): przy speed=6, BPM=125 jeden wiersz = 6 * 0.02 s = 5292 próbki.
        player.Render(new short[25_000], null, 25_000);
        Assert.Equal(0, GetRegister(player, "FILTER"));

        // A500 wymusza filtr ON mimo E01
        rev.SelectChipRevision("A500 (Filtr LED)");
        Assert.Equal(1, GetRegister(player, "FILTER"));

        // A1200 wymusza filtr OFF nawet po restarcie na wiersz 0 z E00
        rev.SelectChipRevision("A1200 (Bez filtra)");
        player.Restart();
        player.Render(master, null, master.Length);
        Assert.Equal(0, GetRegister(player, "FILTER"));
    }

    [Fact]
    public void Effects_ModifyRegistersAndFlow_AndMeasureDurationReflectsJumpAndBpm()
    {
        byte[] wave = CreateWaveSample(64, 60);
        byte[] mod = BuildMod31(
            sample1: wave,
            loopStartWords: 0,
            loopLengthWords: 32,
            configurePattern: (_, writeCell) =>
            {
                writeCell(0, 0, 0, 1, 428, 0xF, 0x03); // Speed = 3
                writeCell(0, 0, 1, 1, 428, 0xC, 0x20); // C20: głośność = 32
                writeCell(0, 1, 0, 0, 0, 0x1, 0x04);   // 104: porta up
                writeCell(0, 2, 0, 0, 0, 0xB, 0x00);   // B00: skok na pozycję 0 (koniec pętli po 3 wierszach!)
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "fx.mod");

        // 3 wiersze * 3 tiki * (2.5 / 125) s = 9 * 0.02 = 0.18 s
        Assert.NotNull(player.Info.Duration);
        Assert.InRange(player.Info.Duration!.Value.TotalSeconds, 0.17, 0.19);

        var master = new short[1024];
        player.Render(master, null, master.Length);

        Assert.Equal(32, GetRegister(player, "AUD1VOL"));
        var regs = player.ReadRegisters();
        Assert.Equal(10, regs.Count);
        Assert.Equal("AUD0PER", regs[0].Name);
        Assert.Equal("DMACON", regs[8].Name);
        Assert.Equal("FILTER", regs[9].Name);
        Assert.True((GetRegister(player, "DMACON") & 0x03) == 0x03);
    }

    [Fact]
    public void Effects_PatternLoopE6x_RepeatsBeforeSongLoop()
    {
        byte[] wave = CreateWaveSample(64, 60);
        byte[] mod = BuildMod31(
            sample1: wave,
            configurePattern: (_, writeCell) =>
            {
                writeCell(0, 0, 0, 1, 428, 0xE, 0x60); // E60: punkt pętli wiersz 0
                writeCell(0, 1, 0, 0, 0, 0xE, 0x62);   // E62: powtórz 2 razy (łącznie 3 przejścia wierszy 0..1 = 6 wierszy)
                writeCell(0, 2, 0, 0, 0, 0xB, 0x00);   // B00: koniec utworu
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "e6x.mod");

        // (3 * 2 wiersze + 1 wiersz skoku = 7 wierszy) * 6 tików * 0.02 s = 0.84 s
        Assert.NotNull(player.Info.Duration);
        Assert.InRange(player.Info.Duration!.Value.TotalSeconds, 0.82, 0.86);
    }

    [Fact]
    public void Effects_SampleOffset9xx_TonePorta3xx_Arpeggio0xy_AndBcdBreakDxx()
    {
        // Próbka z ciszą w pierwszych 256 bajtach i falą w bajtach 256..319: 901 przeskakuje ciszę!
        var wave = new byte[320];
        CreateWaveSample(64, 60).CopyTo(wave, 256);

        byte[] mod = BuildMod31(
            sample1: wave,
            loopStartWords: 128,
            loopLengthWords: 32,
            configurePattern: (_, writeCell) =>
            {
                // Wiersz 0 ch0: próbka 1 z 901 (offset 256) + BPM 150 (F96) na ch1
                writeCell(0, 0, 0, 1, 428, 0x9, 0x01);
                writeCell(0, 0, 1, 0, 0, 0xF, 0x96);
                // Wiersz 1 ch0: tone porta 3xx do okresu 214 z prędkością 10
                writeCell(0, 1, 0, 0, 214, 0x3, 0x10);
                // Wiersz 2 ch0: arpeggio 037 (bez efektu 000 w kolejnych)
                writeCell(0, 2, 0, 0, 0, 0x0, 0x37);
                // Wiersz 3 ch0: note cut na tiku 2 (EC2) i break BCD D10 (wiersz 10)
                writeCell(0, 3, 0, 0, 0, 0xE, 0xC2);
                writeCell(0, 3, 1, 0, 0, 0xD, 0x10);
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "morefx.mod");
        var master = new short[1024];
        player.Render(master, null, master.Length);
        Assert.Contains(master, static s => s != 0);

        // Po 1 wierszu + kilku tikach tone porta przesuwa okres z 428 w dół (mniejsza wartość niż 428 = 0xAC)
        player.Render(new short[5000], null, 5000);
        // Po przejściu przez wiersz 3 (EC2) głośność kanału 0 zostaje wyzerowana
        player.Render(new short[12_000], null, 12_000);
        Assert.Equal(0, GetRegister(player, "AUD0VOL"));
    }

    [Fact]
    public void Restart_ReproducesIdenticalSamples()
    {
        byte[] wave = CreateWaveSample(64, 60);
        byte[] mod = BuildMod31(
            sample1: wave,
            loopStartWords: 0,
            loopLengthWords: 32,
            configurePattern: (_, writeCell) =>
            {
                writeCell(0, 0, 0, 1, 428, 0x4, 0x42);
                writeCell(0, 4, 1, 1, 320, 0xA, 0x02);
            });

        using IMusicPlayer player = new ModFormat().Load(mod, "restart.mod");
        var first = new short[Rate / 4];
        var second = new short[Rate / 4];

        player.Render(first, null, first.Length);
        player.Restart();
        player.Render(second, null, second.Length);

        Assert.Equal(first, second);
    }

    private static byte GetRegister(IMusicPlayer player, string name) =>
        player.ReadRegisters().First(r => r.Name == name).Value;

    private static byte[] CreateWaveSample(int lengthBytes, sbyte amplitude)
    {
        var data = new byte[lengthBytes];
        for (int i = 0; i < lengthBytes; i++)
        {
            sbyte val = (i & 4) == 0 ? amplitude : (sbyte)-amplitude;
            data[i] = unchecked((byte)val);
        }

        return data;
    }

    private static byte[] BuildMod31(
        string title = "Synthetic",
        string tag = "M.K.",
        byte[]? sample1 = null,
        ushort loopStartWords = 0,
        ushort loopLengthWords = 1,
        Action<byte[], Action<int, int, int, byte, ushort, byte, byte>>? configurePattern = null)
    {
        sample1 ??= CreateWaveSample(32, 50);
        int patternCount = 1;
        var mod = new byte[1084 + patternCount * 1024 + sample1.Length];

        Encoding.ASCII.GetBytes(title.PadRight(20)[..20]).CopyTo(mod, 0);

        // Sample 1 header at offset 20
        BinaryPrimitives.WriteUInt16BigEndian(mod.AsSpan(20 + 22, 2), (ushort)(sample1.Length / 2));
        mod[20 + 24] = 0;  // finetune
        mod[20 + 25] = 64; // volume
        BinaryPrimitives.WriteUInt16BigEndian(mod.AsSpan(20 + 26, 2), loopStartWords);
        BinaryPrimitives.WriteUInt16BigEndian(mod.AsSpan(20 + 28, 2), loopLengthWords);

        mod[950] = 1;   // songLength
        mod[951] = 127; // restartPos
        mod[952] = 0;   // order 0 -> pattern 0
        Encoding.ASCII.GetBytes(tag).CopyTo(mod, 1080);

        void WriteCell(int pat, int row, int ch, byte smp, ushort per, byte fx, byte param)
        {
            int off = 1084 + (pat * 64 + row) * 16 + ch * 4;
            mod[off] = (byte)((smp & 0xF0) | ((per >> 8) & 0x0F));
            mod[off + 1] = (byte)(per & 0xFF);
            mod[off + 2] = (byte)(((smp & 0x0F) << 4) | (fx & 0x0F));
            mod[off + 3] = param;
        }

        configurePattern?.Invoke(mod, WriteCell);
        sample1.CopyTo(mod, 1084 + patternCount * 1024);
        return mod;
    }

    private static byte[] BuildMod15(string title = "ST15", byte[]? sample1 = null)
    {
        sample1 ??= CreateWaveSample(32, 50);
        var mod = new byte[600 + 1024 + sample1.Length];

        Encoding.ASCII.GetBytes(title.PadRight(20)[..20]).CopyTo(mod, 0);
        BinaryPrimitives.WriteUInt16BigEndian(mod.AsSpan(20 + 22, 2), (ushort)(sample1.Length / 2));
        mod[20 + 25] = 64;
        BinaryPrimitives.WriteUInt16BigEndian(mod.AsSpan(20 + 28, 2), 1);

        mod[470] = 1;   // songLength
        mod[471] = 120; // bpm
        mod[472] = 0;   // order 0

        // Wiersz 0 kanał 0: próbka 1, okres 428
        int off = 600;
        mod[off] = 0x01;
        mod[off + 1] = 0xAC;
        mod[off + 2] = 0x10;
        mod[off + 3] = 0x00;

        sample1.CopyTo(mod, 600 + 1024);
        return mod;
    }
}
