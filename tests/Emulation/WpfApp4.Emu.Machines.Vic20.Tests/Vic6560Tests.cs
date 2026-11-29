using WpfApp4.Emu.Devices.Vic6560;
using System.Text.Json;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>Testy VIC-I przeniesione z personal-004 (MOS6560Tests) i cpu-emulator (Raster/Color/Audio/Input), zaadaptowane do Advance/ReadSamples.</summary>
public sealed class Vic6560Tests
{
    private readonly byte[] _memory = new byte[0x4000];
    private readonly byte[] _colorRam = new byte[0x400];

    private Vic6560 Create(Vic6560Standard standard = Vic6560Standard.Pal) =>
        new(address => _memory[address & 0x3FFF], address => _colorRam[address & 0x3FF], standard);

    [Fact]
    public void Snapshot_RestoresRasterAndAudioState()
    {
        var vic = Create();
        vic.Write(0x0E, 0x0F);
        vic.Advance(12345);
        var snapshot = vic.CaptureState();
        vic.Advance(20000);
        var expected = vic.CaptureState();
        vic.RestoreState(snapshot);
        vic.Advance(20000);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(vic.CaptureState()));
    }

    private static short[] Collect(Vic6560 vic, double seconds)
    {
        var remaining = (long)(vic.ClockHz * seconds);
        var samples = new List<short>((int)(vic.SampleRate * seconds) + 1);
        var chunkCycles = (long)(vic.ClockHz / 4);
        while (remaining > 0)
        {
            var cycles = Math.Min(remaining, chunkCycles);
            vic.Advance(cycles);
            var chunk = new short[(int)Math.Ceiling(cycles * vic.SampleRate / vic.ClockHz) + 1];
            var read = vic.ReadSamples(chunk);
            samples.AddRange(chunk.AsSpan(0, read).ToArray());
            remaining -= cycles;
        }
        return samples.ToArray();
    }

    private static int RisingEdges(short[] samples) =>
        samples.Zip(samples.Skip(1)).Count(pair => pair.First <= 0 && pair.Second > 0);

    [Fact]
    public void Registers_ShouldMirrorEvery16BytesAndRoundTrip()
    {
        var vic = Create();

        vic.Write(0x0F, 0x3C);

        vic.Read(0x0F).Should().Be(0x3C);
        vic.Read(0x1F).Should().Be(0x3C, "offset & 0x0F");
        vic.ScreenColor.Should().Be(3);
        vic.ReverseMode.Should().BeFalse("bit 3 ustawiony = normalne kolory");
    }

    [Fact]
    public void ReverseMode_ShouldBeActiveWhenBit3IsClear()
    {
        var vic = Create();

        vic.Write(0x0F, 0x34);

        vic.ReverseMode.Should().BeTrue();
    }

    [Fact]
    public void ScreenConfiguration_ShouldDecodeOriginColumnsRowsAndCharHeight()
    {
        var vic = Create();

        vic.Write(0x00, 0x8C);
        vic.Write(0x01, 0x26);
        vic.Write(0x02, 0x96);
        vic.Write(0x03, 0x2F);

        vic.Interlace.Should().BeTrue();
        vic.OriginX.Should().Be(0x0C);
        vic.OriginY.Should().Be(0x26);
        vic.Columns.Should().Be(22);
        vic.Rows.Should().Be(23);
        vic.DoubleHeightChars.Should().BeTrue();
        vic.CharHeight.Should().Be(16);
    }

    [Fact]
    public void MatrixBases_ShouldMatchDefaultVic20Layout()
    {
        var vic = Create();

        vic.Write(0x02, 0x96); // bit 7 -> A9
        vic.Write(0x05, 0xF0); // ekran $3C00 | $200, znaki $0000

        vic.ScreenMatrixBase.Should().Be(0x3E00);
        vic.CharMatrixBase.Should().Be(0x0000);
        Vic6560.ToCpuAddress(vic.ScreenMatrixBase).Should().Be(0x1E00, "domyślny ekran VIC-20");
        Vic6560.ToCpuAddress(vic.CharMatrixBase).Should().Be(0x8000, "ROM znaków VIC-20");
    }

    [Fact]
    public void ToCpuAddress_ShouldInvertA13IntoA15()
    {
        Vic6560.ToCpuAddress(0x0000).Should().Be(0x8000);
        Vic6560.ToCpuAddress(0x1FFF).Should().Be(0x9FFF);
        Vic6560.ToCpuAddress(0x2000).Should().Be(0x0000);
        Vic6560.ToCpuAddress(0x3FFF).Should().Be(0x1FFF);
    }

    [Fact]
    public void Colors_ShouldDecodeFrom900EAnd900F()
    {
        var vic = Create();

        vic.Write(0x0E, 0xB5);
        vic.Write(0x0F, 0x1B);

        vic.AuxColor.Should().Be(0x0B);
        vic.Volume.Should().Be(5);
        vic.ScreenColor.Should().Be(1);
        vic.BorderColor.Should().Be(3);
        Assert.Equal(16, Vic6560.Palette.Length);
        Vic6560.Palette.Should().OnlyContain(argb => (argb & 0xFF000000) == 0xFF000000);
    }

    [Theory]
    [InlineData(Vic6560Standard.Pal, 71, 312)]
    [InlineData(Vic6560Standard.Ntsc, 65, 261)]
    public void Raster_ShouldAdvanceOncePerLineAndWrapAtFrame(Vic6560Standard standard, int cyclesPerLine, int lines)
    {
        var vic = Create(standard);

        vic.Advance(cyclesPerLine - 1);
        vic.RasterLine.Should().Be(0);
        vic.Advance(1);
        vic.RasterLine.Should().Be(1);
        vic.Advance((long)cyclesPerLine * (lines - 1));
        vic.RasterLine.Should().Be(0);
        vic.CyclesPerLine.Should().Be(cyclesPerLine);
        vic.RasterLines.Should().Be(lines);
    }

    [Fact]
    public void RasterRegisters_ShouldExposeBits8To1In9004AndBit0In9003()
    {
        var vic = Create();
        vic.Write(0x03, 0x2F);

        vic.Advance(71L * 301); // linia 301 = 0x12D

        vic.Read(0x04).Should().Be(0x96, "301 >> 1");
        vic.Read(0x03).Should().Be(0xAF, "bit 7 = bit 0 rastra, reszta z rejestru");
        vic.Write(0x04, 0x00);
        vic.Read(0x04).Should().Be(0x96, "raster tylko do odczytu");
    }

    [Fact]
    public void Clock_ShouldMatchStandard()
    {
        Create(Vic6560Standard.Pal).ClockHz.Should().Be(1_108_404);
        Create(Vic6560Standard.Ntsc).ClockHz.Should().Be(1_022_727);
        Create(Vic6560Standard.Pal).Name.Should().Be("VIC 6561");
        Create(Vic6560Standard.Ntsc).Name.Should().Be("VIC 6560");
    }

    [Fact]
    public void Inputs_ShouldBeReadableAndIgnoreCpuWrites()
    {
        var vic = Create();
        vic.LightPenX = 0x12;
        vic.LightPenY = 0x34;
        vic.PaddleX = 0x56;
        vic.PaddleY = 0x78;

        for (uint offset = 6; offset <= 9; offset++) vic.Write(offset, 0xFF);

        vic.Read(0x06).Should().Be(0x12);
        vic.Read(0x07).Should().Be(0x34);
        vic.Read(0x08).Should().Be(0x56);
        vic.Read(0x09).Should().Be(0x78);
    }

    [Fact]
    public void Reset_ShouldClearRegistersRasterInputsAndAudio()
    {
        var vic = Create();
        vic.Write(0x02, 0xFF);
        vic.Write(0x0A, 0xFF);
        vic.Write(0x0E, 0x0F);
        vic.PaddleX = 0x56;
        vic.Advance(10_000);

        vic.Reset();

        vic.Columns.Should().Be(0);
        vic.RasterLine.Should().Be(0);
        vic.Read(0x08).Should().Be(0);
        vic.ReadSamples(new short[16]).Should().Be(0);
        for (uint offset = 0; offset < Vic6560.RegisterCount; offset++) vic.Read(offset).Should().Be(0);
    }

    [Fact]
    public void Reset_ShouldClearRenderedFrameAndDimensions()
    {
        var vic = CreateTwoCellScreen(0x05);
        vic.RenderFrame();

        vic.Reset();

        vic.FrameWidth.Should().Be(0);
        vic.FrameHeight.Should().Be(0);
        vic.FrameBuffer.ToArray().Should().OnlyContain(pixel => pixel == 0);
    }

    [Fact]
    public void Advance_ShouldRejectNegativeCycles()
    {
        var vic = Create();

        var act = () => vic.Advance(-1);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Advance_ShouldProduceSamplesAtConfiguredRate()
    {
        var vic = Create();

        vic.Advance((long)(Vic6560.PalClockHz / 10));

        vic.ReadSamples(new short[8_000]).Should().BeInRange(4_405, 4_415, "44100 Hz * 0,1 s");
    }

    [Fact]
    public void Silence_WhenAllGeneratorsDisabled()
    {
        var vic = Create();
        vic.Write(0x0E, 0x0F);

        Collect(vic, 0.05).Should().OnlyContain(sample => sample == 0);
    }

    [Theory]
    [InlineData(0x0A, 256)]
    [InlineData(0x0B, 128)]
    [InlineData(0x0C, 64)]
    public void Voice_ShouldOscillateAtRegisterFrequency(uint register, int divider)
    {
        var vic = Create(Vic6560Standard.Ntsc);
        vic.Write(register, 0xF0);
        vic.Write(0x0E, 0x0F);
        var expected = Vic6560.NtscClockHz / divider / 16;

        var edges = RisingEdges(Collect(vic, 1.0));

        edges.Should().BeCloseTo((int)expected, (uint)Math.Max(3, expected * 0.02));
    }

    [Fact]
    public void Voice1_FrequencyProperty_ShouldUseEnableBitInDivider()
    {
        var vic = Create(Vic6560Standard.Pal);

        vic.Write(0x0A, 0xF0);

        vic.Voice1Enabled.Should().BeTrue();
        vic.Voice1Frequency.Should().BeApproximately(Vic6560.PalClockHz / 256 / 16, 0.01);
    }

    [Fact]
    public void Noise_ShouldBeTwoLevelAndDeterministicAfterReset()
    {
        var vic = Create();
        vic.Write(0x0D, 0xFF);
        vic.Write(0x0E, 0x0F);
        var first = Collect(vic, 0.1);

        vic.Reset();
        vic.Write(0x0D, 0xFF);
        vic.Write(0x0E, 0x0F);
        var second = Collect(vic, 0.1);

        vic.NoiseEnabled.Should().BeTrue();
        first.Distinct().Should().HaveCount(2);
        second.Should().Equal(first);
    }

    [Fact]
    public void Volume_ShouldScaleAmplitude()
    {
        var vic = Create();
        vic.Write(0x0A, 0xF0);

        vic.Write(0x0E, 0x00);
        var silent = Collect(vic, 0.02);
        vic.Write(0x0E, 0x05);
        var quiet = Collect(vic, 0.02);
        vic.Write(0x0E, 0x0F);
        var loud = Collect(vic, 0.02);

        silent.Should().OnlyContain(sample => sample == 0);
        var quietPeak = quiet.Max(sample => Math.Abs((int)sample));
        var loudPeak = loud.Max(sample => Math.Abs((int)sample));
        quietPeak.Should().BeGreaterThan(0);
        loudPeak.Should().Be(quietPeak * 3);
    }

    [Fact]
    public void ReadSamples_ShouldPadWithLastSampleWhenStarved()
    {
        var vic = Create();
        vic.Write(0x0A, 0xF0);
        vic.Write(0x0E, 0x0F);
        vic.Advance(1_000);

        var buffer = new short[200];
        var read = vic.ReadSamples(buffer);

        read.Should().BeLessThan(buffer.Length);
        buffer[read..].ToArray().Should().OnlyContain(sample => sample == buffer[read - 1]);
    }

    private Vic6560 CreateTwoCellScreen(byte colorOfSecondCell)
    {
        var vic = Create();
        vic.Write(0x02, 0x02); // 2 kolumny, ekran od $0000
        vic.Write(0x03, 0x02); // 1 wiersz, znaki 8x8
        vic.Write(0x05, 0x01); // znaki od $0400
        vic.Write(0x0E, 0x40); // pomocniczy 4
        vic.Write(0x0F, 0x1A); // tło 1, normalnie, ramka 2
        _memory[0x0000] = 0x01;
        _memory[0x0001] = 0x01;
        _colorRam[0x000] = 0x06;
        _colorRam[0x001] = colorOfSecondCell;
        _memory[0x0408] = 0b1000_0001; // znak 1, linia 0
        _memory[0x0409] = 0b0001_1011; // znak 1, linia 1 (pary 00 01 10 11)
        return vic;
    }

    [Fact]
    public void RenderFrame_ShouldDrawStandardCellsWithForegroundAndBackground()
    {
        var vic = CreateTwoCellScreen(0x05);

        vic.RenderFrame();

        vic.FrameWidth.Should().Be(16);
        vic.FrameHeight.Should().Be(8);
        var frame = vic.FrameBuffer.ToArray();
        frame[0].Should().Be(Vic6560.Palette[6]);
        frame[1].Should().Be(Vic6560.Palette[1]);
        frame[7].Should().Be(Vic6560.Palette[6]);
        frame[8].Should().Be(Vic6560.Palette[5], "druga komórka bierze kolor z color RAM");
        frame[16 * 2].Should().Be(Vic6560.Palette[1], "linia 2 znaku jest pusta");
    }

    [Fact]
    public void RenderFrame_ShouldSwapColorsInReverseMode()
    {
        var vic = CreateTwoCellScreen(0x05);
        vic.Write(0x0F, 0x12); // bit 3 wyczyszczony

        vic.RenderFrame();

        vic.FrameBuffer[0].Should().Be(Vic6560.Palette[1]);
        vic.FrameBuffer[1].Should().Be(Vic6560.Palette[6]);
    }

    [Fact]
    public void RenderFrame_ShouldDrawMulticolorCellsAsDoubleWidePairs()
    {
        var vic = CreateTwoCellScreen(0x0D); // multicolor, kolor znaku 5

        vic.RenderFrame();

        var line1 = vic.FrameBuffer.Slice(16 + 8, 8).ToArray();
        line1.Should().Equal(
            Vic6560.Palette[1], Vic6560.Palette[1],
            Vic6560.Palette[2], Vic6560.Palette[2],
            Vic6560.Palette[5], Vic6560.Palette[5],
            Vic6560.Palette[4], Vic6560.Palette[4]);
    }

    [Fact]
    public void Advance_ShouldRenderFrameWhenRasterWraps()
    {
        var vic = CreateTwoCellScreen(0x05);

        vic.Advance((long)Vic6560.PalCyclesPerLine * Vic6560.PalRasterLines);

        vic.FrameBuffer.Length.Should().Be(16 * 8);
        vic.FrameBuffer[0].Should().Be(Vic6560.Palette[6]);
    }
}
