using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Dma8237Tests
{
    [Fact]
    public void AddressAndCountRegisters_ShouldShareLowHighByteFlipFlop()
    {
        var dma = new Dma8237();
        dma.Out(0, 0x34);
        dma.Out(3, 0xAB); // The shared flip-flop now selects the high byte of channel 1 count.
        dma.Out(0x0C, 0);
        dma.In(0).Should().Be(0x34);
        dma.In(3).Should().Be(0xAB);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MasterClear_ShouldMaskTransfersAndResetByteFlipFlop(int channel)
    {
        var dma = new Dma8237();
        var port = (ushort)(channel * 2);
        dma.Out(port, 0x34);
        dma.Out(port, 0x12);
        dma.Out(0x0E, 0);
        dma.In(port); // Leave the flip-flop selecting the high byte.
        dma.Out(0x0D, 0);

        dma.RequestVerifyTransfer(channel);

        dma.In(port).Should().Be(0x34);
        dma.In(port).Should().Be(0x12);
    }

    [Fact]
    public void VerifyTransfer_ShouldAutoReloadRefreshCountAndClearTerminalStatusOnRead()
    {
        var dma = new Dma8237();
        dma.Out(0, 0x00);
        dma.Out(0, 0x10);
        dma.Out(1, 1); // Two transfers, count is programmed as N - 1.
        dma.Out(1, 0);
        dma.Out(0x0B, 0x58); // Channel 0, single verify, auto initialize.
        dma.Out(0x0A, 0);

        dma.RequestVerifyTransfer(0);
        dma.In(1).Should().Be(0);
        dma.In(1).Should().Be(0);
        dma.RequestVerifyTransfer(0);

        dma.In(8).Should().Be(1);
        dma.In(8).Should().Be(0);
        dma.In(0).Should().Be(0);
        dma.In(0).Should().Be(0x10);
        dma.In(1).Should().Be(1);
        dma.In(1).Should().Be(0);
        dma.RequestVerifyTransfer(0);
        dma.In(1).Should().Be(0);
    }

    [Fact]
    public void Channel1_AutoInit_ShouldWrapAddressAndSetTerminalStatusBit1()
    {
        var dma = new Dma8237();
        dma.Out(2, 0x00);
        dma.Out(2, 0x10);       // adres bazowy kanału 1: 0x1000
        dma.Out(3, 0x03);
        dma.Out(3, 0x00);       // cztery bajty (licznik = N − 1)
        dma.Out(0x0B, 0x59);    // kanał 1, odczyt z pamięci, auto-init, pojedynczy
        dma.Out(0x0A, 0x01);    // odmaskuj kanał 1

        var addresses = Enumerable.Range(0, 4).Select(i => { dma.TryNextAddress(1, out var a, out _); return a; }).ToArray();
        addresses.Should().Equal((ushort)0x1000, (ushort)0x1001, (ushort)0x1002, (ushort)0x1003);
        dma.In(8).Should().Be(0x02);                        // TC kanału 1 (bit 1), wczesniej nie ustawiony
        dma.TryNextAddress(1, out var wrapped, out var tc).Should().BeTrue();
        wrapped.Should().Be(0x1000);                        // auto-init: adres wraca do bazowego
        tc.Should().BeFalse();
    }

    [Fact]
    public void Channel1_MaskedOrSingleCycleFinished_ShouldRefuseTransfer()
    {
        var dma = new Dma8237();
        dma.Out(2, 0x00);
        dma.Out(2, 0x20);
        dma.Out(3, 0x00);
        dma.Out(3, 0x00);       // jeden bajt
        dma.Out(0x0B, 0x49);    // kanał 1, pojedynczy, bez auto-init
        dma.TryNextAddress(1, out _, out _).Should().BeFalse(); // kanał zamaskowany po reset
        dma.Out(0x0A, 0x01);
        dma.TryNextAddress(1, out var address, out var terminal).Should().BeTrue();
        address.Should().Be(0x2000);
        terminal.Should().BeTrue();
        dma.TryNextAddress(1, out _, out _).Should().BeFalse(); // po TC kanał maskowany
    }

    [Fact]
    public void TransferModes_ShouldRespectDemandSingleBlockAndCascade()
    {
        var demand = ProgramMode(0x09, count: 2);
        demand.SetDreq(1, true);
        demand.TryNextTransfer(1, out var demandFirst, out _).Should().BeTrue();
        demand.TryNextTransfer(1, out var demandSecond, out _).Should().BeTrue();
        demand.SetDreq(1, false);
        demand.TryNextTransfer(1, out _, out _).Should().BeFalse();
        demandFirst.Should().Be(0x2000);
        demandSecond.Should().Be(0x2001);

        var single = ProgramMode(0x49, count: 2);
        single.SetDreq(1, true);
        single.TryNextTransfer(1, out _, out _).Should().BeTrue();
        single.TryNextTransfer(1, out _, out _).Should().BeFalse();
        single.SetDreq(1, false);
        single.SetDreq(1, true);
        single.TryNextTransfer(1, out var nextSingle, out _).Should().BeTrue();
        nextSingle.Should().Be(0x2001);

        var block = ProgramMode(0x89, count: 2);
        block.SetDreq(1, true);
        block.TryNextTransfer(1, out _, out _).Should().BeTrue();
        block.SetDreq(1, false);
        block.TryNextTransfer(1, out _, out _).Should().BeTrue();
        block.TryNextTransfer(1, out _, out var terminal).Should().BeTrue();
        terminal.Should().BeTrue();
        block.TryNextTransfer(1, out _, out _).Should().BeFalse();

        var cascade = ProgramMode(0xC9, count: 2);
        cascade.SetDreq(1, true);
        cascade.TryNextTransfer(1, out _, out _).Should().BeFalse();
    }

    [Fact]
    public void RotatingPriority_ShouldServeNextChannelAfterCurrentWinner()
    {
        var dma = new Dma8237();
        dma.Out(0x0B, 0x40); // Channel 0, single transfer.
        dma.Out(0x0B, 0x41); // Channel 1, single transfer.
        dma.Out(0x0A, 0x00);
        dma.Out(0x0A, 0x01);
        dma.SetDreq(0, true);
        dma.SetDreq(1, true);
        dma.Out(0x08, 0x10); // Rotating priority.

        dma.TryNextTransfer(out var firstChannel, out _, out _).Should().BeTrue();
        dma.TryNextTransfer(out var secondChannel, out _, out _).Should().BeTrue();
        firstChannel.Should().Be(0);
        secondChannel.Should().Be(1);

        var demandPriority = new Dma8237();
        demandPriority.Out(0x08, 0x10);
        demandPriority.Out(0x0B, 0x00); demandPriority.Out(0x0B, 0x01); // Demand mode.
        demandPriority.Out(0x0A, 0x00); demandPriority.Out(0x0A, 0x01);
        demandPriority.SetDreq(0, true);
        demandPriority.SetDreq(1, true);
        demandPriority.TryNextTransfer(out var demandChannel, out _, out _).Should().BeTrue();
        demandPriority.SetDreq(0, false); // Demand service ends when its DREQ is withdrawn.
        demandPriority.TryNextTransfer(out var nextDemandChannel, out _, out _).Should().BeTrue();
        demandChannel.Should().Be(0);
        nextDemandChannel.Should().Be(1);
    }

    private static Dma8237 ProgramMode(byte mode, ushort count)
    {
        var dma = new Dma8237();
        dma.Out(0x0C, 0);
        dma.Out(2, 0x00); dma.Out(2, 0x20);
        dma.Out(3, (byte)count); dma.Out(3, (byte)(count >> 8));
        dma.Out(0x0B, mode);
        dma.Out(0x0A, 1);
        return dma;
    }

    [Theory]
    [InlineData(5, 0x8B)]
    [InlineData(6, 0x89)]
    [InlineData(7, 0x8A)]
    public void AtDma_WordChannel_ShouldIgnorePageBit0AndDoubleTheWordAddress(int channel, int pagePort)
    {
        // IBM PC AT Technical Reference: A1-A16 come from the 8237, A17-A23 from the page register; page bit 0 is not used.
        var dma = new AtDmaController();
        var local = (ushort)(0xC0 + (channel - 4) * 4);
        dma.Out(0xD8, 0);
        dma.Out(local, 0x02); dma.Out(local, 0x00); // word address 0002h
        dma.Out((ushort)(local + 2), 0x00); dma.Out((ushort)(local + 2), 0x00); // count 0 = one word
        dma.Out(0xD6, (byte)(0x48 | (channel - 4))); // single, read, channel select
        dma.Out(0xD4, (byte)(channel - 4)); // unmask
        dma.Out((ushort)pagePort, 0x35);
        dma.SetDreq(channel, true);

        dma.TryNextTransfer(channel, out var address, out var terminalCount).Should().BeTrue();
        address.Should().Be(0x340004u, "page 35h loses bit 0 on a word channel and the word address is doubled");
        terminalCount.Should().BeTrue();
    }
}
