using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class Pc5150SwitchTests
{
    [Theory]
    [InlineData(16, 0x00)]
    [InlineData(32, 0x04)]
    [InlineData(48, 0x08)]
    [InlineData(64, 0x0C)]
    [InlineData(640, 0x0C)]
    public void Sw1_EncodesMotherboardMemory(int ramKb, int memoryBits)
    {
        var hardware = new PcHardware(RamKb: ramKb, DriveB: false, Coprocessor: true, MdaAdapter: true);
        Assert.Equal(0x33 | memoryBits, PcSwitches.Sw1(hardware));
    }

    [Fact]
    public void Sw1AndSw2_UseDifferentPpiSelectionsOn5150And5160()
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var hardware = new PcHardware(RamKb: 128, DriveB: true, Coprocessor: true);
        var pc = (PcBus)PcMachine.Create(profile, new byte[0x10000], hardware).Machine.Bus;
        var xt = (PcBus)PcMachine.Create(profile, new byte[0x10000], hardware with { XtSwitches = true }).Machine.Bus;
        foreach (var bus in new[] { pc, xt }) bus.Out(0x63, 0x99);
        pc.Out(0x61, 0xC0);
        Assert.Equal(0x6F, pc.In(0x60));
        xt.Out(0x61, 0x40);
        Assert.Equal(0x0F, xt.In(0x62) & 0x0F);
        xt.Out(0x61, 0x48);
        Assert.Equal(0x06, xt.In(0x62) & 0x0F);
    }

    [Fact]
    public void CombinedBiosAndBasic_MapsAtF6000ThroughResetVector()
    {
        byte[] image = new byte[0xA000];
        image[0] = 0x11; image[0x7FFF] = 0x22; image[0x8000] = 0x33; image[0x9FF0] = 0xF4; image[^1] = 0x44;
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, image);
        var bus = (PcBus)built.Machine.Bus;
        Assert.Equal(0xFF, bus.Read(0xF5FFF));
        Assert.Equal(0x11, bus.Read(0xF6000));
        Assert.Equal(0x22, bus.Read(0xFDFFF));
        Assert.Equal(0x33, bus.Read(0xFE000));
        Assert.Equal(0x44, bus.Read(0xFFFFF));
        built.Machine.Reset();
        built.Machine.Run(1, CancellationToken.None);
        Assert.True(built.Machine.Cpu.Halted);
    }

    [Theory]
    [InlineData(64, 0)]
    [InlineData(128, 2)]
    [InlineData(256, 6)]
    [InlineData(512, 14)]
    [InlineData(576, 16)]
    [InlineData(640, 18)]
    public void MemorySwitches_ReportConfiguredConventionalMemory(int ramKb, int expected)
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var built = PcMachine.Create(profile, new byte[0x10000], new PcHardware(RamKb: ramKb));
        var bus = Assert.IsType<PcBus>(built.Machine.Bus);
        bus.Out(0x63, 0x99);
        bus.Out(0x61, 0xF8); // SW2-5
        int high = bus.In(0x62) & 1;
        bus.Out(0x61, 0xFC); // SW2-1 through SW2-4
        int low = bus.In(0x62) & 0x0F;
        Assert.Equal(expected, low | (high << 4));
    }
}
