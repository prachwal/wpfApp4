using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class GameBoyApuStateTests
{
    [Fact]
    public void Capture_And_Restore_Preserves_Channels_Sequencer_And_Wave_Ram()
    {
        var apu = new GameBoyApu(sampleRate: 192_000);
        apu.WriteRegister(0xFF30, 0xA5);
        apu.WriteRegister(0xFF31, 0x3C);
        apu.WriteRegister(0xFF26, 0x80);
        apu.WriteRegister(0xFF24, 0x77);
        apu.WriteRegister(0xFF25, 0xFF);
        apu.WriteRegister(0xFF10, 0x17);
        apu.WriteRegister(0xFF11, 0x80);
        apu.WriteRegister(0xFF12, 0xA3);
        apu.WriteRegister(0xFF13, 0xF0);
        apu.WriteRegister(0xFF14, 0x87);
        apu.WriteRegister(0xFF1A, 0x80);
        apu.WriteRegister(0xFF1C, 0x20);
        apu.WriteRegister(0xFF1D, 0xF8);
        apu.WriteRegister(0xFF1E, 0x87);
        apu.WriteRegister(0xFF21, 0xB2);
        apu.WriteRegister(0xFF22, 0x25);
        apu.WriteRegister(0xFF23, 0x80);
        for (var i = 0; i < 10_000; i++) apu.Tick();
        Span<short> discard = stackalloc short[1024];
        while (apu.ReadStereoSamples(discard) > 0) { }
        var state = apu.CaptureState();

        for (var i = 0; i < 97; i++) apu.Tick();
        Span<short> expected = stackalloc short[8];
        var expectedCount = apu.ReadStereoSamples(expected);
        var expectedState = apu.CaptureState();
        apu.RestoreState(state);
        Assert.Equal(0xA5, apu.ReadRegister(0xFF30));
        Assert.Equal(0x3C, apu.ReadRegister(0xFF31));

        for (var i = 0; i < 97; i++) apu.Tick();
        Span<short> actual = stackalloc short[8];
        var actualCount = apu.ReadStereoSamples(actual);

        Assert.Equal(expectedCount, actualCount);
        Assert.Equal(expected[..(expectedCount * 2)].ToArray(), actual[..(actualCount * 2)].ToArray());
        Assert.Equal(expectedState, apu.CaptureState());
    }

    [Fact]
    public void RestoreState_Rejects_Invalid_Data_Without_Changing_Current_State()
    {
        var apu = new GameBoyApu();
        var before = apu.CaptureState();
        var invalid = before[..^1];

        Assert.Throws<ArgumentException>(() => apu.RestoreState(invalid));
        Assert.Equal(before, apu.CaptureState());
    }
}
