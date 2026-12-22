using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Pic8259Tests
{
    [Fact]
    public void Icw1_ShouldClearPendingAndInServiceRequestsAndRestoreIrrReadSelection()
    {
        var pic = new Pic8259();
        pic.RequestIrq(1);
        Assert.True(pic.TryAcknowledge(out _));
        pic.RequestIrq(3);
        pic.Out(0x20, 0x0B);
        pic.Out(0x21, 0xFF);

        pic.Out(0x20, 0x11);

        Assert.Equal(0, pic.RequestRegister);
        Assert.Equal(0, pic.InServiceRegister);
        Assert.Equal(0, pic.MaskRegister);
        Assert.Equal(0, pic.In(0x20));
    }

    [Fact]
    public void Acknowledge_ShouldReturnHighestUnmaskedVectorAndRespectMask()
    {
        var pic = new Pic8259();
        pic.Out(0x21, 0x02);
        pic.RequestIrq(0);
        pic.RequestIrq(1);

        pic.TryAcknowledge(out var vector).Should().BeTrue();
        vector.Should().Be(0x08);
        pic.TryAcknowledge(out _).Should().BeFalse();
    }

    [Fact]
    public void EndOfInterrupt_ShouldAllowNextPendingRequest()
    {
        var pic = new Pic8259();
        pic.RequestIrq(0);
        pic.RequestIrq(1);

        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.Out(0x20, 0x20);
        pic.TryAcknowledge(out var vector).Should().BeTrue();
        vector.Should().Be(0x09);
    }

    [Fact]
    public void Initialization_ShouldSkipCascadeAndIcw4WhenSingleModeIsSelected()
    {
        var pic = new Pic8259();
        pic.Out(0x20, 0x13);
        pic.Out(0x21, 0x28);
        pic.Out(0x21, 0x01);
        pic.Out(0x21, 0x00);
        pic.RequestIrq(0);

        pic.TryAcknowledge(out var vector).Should().BeTrue();
        vector.Should().Be(0x28);
    }

    [Fact]
    public void Icw4AutoEoi_ShouldNotSetInServiceOrBlockLowerPriorityIrq()
    {
        var pic = new Pic8259();
        pic.Out(0x20, 0x13); // ICW1: single mode, ICW4 required
        pic.Out(0x21, 0x20); // ICW2
        pic.Out(0x21, 0x03); // ICW4: 8086 mode, auto EOI
        pic.RequestIrq(0);

        pic.TryAcknowledge(out var firstVector).Should().BeTrue();
        firstVector.Should().Be(0x20);
        pic.Out(0x20, 0x0B); // OCW3: read ISR
        pic.In(0x20).Should().Be(0);

        pic.RequestIrq(1);
        pic.TryAcknowledge(out var secondVector).Should().BeTrue();
        secondVector.Should().Be(0x21);
    }

    [Fact]
    public void Ocw3WithoutReadRegisterCommand_ShouldPreserveSelectedRegister()
    {
        var pic = new Pic8259();
        pic.RequestIrq(0);
        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.Out(0x20, 0x0B); // OCW3: select ISR
        pic.Out(0x20, 0x08); // RR=0: leave selection unchanged

        pic.In(0x20).Should().Be(1);
    }

    [Fact]
    public void Ocw3WithD5Set_ShouldNotBeDecodedAsEndOfInterrupt()
    {
        var pic = new Pic8259();
        pic.RequestIrq(0);
        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.Out(0x20, 0x68); // OCW3: ESMM and SMM; D5 is not an EOI command here
        pic.Out(0x20, 0x0B); // select ISR to observe the still-active service bit

        pic.In(0x20).Should().Be(1);
    }

    [Fact]
    public void SpecialMaskMode_ShouldIgnoreMaskedInServiceLevelForPriorityAndNonSpecificEoi()
    {
        var pic = new Pic8259();
        pic.RequestIrq(0);
        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.Out(0x21, 0x01); // Mask IRQ0 while it is in service.
        pic.Out(0x20, 0x68); // OCW3: enable Special Mask Mode.
        pic.RequestIrq(2);

        pic.InterruptPending.Should().BeTrue();
        pic.Out(0x20, 0x20); // Non-specific EOI must not clear the masked ISR bit in SMM.
        pic.Out(0x20, 0x0B);
        pic.In(0x20).Should().Be(0x01);
    }

    [Fact]
    public void InterruptPending_ShouldRespectInServicePriority()
    {
        var pic = new Pic8259();
        pic.RequestIrq(2);
        pic.RequestIrq(3);

        pic.TryAcknowledge(out _).Should().BeTrue();
        pic.InterruptPending.Should().BeFalse();

        pic.RequestIrq(1);
        pic.InterruptPending.Should().BeTrue();
    }

    [Fact]
    public void RotatedPriority_ShouldCompareRequestsAndInServiceByPriorityRank()
    {
        var pic = new Pic8259();
        pic.Out(0x20, 0xC3); // IRQ3 becomes lowest priority.
        pic.RequestIrq(4);
        pic.TryAcknowledge(out var vector).Should().BeTrue();
        vector.Should().Be(0x0C);

        pic.RequestIrq(0); // Lower priority than in-service IRQ4 after rotation.
        pic.InterruptPending.Should().BeFalse();

        var preempt = new Pic8259();
        preempt.Out(0x20, 0xC5); // IRQ5 becomes lowest; IRQ4 is now below IRQ0.
        preempt.RequestIrq(4);
        preempt.TryAcknowledge(out _).Should().BeTrue();
        preempt.RequestIrq(0);
        preempt.InterruptPending.Should().BeTrue();
    }
}
