namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoRs232AndTapeTests
{
    [Fact]
    public void Rs232PakMapsRegistersAndRestoresState()
    {
        CoCoBus bus = new();
        byte[] rom = new byte[4096];
        rom[0] = 0x42;
        bus.AttachRs232Pak(rom);
        Assert.Equal(0x42, bus.Read(0xC000));
        Assert.Equal(0x42, bus.Read(0xD000));
        bus.Write(0xFF6B, 0x1E);
        bus.Write(0xFF6A, 0x09);
        CoCoBusSnapshot saved = bus.CaptureState();
        bus.Write(0xFF6B, 0);
        bus.RestoreState(saved);
        Assert.Equal(0x1E, bus.Peek(0xFF6B));
        Assert.Equal(0x09, bus.Peek(0xFF6A));
        Assert.Throws<InvalidOperationException>(() => bus.AttachDiskController(new byte[8192]));
        bus.DetachRs232Pak();
        Assert.Equal(0xFF, bus.Read(0xFF6B));
    }

    [Theory]
    [InlineData(CoCoBus.CoCoProfile)]
    [InlineData(CoCoBus.Dragon32Profile)]
    public void TapeRecordsOnlyWhileMotorRuns(string profile)
    {
        CoCoBus bus = new(profile);
        bus.TapeRecorder.Start();
        bus.Advance(100);
        Assert.False(bus.TapeRecorder.HasSignal);
        bus.Write(0xFF21, 0x3C);
        Assert.True(bus.CassetteMotorOn);
        bus.Advance(100);
        Assert.True(bus.TapeRecorder.HasSignal);
        CoCoBusSnapshot state = bus.CaptureState();
        bus.TapeRecorder.Stop();
        bus.RestoreState(state);
        Assert.True(bus.TapeRecorder.IsRecording);
        Assert.True(bus.TapeRecorder.ToWave(CoCoBus.ClockHz).Length > 44);
    }
}
