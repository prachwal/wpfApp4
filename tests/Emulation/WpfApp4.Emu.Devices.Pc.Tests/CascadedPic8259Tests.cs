using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class CascadedPic8259Tests
{
    [Fact]
    public void MasterInitialization_ShouldClearRequestUntilCascadeHasAnotherRisingEdge()
    {
        var pic = new CascadedPic8259();
        pic.RequestIrq(8);
        Assert.Equal(0x04, pic.Master.RequestRegister);
        pic.Out(0x20, 0x11);
        Assert.Equal(0, pic.In(0x20));
        pic.Out(0x21, 0x08);
        pic.Out(0x21, 0x04);
        pic.Out(0x21, 0x01);
        Assert.False(pic.InterruptPending);
        pic.ClearIrq(8);
        pic.RequestIrq(8);
        Assert.True(pic.InterruptPending);
        Assert.True(pic.TryAcknowledge(out var vector));
        Assert.Equal(0x70, vector);
    }

    [Fact]
    public void RestoreState_ShouldRestoreSlaveRequestAndCascadePriorityState()
    {
        var pic = new CascadedPic8259();
        pic.Out(0x21, 0xFA); // Unmask master IRQ2 and IRQ0.
        pic.Out(0xA1, 0xFE); // Unmask slave IRQ0.
        pic.RequestIrq(8);
        var state = pic.CaptureState();

        pic.TryAcknowledge(out var initialVector).Should().BeTrue();
        initialVector.Should().Be(0x70);
        pic.RestoreState(state);

        pic.InterruptPending.Should().BeTrue();
        pic.TryAcknowledge(out var restoredVector).Should().BeTrue();
        restoredVector.Should().Be(0x70);
        pic.Master.InServiceRegister.Should().Be(0x04);
        pic.Slave.InServiceRegister.Should().Be(0x01);
    }

    [Fact]
    public void RestoreState_ShouldPreserveMasterAndSlaveInServiceRegisters()
    {
        var pic = new CascadedPic8259();
        pic.RequestIrq(10);
        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.RequestIrq(0);
        pic.TryAcknowledge(out _).Should().BeTrue();
        var state = pic.CaptureState();

        pic.Reset();
        pic.RestoreState(state);

        pic.Master.InServiceRegister.Should().Be(0x05);
        pic.Slave.InServiceRegister.Should().Be(0x04);
        pic.InterruptPending.Should().BeFalse();
    }
}
