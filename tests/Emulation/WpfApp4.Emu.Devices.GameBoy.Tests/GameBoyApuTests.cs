using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Tests.Devices.GameBoy;

public sealed class GameBoyApuTests
{
    [Fact]
    public void Power_On_Exposes_Dmg_Register_Masks()
    {
        var apu = new GameBoyApu();
        apu.WriteRegister(0xFF26, 0x80);
        apu.WriteRegister(0xFF11, 0xC5);
        apu.WriteRegister(0xFF14, 0x40);
        apu.WriteRegister(0xFF1A, 0x80);
        apu.WriteRegister(0xFF1C, 0x60);

        Assert.Equal(0xFF, apu.ReadRegister(0xFF11));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF13));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF1D));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF1B));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF20));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF1A));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF1C));
        Assert.Equal(0xF0, apu.ReadRegister(0xFF26));
    }

    [Fact]
    public void Power_Off_Stops_Channels_And_Clears_Control_Registers()
    {
        var apu = new GameBoyApu();
        apu.WriteRegister(0xFF26, 0x80);
        apu.WriteRegister(0xFF12, 0xF0);
        apu.WriteRegister(0xFF14, 0x80);
        apu.WriteRegister(0xFF24, 0x77);

        apu.WriteRegister(0xFF26, 0);

        Assert.Equal(0x70, apu.ReadRegister(0xFF26));
        Assert.Equal(0, apu.ReadRegister(0xFF24));
        Assert.Equal(0, apu.ReadRegister(0xFF25));
        Assert.Equal(0xFF, apu.ReadRegister(0xFF12));
    }

    [Fact]
    public void Wave_Ram_Is_Addressable_While_Apu_Is_Powered_Off()
    {
        var apu = new GameBoyApu();
        apu.WriteRegister(0xFF3F, 0xA5);

        Assert.Equal(0xA5, apu.ReadRegister(0xFF3F));
        Assert.Equal(0, apu.ReadRegister(0xFF30));
    }

    [Fact]
    public void Tick_Produces_Stereo_Samples_At_Configured_Rate()
    {
        var apu = new GameBoyApu(sampleRate: 192_000);
        apu.WriteRegister(0xFF26, 0x80);
        apu.WriteRegister(0xFF24, 0x77);
        apu.WriteRegister(0xFF25, 0x11);
        apu.WriteRegister(0xFF11, 0x80);
        apu.WriteRegister(0xFF12, 0xF0);
        apu.WriteRegister(0xFF13, 0xFE);
        apu.WriteRegister(0xFF14, 0x87);

        for (var i = 0; i < 22; i++) apu.Tick();
        Span<short> samples = stackalloc short[2];

        Assert.Equal(1, apu.ReadStereoSamples(samples));
        Assert.NotEqual(0, samples[0]);
        Assert.Equal(samples[0], samples[1]);
    }

}
