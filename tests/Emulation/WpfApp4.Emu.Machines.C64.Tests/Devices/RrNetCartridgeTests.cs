using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class RrNetCartridgeTests
{
    private static byte[] Frame(params byte[] prefix)
    {
        byte[] frame = new byte[60];
        prefix.CopyTo(frame, 0);
        return frame;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoC64ProgramsExchangeBroadcastFrame(bool cycleMachine)
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var senderCard = new RrNetCartridge(left);
        var receiverCard = new RrNetCartridge(right);

        static void Write(List<byte> program, ushort address, byte value)
        {
            program.AddRange([0xA9, value, 0x8D, (byte)address, (byte)(address >> 8)]);
        }
        static void Start(List<byte> program)
        {
            program.AddRange([0xA9, 7, 0x85, 0, 0x85, 1]);
            Write(program, 0xDE01, 1);
        }

        var rx = new List<byte>();
        Start(rx);
        Write(rx, 0xDE02, 4); Write(rx, 0xDE03, 1);
        Write(rx, 0xDE04, 5); Write(rx, 0xDE05, 0x0D);
        Write(rx, 0xDE02, 0x12); Write(rx, 0xDE04, 0xD3);
        Write(rx, 0xDE02, 0x24);
        rx.AddRange([0xAD, 0x05, 0xDE, 0xF0, 0xFB]); // LDA status; BEQ poll
        rx.AddRange([0xAD, 0x08, 0xDE, 0xAD, 0x09, 0xDE]); // status
        rx.AddRange([0xAD, 0x08, 0xDE, 0xAD, 0x09, 0xDE]); // długość
        rx.AddRange([0xA2, 0]); // LDX #0
        rx.AddRange([0xAD, 0x08, 0xDE, 0x9D, 0x00, 0xC1, 0xE8,
                     0xAD, 0x09, 0xDE, 0x9D, 0x00, 0xC1, 0xE8, 0xE0, 60, 0xD0, 0xEE]);
        Write(rx, 0xC001, 1);
        ushort rxHalt = (ushort)(0xE000 + rx.Count);
        rx.AddRange([0x4C, (byte)rxHalt, (byte)(rxHalt >> 8)]);

        var tx = new List<byte>();
        Start(tx);
        Write(tx, 0xDE02, 0x12); Write(tx, 0xDE03, 1); Write(tx, 0xDE04, 0xD3);
        Write(tx, 0xDE0C, 0xC9); Write(tx, 0xDE0D, 0);
        Write(tx, 0xDE0E, 14); Write(tx, 0xDE0F, 0);
        for (int i = 0; i < 14; i++) Write(tx, (ushort)(0xDE08 + (i & 1)), i < 6 ? (byte)255 : (byte)0);
        ushort halt = (ushort)(0xE000 + tx.Count);
        tx.AddRange([0x4C, (byte)halt, (byte)(halt >> 8)]);

        var rxRoms = C64Machine.CreateTestRoms([.. rx]);
        var txRoms = C64Machine.CreateTestRoms([.. tx]);
        var receiver = cycleMachine ? C64CycleMachine.Create(rxRoms) : C64Machine.Create(rxRoms);
        var sender = cycleMachine ? C64CycleMachine.Create(txRoms) : C64Machine.Create(txRoms);
        Assert.IsAssignableFrom<IC64ExpansionPort>(receiver.Machine.Bus).Insert(receiverCard);
        Assert.IsAssignableFrom<IC64ExpansionPort>(sender.Machine.Bus).Insert(senderCard);
        receiver.Machine.Run(2000, CancellationToken.None);
        Assert.Equal(0, receiver.Machine.Bus.Read(0xC001));
        sender.Machine.Run(5000, CancellationToken.None);
        receiver.Machine.Run(2000, CancellationToken.None);
        Assert.Equal(1, receiver.Machine.Bus.Read(0xC001));
        for (uint i = 0; i < 60; i++) Assert.Equal(i < 6 ? 255 : 0, receiver.Machine.Bus.Read(0xC100 + i));
        Assert.Equal(1, senderCard.SentFrames);
        Assert.Equal(1, receiverCard.ReceivedFrames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CpuProgramDetectsControllerThroughIo1(bool cycleMachine)
    {
        var network = new VirtualEthernetSwitch();
        using var link = network.Connect();
        byte[] program =
        [
            0xA9, 0x07, 0x85, 0x00, 0x85, 0x01,
            0xA9, 0x01, 0x8D, 0x01, 0xDE,
            0xA9, 0x00, 0x8D, 0x02, 0xDE, 0x8D, 0x03, 0xDE,
            0xAD, 0x04, 0xDE, 0x8D, 0x00, 0xC0,
            0xAD, 0x05, 0xDE, 0x8D, 0x01, 0xC0,
            0x4C, 0x1F, 0xE0
        ];
        var roms = C64Machine.CreateTestRoms(program);
        var built = cycleMachine ? C64CycleMachine.Create(roms) : C64Machine.Create(roms);
        Assert.IsAssignableFrom<IC64ExpansionPort>(built.Machine.Bus).Insert(new RrNetCartridge(link));
        built.Machine.Run(2000, CancellationToken.None);
        Assert.Equal(0x0E, built.Machine.Bus.Read(0xC000));
        Assert.Equal(0x63, built.Machine.Bus.Read(0xC001));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CartridgeRegistersAreVisibleThroughC64ExpansionBus(bool cycleMachine)
    {
        var network = new VirtualEthernetSwitch();
        using var link = network.Connect();
        var roms = C64Machine.CreateTestRoms([0xEA]);
        var built = cycleMachine ? C64CycleMachine.Create(roms) : C64Machine.Create(roms);
        var bus = built.Machine.Bus;
        var expansion = Assert.IsAssignableFrom<IC64ExpansionPort>(bus);
        expansion.Insert(new RrNetCartridge(link));
        bus.Write(0, 7);
        bus.Write(1, 7);
        bus.Write(0xDE01, 1);
        bus.Write(0xDE02, 0);
        bus.Write(0xDE03, 0);
        Assert.Equal(0x0E, bus.Read(0xDE04));
        Assert.Equal(0x63, bus.Read(0xDE05));
        expansion.Eject();
        Assert.Equal(0xFF, bus.Read(0xDE04));
    }

    [Fact]
    public void DriverRegisters_TransferFrameBetweenCards()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var sender = new RrNetCartridge(left);
        var receiver = new RrNetCartridge(right);
        sender.WriteIo1(1, 1);
        receiver.WriteIo1(1, 1);
        Assert.Equal(0x0E, sender.ReadIo1(4));
        Assert.Equal(0x63, sender.ReadIo1(5));
        sender.WriteIo1(2, 0x12);
        sender.WriteIo1(3, 1);
        sender.WriteIo1(4, 0x80);
        receiver.WriteIo1(2, 0x12);
        receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 0x40);
        receiver.WriteIo1(2, 4);
        receiver.WriteIo1(4, 0x80);
        receiver.WriteIo1(5, 1);
        sender.WriteIo1(14, 14);
        sender.WriteIo1(15, 0);
        sender.WriteIo1(2, 0x38);
        sender.WriteIo1(3, 1);
        Assert.Equal(1, sender.ReadIo1(5));
        for (byte i = 0; i < 14; i++) sender.WriteIo1((byte)(8 + (i & 1)), i);
        receiver.WriteIo1(2, 0x24);
        receiver.WriteIo1(3, 1);
        Assert.Equal(1, receiver.ReadIo1(5));
        Assert.Equal(1, receiver.ReadIo1(9));
        Assert.Equal(4, receiver.ReadIo1(8));
        Assert.Equal(0, receiver.ReadIo1(9));
        Assert.Equal(60, receiver.ReadIo1(8));
        for (byte i = 0; i < 14; i++) Assert.Equal(i, receiver.ReadIo1((byte)(8 + (i & 1))));
        for (byte i = 14; i < 60; i++) Assert.Equal(0, receiver.ReadIo1((byte)(8 + (i & 1))));
        Assert.Equal(0, receiver.ReadIo1(5));
    }

    [Fact]
    public void ReceiverAcceptsOnlyConfiguredIndividualAndBroadcastAddresses()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var receiver = new RrNetCartridge(right);
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(3, 1); receiver.WriteIo1(4, 0x40);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(4, 5); receiver.WriteIo1(5, 0x0D);
        receiver.WriteIo1(2, 0x58);
        receiver.WriteIo1(4, 2); receiver.WriteIo1(5, 3);
        receiver.WriteIo1(2, 0x5A); receiver.WriteIo1(4, 0); receiver.WriteIo1(5, 0);
        receiver.WriteIo1(2, 0x5C); receiver.WriteIo1(4, 0); receiver.WriteIo1(5, 0);
        byte[] wrong = Frame(1, 2, 0, 0, 0, 0, 0);
        byte[] own = Frame(2, 3, 0, 0, 0, 0, 0);
        left.Send(wrong);
        left.Send(own);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(5, receiver.ReadIo1(5));
        Assert.Equal("02:03:00:00:00:00", receiver.MacAddress);
        Assert.Equal(1, receiver.ReceivedFrames);
        Assert.Equal(1, receiver.DroppedFrames);
        receiver.WriteIo1(2, 2); receiver.WriteIo1(4, 0x40);
        left.Send(Frame(255, 255, 255, 255, 255, 255));
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(9, receiver.ReadIo1(5));
    }

    [Fact]
    public void SkipFrameDiscardsExactlyOneAndClearsCommandBit()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var receiver = new RrNetCartridge(right);
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 5); receiver.WriteIo1(5, 0x09);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(4, 0x40);
        byte[] first = Frame(255, 255, 255, 255, 255, 255, 1);
        byte[] second = Frame(255, 255, 255, 255, 255, 255, 2);
        left.Send(first); left.Send(second);
        receiver.WriteIo1(2, 2); receiver.WriteIo1(4, 0x40);
        Assert.Equal(0, receiver.ReadIo1(4) & 0x40);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(9, receiver.ReadIo1(5));
        for (int i = 0; i < 10; i++) receiver.ReadIo1((byte)(8 + (i & 1)));
        Assert.Equal(2, receiver.ReadIo1(8));
        Assert.Equal(0, receiver.ReadIo1(9));
    }

    [Fact]
    public void MulticastHashFilterUsesDestinationCrcAndReportsIndex()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var receiver = new RrNetCartridge(right);
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 5); receiver.WriteIo1(5, 3);
        receiver.WriteIo1(2, 0x54); receiver.WriteIo1(5, 0x80);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(4, 0x40);
        byte[] frame = Frame(3, 0, 0, 0, 0, 1, 0);
        left.Send(frame);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(0xBF, receiver.ReadIo1(5));
        Assert.Equal(4, receiver.ReadIo1(4));
    }

    [Fact]
    public void TransmitWaitsForLineEnableAndResetDiscardsPendingFrame()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var sender = new RrNetCartridge(left);
        sender.WriteIo1(1, 1);
        sender.WriteIo1(14, 4); sender.WriteIo1(15, 0);
        sender.WriteIo1(8, 1); sender.WriteIo1(9, 2);
        sender.WriteIo1(8, 3); sender.WriteIo1(9, 4);
        Assert.False(right.TryReceive(out _));
        sender.WriteIo1(2, 0x12); sender.WriteIo1(3, 1); sender.WriteIo1(4, 0x80);
        Assert.True(right.TryReceive(out var frame));
        Assert.Equal(60, frame!.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, frame[..4]);
        Assert.All(frame[4..], value => Assert.Equal(0, value));
        sender.WriteIo1(4, 0);
        sender.WriteIo1(14, 4); sender.WriteIo1(15, 0);
        sender.WriteIo1(8, 1); sender.WriteIo1(9, 2);
        sender.WriteIo1(8, 3); sender.WriteIo1(9, 4);
        sender.Reset();
        sender.WriteIo1(1, 1); sender.WriteIo1(2, 0x12); sender.WriteIo1(3, 1); sender.WriteIo1(4, 0x80);
        Assert.False(right.TryReceive(out _));
    }

    [Fact]
    public void TransmitPaddingCanBeDisabled()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var sender = new RrNetCartridge(left);
        sender.WriteIo1(1, 1);
        sender.WriteIo1(2, 0x12); sender.WriteIo1(3, 1); sender.WriteIo1(4, 0x80);
        sender.WriteIo1(12, 0xC9); sender.WriteIo1(13, 0x20);
        sender.WriteIo1(14, 4); sender.WriteIo1(15, 0);
        sender.WriteIo1(8, 1); sender.WriteIo1(9, 2); sender.WriteIo1(8, 3); sender.WriteIo1(9, 4);
        Assert.True(right.TryReceive(out var frame));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, frame);
        Assert.Equal(1, sender.SentFrames);
    }

    [Fact]
    public void FramesReceivedWhileDisabledOrBeforeResetAreDiscarded()
    {
        var network = new VirtualEthernetSwitch();
        using var left = network.Connect();
        using var right = network.Connect();
        var receiver = new RrNetCartridge(right);
        byte[] frame = Frame(255, 255, 255, 255, 255, 255, 0);
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 5); receiver.WriteIo1(5, 0x09);
        left.Send(frame);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(4, 0x40);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(0, receiver.ReadIo1(5));
        left.Send(frame);
        receiver.Reset();
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 5); receiver.WriteIo1(5, 0x09);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(4, 0x40);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(0, receiver.ReadIo1(5));
        left.Send(frame);
        Assert.Equal(9, receiver.ReadIo1(5));
    }

    [Fact]
    public void CardsHaveDistinctLocalAddressesThatSurviveReset()
    {
        var network = new VirtualEthernetSwitch();
        using var firstLink = network.Connect();
        using var secondLink = network.Connect();
        var first = new RrNetCartridge(firstLink);
        var second = new RrNetCartridge(secondLink);
        string address = first.MacAddress;
        Assert.StartsWith("02:", address);
        Assert.NotEqual(address, second.MacAddress);
        first.WriteIo1(1, 1);
        first.WriteIo1(2, 0x58); first.WriteIo1(3, 1); first.WriteIo1(4, 0xAA);
        Assert.NotEqual(address, first.MacAddress);
        first.Reset();
        Assert.Equal(address, first.MacAddress);
    }

    [Theory]
    [InlineData(true, 0x0B)]
    [InlineData(false, 0x09)]
    public void BroadcastReportsHashedOnlyForTheDatasheetFilter(bool exactFilter, byte expectedHigh)
    {
        var network = new VirtualEthernetSwitch();
        using var tx = network.Connect();
        using var receiver = new RrNetCartridge(network.Connect());
        receiver.WriteIo1(1, 1);
        receiver.WriteIo1(2, 4); receiver.WriteIo1(3, 1);
        receiver.WriteIo1(4, 0x45); receiver.WriteIo1(5, 0x0F);
        receiver.WriteIo1(2, 0x54); receiver.WriteIo1(5, 0x80);
        if (!exactFilter) receiver.WriteIo1(4, 1);
        receiver.WriteIo1(2, 0x12); receiver.WriteIo1(4, 0x40);
        byte[] frame = new byte[61];
        frame.AsSpan(0, 6).Fill(255);
        frame[^1] = 0xAB;
        tx.Send(frame);
        receiver.WriteIo1(2, 0x24);
        Assert.Equal(expectedHigh, receiver.ReadIo1(5));
        Assert.Equal(4, receiver.ReadIo1(4));
        Assert.Equal(0, receiver.ReadIo1(5));
        Assert.Equal(expectedHigh, receiver.ReadIo1(9));
        Assert.Equal(4, receiver.ReadIo1(8));
        Assert.Equal(61, receiver.ReadIo1(8));
        Assert.Equal(0, receiver.ReadIo1(9));
        for (int i = 0; i < frame.Length; i++) Assert.Equal(frame[i], receiver.ReadIo1((byte)(8 + (i & 1))));
        Assert.Equal(0, receiver.ReadIo1(9));
    }

    [Fact]
    public void Mk3IdentitySurvivesGuestWritesResetAndReconnectOnSameNetwork()
    {
        var network = new VirtualEthernetSwitch();
        using var peer = network.Connect();
        using var original = new RrNetCartridge(network.Connect());
        byte[] ReadId(RrNetCartridge card)
        {
            card.WriteIo1(1, 1);
            return [card.ReadIo1(12), card.ReadIo1(13), card.ReadIo1(14), card.ReadIo1(15)];
        }
        byte[] id = ReadId(original);
        Assert.Equal((byte)(id[0] ^ id[1] ^ 0x55), id[2]);
        Assert.Equal((byte)((id[0] + id[1] + id[2]) ^ 0xAA), id[3]);
        original.WriteIo1(2, 0x58);
        original.WriteIo1(3, 0x81);
        foreach (byte value in new byte[] { 10, 11, 12, 13, 14, 15 })
            original.WriteIo1((byte)(4 + (value & 1)), value);
        Assert.Equal("0A:0B:0C:0D:0E:0F", original.MacAddress);
        Assert.Equal(0x5E, original.ReadIo1(2));
        Assert.Equal(id, ReadId(original));
        original.Reset();
        Assert.Equal(id, ReadId(original));
        using var replacement = original.Reconnect();
        Assert.Equal(id, ReadId(replacement));
        Assert.NotEqual("0A:0B:0C:0D:0E:0F", original.MacAddress);
        replacement.WriteIo1(2, 0x12); replacement.WriteIo1(3, 1); replacement.WriteIo1(4, 0x80);
        replacement.WriteIo1(14, 4); replacement.WriteIo1(15, 0);
        for (int i = 0; i < 4; i++) replacement.WriteIo1((byte)(8 + (i & 1)), 0);
        Assert.True(peer.TryReceive(out _));
    }

    [Theory]
    [InlineData(3, false, false)]
    [InlineData(4, false, true)]
    [InlineData(1514, false, true)]
    [InlineData(1515, false, false)]
    [InlineData(1518, true, true)]
    [InlineData(1519, true, false)]
    public void TransmitBidChecksLengthAndCrcMode(int length, bool inhibitCrc, bool ready)
    {
        using var card = new RrNetCartridge(new VirtualEthernetSwitch().Connect());
        card.WriteIo1(1, 1);
        card.WriteIo1(13, (byte)(inhibitCrc ? 0x10 : 0));
        card.WriteIo1(14, (byte)length);
        card.WriteIo1(15, (byte)(length >> 8));
        card.WriteIo1(2, 0x38); card.WriteIo1(3, 1);
        Assert.Equal(ready ? 0x18 : 0x98, card.ReadIo1(4));
        Assert.Equal(ready ? 1 : 0, card.ReadIo1(5));
    }

    [Fact]
    public void RuntNeedsSeparateAcceptanceAndLeavesRxOkClear()
    {
        var network = new VirtualEthernetSwitch();
        using var sender = network.Connect();
        using var card = new RrNetCartridge(network.Connect());
        card.WriteIo1(1, 1);
        card.WriteIo1(2, 0x12); card.WriteIo1(3, 1); card.WriteIo1(4, 0x40);
        card.WriteIo1(2, 4); card.WriteIo1(5, 0x09);
        byte[] runt = [255, 255, 255, 255, 255, 255, 0];
        sender.Send(runt);
        card.WriteIo1(2, 0x24);
        Assert.Equal(0, card.ReadIo1(5));
        card.WriteIo1(2, 4); card.WriteIo1(5, 0x28);
        sender.Send(runt);
        card.WriteIo1(2, 0x24);
        Assert.Equal(0x28, card.ReadIo1(5));
        Assert.Equal(1, card.ReceivedFrames);
        Assert.Equal(1, card.DroppedFrames);
    }
}
