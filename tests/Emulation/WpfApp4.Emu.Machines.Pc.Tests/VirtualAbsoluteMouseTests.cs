using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class VirtualAbsoluteMouseTests
{
    [Fact]
    public void SignatureAndMetadata_MatchHardwareContract()
    {
        var mouse = new VirtualAbsoluteMouse();

        Assert.Equal("Virtual absolute mouse", mouse.Name);
        Assert.Equal([new PortRange(0x310, 0x317)], mouse.Ports);
        Assert.False(mouse.Enabled);
        Assert.Equal((byte)'W', mouse.In(0x316));
        Assert.Equal((byte)'M', mouse.In(0x317));
        Assert.Equal((byte)0xFF, mouse.In(0x318));
    }

    [Fact]
    public void SetState_LatchesAtomicallyOnStatusRead_AndClearsDirty()
    {
        var mouse = new VirtualAbsoluteMouse();

        Assert.Equal((byte)0x01, mouse.In(0x310));

        mouse.SetState(0x1234, 0xABCD, 0xF5); // bits > 2 masked out -> 0x05

        // First status read sees present (0x01) + dirty (0x02), latches values, clears dirty.
        Assert.Equal((byte)0x03, mouse.In(0x310));
        Assert.Equal((byte)0x01, mouse.In(0x310));

        // Note: second In(0x310) above latched the same state; verify mid-read isolation:
        mouse.SetState(0x9999, 0x8888, 0x02);
        // Without reading 0x310 again, latched registers must still hold 0x1234, 0xABCD, 0x05.
        Assert.Equal((byte)0x34, mouse.In(0x311));
        Assert.Equal((byte)0x12, mouse.In(0x312));
        Assert.Equal((byte)0xCD, mouse.In(0x313));
        Assert.Equal((byte)0xAB, mouse.In(0x314));
        Assert.Equal((byte)0x05, mouse.In(0x315));

        // Reading 0x310 latches the new state.
        Assert.Equal((byte)0x03, mouse.In(0x310));
        Assert.Equal((byte)0x99, mouse.In(0x311));
        Assert.Equal((byte)0x99, mouse.In(0x312));
        Assert.Equal((byte)0x88, mouse.In(0x313));
        Assert.Equal((byte)0x88, mouse.In(0x314));
        Assert.Equal((byte)0x02, mouse.In(0x315));
    }

    [Fact]
    public void SetState_SameValues_DoesNotSetDirtyOrFireIrq()
    {
        int irqs = 0;
        var mouse = new VirtualAbsoluteMouse(() => irqs++);
        mouse.Out(0x310, 1);

        mouse.SetState(100, 200, 1);
        Assert.Equal((byte)0x03, mouse.In(0x310));
        mouse.Advance(10);
        Assert.Equal(1, irqs);

        // Identical state (even with masked upper button bits) should not trigger dirty or IRQ.
        mouse.SetState(100, 200, 0x81);
        Assert.Equal((byte)0x01, mouse.In(0x310));
        mouse.Advance(10);
        Assert.Equal(1, irqs);
    }

    [Fact]
    public void Irq12_FiresOnlyWhenEnabled_AndReplaysDirtyOnEnable()
    {
        int irqs = 0;
        var mouse = new VirtualAbsoluteMouse(() => irqs++);

        // Disabled initially: state change sets dirty, Advance must not fire IRQ.
        mouse.SetState(10, 20, 1);
        mouse.Advance(1);
        Assert.Equal(0, irqs);

        // Enabling while dirty triggers IRQ on next Advance.
        mouse.Out(0x310, 1);
        Assert.True(mouse.Enabled);
        mouse.Advance(1);
        Assert.Equal(1, irqs);

        // Subsequent Advance without new state does not fire again.
        mouse.Advance(100);
        Assert.Equal(1, irqs);

        // Disabling clears any pending IRQ before Advance runs.
        mouse.SetState(30, 40, 0);
        mouse.Out(0x310, 0);
        Assert.False(mouse.Enabled);
        mouse.Advance(1);
        Assert.Equal(1, irqs);
    }

    [Fact]
    public void Reset_ClearsStateLatchEnabledAndPendingIrq()
    {
        int irqs = 0;
        var mouse = new VirtualAbsoluteMouse(() => irqs++);
        mouse.Out(0x310, 1);
        mouse.SetState(0x5555, 0x6666, 0x07);
        _ = mouse.In(0x310);

        mouse.Reset();
        mouse.Advance(1);

        Assert.Equal(0, irqs);
        Assert.False(mouse.Enabled);
        Assert.Equal((byte)0x01, mouse.In(0x310));
        Assert.Equal((byte)0x00, mouse.In(0x311));
        Assert.Equal((byte)0x00, mouse.In(0x312));
        Assert.Equal((byte)0x00, mouse.In(0x313));
        Assert.Equal((byte)0x00, mouse.In(0x314));
        Assert.Equal((byte)0x00, mouse.In(0x315));
    }

    [Fact]
    public void Advance_NegativeCycles_Throws()
    {
        var mouse = new VirtualAbsoluteMouse();
        Assert.Throws<ArgumentOutOfRangeException>(() => mouse.Advance(-1));
    }

    [Fact]
    public void AtAnd386Machines_ExposeVirtMousePortsAndIrq_WhenFitted()
    {
        var atBuilt = PcAtMachine.Create(
            new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []),
            hardware: new PcAtHardware(CmosDirectory: AtTestSupport.TempCmosDirectory(), VirtMouse: true));
        var atBus = Assert.IsType<AtBus>(atBuilt.Machine.Bus);
        Assert.NotNull(atBus.VirtMouse);
        Assert.Same(atBus.VirtMouse, atBuilt.Devices["virtmouse"]);
        Assert.Equal((byte)'W', atBus.In(0x316));
        Assert.Equal((byte)'M', atBus.In(0x317));

        atBus.Out(0x310, 1);
        atBus.VirtMouse!.SetState(0x4000, 0x8000, 0x01);
        atBus.Advance(64);
        Assert.True((atBus.InterruptController.Slave.RequestRegister & (1 << 4)) != 0); // IRQ 12 = slave line 4

        var pc386Built = Pc386Machine.Create(
            new MachineProfile(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []),
            hardware: new Pc386Hardware(CmosDirectory: AtTestSupport.TempCmosDirectory(), VirtMouse: true));
        var pc386Bus = Assert.IsType<AtBus>(pc386Built.Machine.Bus);
        Assert.NotNull(pc386Bus.VirtMouse);
        Assert.Same(pc386Bus.VirtMouse, pc386Built.Devices["virtmouse"]);
        Assert.Equal((byte)'W', pc386Bus.In(0x316));
        Assert.Equal((byte)'M', pc386Bus.In(0x317));

        var withoutMouse = Pc386Machine.Create(
            new MachineProfile(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []),
            hardware: new Pc386Hardware(CmosDirectory: AtTestSupport.TempCmosDirectory(), VirtMouse: false));
        var busOff = Assert.IsType<AtBus>(withoutMouse.Machine.Bus);
        Assert.Null(busOff.VirtMouse);
        Assert.False(withoutMouse.Devices.ContainsKey("virtmouse"));
        Assert.Equal((byte)0xFF, busOff.In(0x316));
    }

    [Fact]
    public void XtMachine_ExposesVirtMousePorts_WhenFitted()
    {
        var bios = new byte[0x2000];
        Array.Fill(bios, (byte)0xF4);
        var profile = new WpfApp4.Emu.Runtime.Profiles.MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);

        var withMouse = PcMachine.Create(profile, bios, new PcHardware(VirtMouse: true));
        var xtBus = Assert.IsType<PcBus>(withMouse.Machine.Bus);
        Assert.NotNull(xtBus.VirtMouse);
        Assert.Same(xtBus.VirtMouse, withMouse.Devices["virtmouse"]);
        Assert.False(xtBus.SaveStateSupported);
        Assert.Equal((byte)'W', xtBus.In(0x316));
        Assert.Equal((byte)'M', xtBus.In(0x317));

        xtBus.Out(0x310, 1);
        xtBus.VirtMouse!.SetState(0x4000, 0x8000, 0x01);
        xtBus.Advance(64);
        Assert.Equal((byte)0x03, xtBus.In(0x310));
        Assert.Equal((byte)0x00, xtBus.In(0x311));
        Assert.Equal((byte)0x40, xtBus.In(0x312));
        Assert.Equal((byte)0x00, xtBus.In(0x313));
        Assert.Equal((byte)0x80, xtBus.In(0x314));
        Assert.Equal((byte)0x01, xtBus.In(0x315));

        var withoutMouse = PcMachine.Create(profile, bios, new PcHardware(VirtMouse: false));
        var busOff = Assert.IsType<PcBus>(withoutMouse.Machine.Bus);
        Assert.Null(busOff.VirtMouse);
        Assert.False(withoutMouse.Devices.ContainsKey("virtmouse"));
        Assert.Equal((byte)0xFF, busOff.In(0x316));
    }
}
