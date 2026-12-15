using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class AtBusNetworkMouseSaveStateTests
{
    private static AtBus Build(Ne2000Config? network = null, bool mouse = true) =>
        new(profile: "pc5170-ega", bios: PcAtMachine.CreateTestBios(), ne2000: network, virtMouse: mouse);

    [Fact]
    public void RestoresNetworkAndPendingMouseBeforePic()
    {
        var config = new Ne2000Config(BasePort: 0x320);
        var bus = Build(config);
        bus.Out(0x320, 0x22);
        bus.Out(0x32F, 0x40);
        bus.Out(0x328, 0); bus.Out(0x329, 0x40);
        bus.Out(0x32A, 2); bus.Out(0x32B, 0);
        bus.Out(0x320, 0x12);
        bus.Out(0x330, 0xA1); bus.Out(0x330, 0xB2);
        bus.Out(0x310, 1);
        bus.VirtMouse!.SetState(0x1234, 0x5678, 3);
        var saved = bus.CaptureState();
        Assert.True(saved.Ne2000!.IrqAsserted);
        Assert.True(saved.VirtMouse!.HasPendingHostState);

        var copy = Build(config);
        copy.RestoreState(saved);
        copy.Advance(100);
        bus.Advance(100);
        Assert.Equal(bus.CaptureState().Pic, copy.CaptureState().Pic);
        Assert.Equal(bus.In(0x310), copy.In(0x310));
        Assert.Equal(bus.In(0x312), copy.In(0x312));
        copy.Out(0x328, 0); copy.Out(0x329, 0x40);
        Assert.Equal(0xA1, copy.In(0x330));
        Assert.Equal(0xB2, copy.In(0x330));
    }

    [Fact]
    public void RejectsMismatchedNetworkAndMouseBeforeChangingRam()
    {
        var bus = Build(new Ne2000Config(BasePort: 0x320));
        var saved = bus.CaptureState();
        var wrong = Build(new Ne2000Config(BasePort: 0x340));
        wrong.Write(0x500, 0xA5);
        Assert.Throws<InvalidDataException>(() => wrong.RestoreState(saved));
        Assert.Equal(0xA5, wrong.Read(0x500));
        var noMouse = Build(new Ne2000Config(BasePort: 0x320), mouse: false);
        Assert.Throws<InvalidDataException>(() => noMouse.RestoreState(saved));
        var external = Build(new Ne2000Config(BasePort: 0x320, BackendKind: NetworkBackendFactory.NetHub));
        Assert.True(external.SaveStateSupported);
        var externalState = external.CaptureState();
        external.RestoreState(externalState);
    }

    [Fact]
    public void XtRestoresVirtualMouseAndRejectsMissingDevice()
    {
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        var bios = new byte[0x2000];
        var machine = PcMachine.Create(profile, bios, new PcHardware(VirtMouse: true));
        var bus = (PcBus)machine.Machine.Bus;
        bus.Out(0x310, 1);
        bus.VirtMouse!.SetState(0x1234, 0x5678, 3);
        var state = PcSaveState.Capture(PcMachine.ProfileName, 0, machine);
        var copy = PcMachine.Create(profile, bios, new PcHardware(VirtMouse: true));
        PcSaveState.Deserialize(state.Serialize()).RestoreTo(copy);
        var restored = (PcBus)copy.Machine.Bus;
        Assert.Equal(bus.VirtMouse.CaptureState(), restored.VirtMouse!.CaptureState());
        var noMouse = PcMachine.Create(profile, bios);
        Assert.Throws<InvalidDataException>(() => state.RestoreTo(noMouse));
    }
}
