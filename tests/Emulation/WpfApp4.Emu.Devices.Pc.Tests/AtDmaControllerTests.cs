using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class AtDmaControllerTests
{
    [Fact]
    public void RestoreState_ShouldRestoreActiveChannelAndPageRegisters()
    {
        var dma = new AtDmaController();
        dma.Out(0x0C, 0);
        dma.Out(4, 0x34); dma.Out(4, 0x12);
        dma.Out(5, 1); dma.Out(5, 0);
        dma.Out(0x81, 0x56);
        dma.Out(0x0A, 2);
        var state = dma.CaptureState();

        dma.Out(0x81, 0x78);
        dma.TryNextAddress(2, out _, out _).Should().BeTrue();
        dma.RestoreState(state);

        dma.In(0x81).Should().Be(0x56);
        dma.TryNextAddress(2, out var address, out var terminalCount).Should().BeTrue();
        address.Should().Be(0x561234u);
        terminalCount.Should().BeFalse();
    }

    [Fact]
    public void RestoreState_ShouldRejectMalformedPageArrayBeforeChangingController()
    {
        var dma = new AtDmaController();
        dma.Out(0x83, 0x42);
        var state = dma.CaptureState() with { Pages = [] };

        var act = () => dma.RestoreState(state);

        act.Should().Throw<InvalidDataException>();
        dma.In(0x83).Should().Be(0x42);
    }
}
