using System.Buffers.Binary;
using System.IO;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Modules.Apple2.Services;

namespace WpfApp4.Modules.Apple2.Tests;

public sealed class Apple2TapeSessionTests
{
    [Fact]
    public void InsertsPlaysStopsAndEjectsWav()
    {
        using Apple2EmulatorSession session = new();
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.wav");

        try
        {
            File.WriteAllBytes(path, CreateWav());
            session.InsertTape(path);
            Assert.Equal(path, session.ReadTapeStatus().Path);
            Assert.Equal(CassetteMode.Stopped, session.ReadTapeStatus().Mode);
            Assert.Equal(TimeSpan.Zero, session.ReadTapeStatus().Position);

            Assert.True(session.ControlTape("play"));
            session.StepFrame();
            Apple2TapeStatus playing = session.ReadTapeStatus();
            Assert.Equal(CassetteMode.Playing, playing.Mode);
            Assert.True(playing.Position > TimeSpan.Zero);

            Assert.True(session.ControlTape("stop"));
            session.StepFrame();
            Assert.Equal(CassetteMode.Stopped, session.ReadTapeStatus().Mode);
            Assert.Equal(playing.Position, session.ReadTapeStatus().Position);

            Assert.True(session.ControlTape("eject"));
            Assert.Null(session.ReadTapeStatus().Path);
            Assert.False(session.ControlTape("play"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MalformedReplacementLeavesMountedTapePlaying()
    {
        using Apple2EmulatorSession session = new();
        string path = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.wav");
        string malformed = Path.Combine(Path.GetTempPath(), $"apple2-{Guid.NewGuid():N}.wav");

        try
        {
            File.WriteAllBytes(path, CreateWav());
            File.WriteAllBytes(malformed, new byte[44]);
            session.InsertTape(path);
            Assert.True(session.ControlTape("play"));
            session.StepFrame();
            Apple2TapeStatus before = session.ReadTapeStatus();

            Assert.Throws<InvalidDataException>(() => session.InsertTape(malformed));
            Assert.Equal(before, session.ReadTapeStatus());
            session.StepFrame();
            Assert.True(session.ReadTapeStatus().Position > before.Position);
        }
        finally
        {
            File.Delete(malformed);
            File.Delete(path);
        }
    }

    private static byte[] CreateWav()
    {
        const int samples = 2_048;
        byte[] header = WavInfo.EmptyHeader(8_000);
        byte[] wav = new byte[header.Length + samples];
        header.CopyTo(wav, 0);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples);
        wav.AsSpan(header.Length).Fill(0xC0);
        return wav;
    }
}
