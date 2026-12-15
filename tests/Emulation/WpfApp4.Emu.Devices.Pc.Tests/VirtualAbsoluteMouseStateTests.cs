using WpfApp4.Emu.Devices.Pc;
using Xunit;

namespace WpfApp4.Emu.Devices.Pc.Tests;

public sealed class VirtualAbsoluteMouseStateTests
{
    [Fact]
    public void RestorePreservesLatchedCoordinatesAndDeliversPendingInterruptOnce()
    {
        int interrupts = 0;
        VirtualAbsoluteMouse mouse = new(() => interrupts++);
        mouse.SetState(0x1234, 0x5678, 5);
        mouse.Out(0x310, 1);
        mouse.Advance(1);
        Assert.Equal(1, interrupts);
        Assert.Equal(3, mouse.In(0x310));
        mouse.SetState(0xABCD, 0xEF01, 2);
        VirtualAbsoluteMouseState state = mouse.CaptureState();
        Assert.True(state.PendingIrq);
        Assert.True(state.HasPendingHostState);

        mouse.Reset();
        mouse.RestoreState(state);
        Assert.Equal(state, mouse.CaptureState());
        Assert.Equal(1, interrupts);
        Assert.Equal(0x34, mouse.In(0x311));
        Assert.Equal(0x12, mouse.In(0x312));
        Assert.Equal(0x78, mouse.In(0x313));
        Assert.Equal(0x56, mouse.In(0x314));
        Assert.Equal(5, mouse.In(0x315));
        mouse.Advance(1);
        mouse.Advance(1);
        Assert.Equal(2, interrupts);
        Assert.Equal(3, mouse.In(0x310));
        Assert.Equal(0xCD, mouse.In(0x311));
        Assert.Equal(0xAB, mouse.In(0x312));
        Assert.Equal(2, mouse.In(0x315));
    }

    [Fact]
    public void DisabledMouseRetainsDirtyStateUntilEnabled()
    {
        int interrupts = 0;
        VirtualAbsoluteMouse mouse = new(() => interrupts++);
        mouse.SetState(10, 20, 1);
        VirtualAbsoluteMouseState state = mouse.CaptureState();
        mouse.Reset();
        mouse.RestoreState(state);
        mouse.Advance(1);
        Assert.Equal(0, interrupts);
        mouse.Out(0x310, 1);
        mouse.Advance(1);
        Assert.Equal(1, interrupts);
        Assert.Equal(3, mouse.In(0x310));
        Assert.Equal(10, mouse.In(0x311));
    }

    [Fact]
    public void InvalidStateIsRejectedBeforeMutation()
    {
        VirtualAbsoluteMouse mouse = new();
        mouse.SetState(123, 456, 3);
        VirtualAbsoluteMouseState state = mouse.CaptureState();
        Assert.Throws<InvalidDataException>(() => mouse.RestoreState(state with { Version = 2 }));
        Assert.Throws<InvalidDataException>(() => mouse.RestoreState(state with { Buttons = 8 }));
        Assert.Throws<InvalidDataException>(() => mouse.RestoreState(state with { LatchedButtons = 8 }));
        Assert.Equal(state, mouse.CaptureState());
    }
}
