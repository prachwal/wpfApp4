using System;
using System.Buffers.Binary;
using System.IO;
using WpfApp4.Emu.Devices.Cassette;

namespace WpfApp4.Emu.Machines.Apple2.Tests;

public sealed class Apple2CassetteTests
{
    [Fact]
    public void CpuReadsInvertedWavSignalFromInputAndMirror()
    {
        byte[] rom = new byte[Apple2Machine.RomLength];
        byte[] pollInputs =
        [
            0xAD, 0x60, 0xC0, // LDA $C060
            0x85, 0x00,       // STA $00
            0xAD, 0x68, 0xC0, // LDA $C068
            0x85, 0x01,       // STA $01
            0x4C, 0x00, 0xE0, // JMP $E000
        ];
        pollInputs.CopyTo(rom, 0);
        rom[0x1FFD] = 0xE0;
        Apple2Machine apple = Apple2Machine.Create(rom);
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.wav");

        try
        {
            File.WriteAllBytes(path, CreateWav());
            apple.Cassette.Insert(path);
            apple.Machine.Run(1_000, CancellationToken.None);
            Assert.Equal(0x80, apple.Bus.Peek(0x00) & 0x80);
            Assert.Equal(0x80, apple.Bus.Peek(0x01) & 0x80);

            apple.Cassette.Play();
            apple.Machine.Run(1_000, CancellationToken.None);
            Assert.Equal(0x00, apple.Bus.Peek(0x00) & 0x80);
            Assert.Equal(0x00, apple.Bus.Peek(0x01) & 0x80);

            apple.Machine.Run(17_000, CancellationToken.None);
            Assert.Equal(0x80, apple.Bus.Peek(0x00) & 0x80);
            Assert.Equal(0x80, apple.Bus.Peek(0x01) & 0x80);
        }
        finally
        {
            apple.Cassette.Eject();
            File.Delete(path);
        }
    }

    [Fact]
    public void CassetteOutputTogglesOnReadAndWriteButNotPeek()
    {
        Apple2Machine apple = Apple2Machine.Create(new byte[Apple2Machine.RomLength]);

        Assert.False(apple.Cassette.OutputLevel);
        apple.Bus.Read(0xC020);
        Assert.True(apple.Cassette.OutputLevel);
        apple.Bus.Peek(0xC020);
        Assert.True(apple.Cassette.OutputLevel);
        apple.Bus.Write(0xC02F, 0x00);
        Assert.False(apple.Cassette.OutputLevel);
    }

    [Fact]
    public void RecordingWritesValidWavThatCanBePlayedBack()
    {
        Apple2Machine apple = Apple2Machine.Create(new byte[Apple2Machine.RomLength]);
        string path = Path.Combine(Path.GetTempPath(), $"apple2-record-{Guid.NewGuid():N}.wav");

        try
        {
            apple.Cassette.Insert(path, writable: true);
            apple.Cassette.Record();

            apple.Bus.Read(0xC020);
            apple.Cassette.Advance(40_000);
            apple.Bus.Write(0xC02F, 0x00);
            apple.Cassette.Advance(40_000);
            apple.Cassette.Stop();

            byte[] recorded = File.ReadAllBytes(path);
            WavInfo info;
            using (var stream = new MemoryStream(recorded)) info = WavInfo.Read(stream);
            Assert.Equal(1, info.Channels);
            Assert.Equal(8, info.BitsPerSample);
            Assert.Equal(22_050, info.SampleRate);
            Assert.True(info.Frames > 0);
            byte[] samples = recorded.AsSpan((int)info.DataOffset, (int)info.DataLength).ToArray();
            Assert.Contains((byte)0xC0, samples);
            Assert.Contains((byte)0x40, samples);

            apple.Cassette.Eject();
            apple.Cassette.Insert(path);
            apple.Cassette.Play();
            apple.Cassette.Advance(1_000);
            Assert.Equal(0x00, apple.Cassette.ReadInput() & 0x80);
        }
        finally
        {
            apple.Cassette.Eject();
            File.Delete(path);
        }
    }

    private static byte[] CreateWav()
    {
        const int halfWaveSamples = 128;
        byte[] header = WavInfo.EmptyHeader(8_000);
        byte[] wav = new byte[header.Length + 2 * halfWaveSamples];
        header.CopyTo(wav, 0);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), wav.Length - header.Length);
        wav.AsSpan(header.Length, halfWaveSamples).Fill(0xC0);
        wav.AsSpan(header.Length + halfWaveSamples).Fill(0x40);
        return wav;
    }
}
