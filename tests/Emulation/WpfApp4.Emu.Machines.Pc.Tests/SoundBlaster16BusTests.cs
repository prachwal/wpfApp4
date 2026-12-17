using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class SoundBlaster16BusTests
{
    [Fact]
    public void WordRecording_UsesSelectedHighDmaChannelAndRaisesSelectedIrq()
    {
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var bus = Assert.IsType<AtBus>(PcAtMachine.Create(profile, null, PcAtHardware.Default with
        {
            SoundBlaster = true,
            SoundBlasterJumpers = new SoundBlasterConfig(0x240, 5, 1, SoundBlasterModel.Sb16, 6),
            CmosDirectory = AtTestSupport.TempCmosDirectory()
        }).Machine.Bus);
        const uint address = 0x2000;
        // Channel 6 is word-addressed. The address register holds the byte offset divided by two.
        bus.Out(0xD4, 0x06);
        bus.Out(0xD6, 0x46);
        bus.Out(0xD8, 0);
        bus.Out(0xC8, 0);
        bus.Out(0xC8, 0x10);
        bus.Out(0x89, 0);
        bus.Out(0xD8, 0);
        bus.Out(0xCA, 0);
        bus.Out(0xCA, 0);
        bus.Out(0xD4, 0x02);
        bus.Out(0x246, 1);
        bus.Out(0x246, 0);
        Assert.Equal(0xAA, bus.In(0x24A));
        void Write(byte value) { bus.Out(0x24C, value); bus.Advance(500); }
        Write(0x41); Write(0xAC); Write(0x44);
        bus.SoundBlaster!.WriteInputSamples([16_384]);
        Write(0xB8); Write(0x10); Write(0); Write(0);
        bus.Advance(5_000);
        Assert.Equal(0, bus.Read(address));
        Assert.Equal(0x40, bus.Read(address + 1));
        Assert.True(bus.SoundBlaster.IrqPending);
        Assert.NotEqual(0, bus.InterruptController.Master.RequestRegister & 0x20);
        bus.Out(0x244, 0x82);
        Assert.Equal(0x22, bus.In(0x245));
        bus.In(0x24F);
        Assert.False(bus.SoundBlaster.IrqPending);
    }
}
