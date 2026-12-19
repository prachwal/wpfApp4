using Xunit;
using WpfApp4.Emu.Machines.Mtx;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public class MtxMachineTests
{
    [Fact]
    public void CreateMtx512_InitializesSuccessfully()
    {
        var machine = MtxMachine.Create(profile: MtxMachine.ProfileMtx512);
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);
        Assert.True(machine.Bus.Is512);
    }

    [Fact]
    public void CreateMtx500_InitializesSuccessfully()
    {
        var machine = MtxMachine.Create(profile: MtxMachine.ProfileMtx500);
        Assert.NotNull(machine);
        Assert.False(machine.Bus.Is512);
    }

    [Fact]
    public void Bus_PageRegisterWrite_StoresValue()
    {
        var bus = new MtxBus(is512: true);
        bus.Out(0x00, 0x8F);
        Assert.Equal(0x8F, bus.PageRegister);
    }
}
