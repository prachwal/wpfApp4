using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>The NE2000 on the AT bus of the Generic PC 386 (T16 stage 4): ports, IRQ through the cascaded PIC, word access, reset, and no trace without the card.</summary>
public sealed class AtBusNe2000Tests
{
    private static readonly MachineProfile Profile = new(Pc386Machine.ProfileName, "80386", Pc386Machine.ClockHz, [], [], []);

    private static BuiltMachine Build(Ne2000Config? network, ReadOnlyMemory<byte>? bios = null) =>
        Pc386Machine.Create(Profile, bios, Pc386Hardware.Default with { Network = network, CmosDirectory = AtTestSupport.TempCmosDirectory() });

    private static AtBus Bus(Ne2000Config? network) => Assert.IsType<AtBus>(Build(network).Machine.Bus);

    [Fact]
    public void WithoutTheCard_TheNe2000PortsReadFFhAndNothingIsListed()
    {
        var built = Build(null);
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        Assert.Null(bus.Ne2000);
        Assert.DoesNotContain("network", built.Devices.Keys);
        Assert.Equal(0xFF, bus.In(0x300));
        Assert.Equal(0xFF, bus.In(0x31F));
        bus.Out(0x300, 0x21); // ignored
        Assert.Equal(0xFF, bus.In(0x300));
    }

    [Fact]
    public void WithTheCard_TheRegistersAnswerOnTheConfiguredPortsOnly()
    {
        var built = Build(new Ne2000Config(BasePort: 0x320, Irq: 11));
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);

        Assert.Same(bus.Ne2000, built.Devices["network"]);
        Assert.Equal(0x21, bus.In(0x320)); // CR after reset: stopped, remote DMA aborted
        Assert.Equal(0xFF, bus.In(0x300)); // the default port is not decoded
        Assert.Equal(0xFF, bus.In(0x340)); // one past the 32 ports
        Assert.Equal(0x320, bus.Ne2000!.BasePort);
        Assert.Equal(11, bus.Ne2000.Irq);
        Assert.False(bus.Ne2000.Backend.Connected);
    }

    [Fact]
    public void Prom_ShouldReadBackThroughRemoteDma_WithByteAndWordAccess()
    {
        var bus = Bus(new Ne2000Config(MacAddress: "02:11:22:33:44:55"));
        bus.Out(0x300, 0x22);
        bus.Out(0x30E, 0x49); // 16-bit transfers
        bus.Out(0x308, 0); bus.Out(0x309, 0); bus.Out(0x30A, 32); bus.Out(0x30B, 0);
        bus.Out(0x300, 0x0A); // remote read

        var prom = new byte[32];
        for (var i = 0; i < 32; i += 2)
        {
            var word = bus.InWord(0x310);
            prom[i] = (byte)word;
            prom[i + 1] = (byte)(word >> 8);
        }

        Assert.Equal(new byte[] { 0x02, 0x02, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55 }, prom[..12]); // each MAC byte twice
        Assert.Equal(new byte[] { 0x57, 0x57, 0x57, 0x57 }, prom[28..]); // the NE2000 signature
        Assert.NotEqual(0, bus.In(0x307) & 0x40); // remote DMA complete
    }

    [Fact]
    public void SramRoundTrip_WithWordWrites_AndByteReadBack()
    {
        var bus = Bus(new Ne2000Config());
        bus.Out(0x300, 0x22); bus.Out(0x30E, 0x49);
        bus.Out(0x308, 0); bus.Out(0x309, 0x40); bus.Out(0x30A, 4); bus.Out(0x30B, 0);
        bus.Out(0x300, 0x12); // remote write
        bus.OutWord(0x310, 0xBBAA);
        bus.OutWord(0x310, 0xDDCC);

        bus.Out(0x30E, 0x48); // byte transfers
        bus.Out(0x308, 0); bus.Out(0x309, 0x40); bus.Out(0x30A, 4); bus.Out(0x30B, 0);
        bus.Out(0x300, 0x0A);
        Assert.Equal([0xAA, 0xBB, 0xCC, 0xDD], new[] { bus.In(0x310), bus.In(0x310), bus.In(0x310), bus.In(0x310) });
    }

    [Theory]
    [InlineData(10, 0x04, true)] // IRQ 10 = slave line 2
    [InlineData(3, 0x08, false)] // IRQ 3 = master line 3
    public void ReceivedFrame_ShouldRaiseTheConfiguredIrq_AndTheIsrWriteClearsIt(int irq, byte line, bool slave)
    {
        var bus = Bus(new Ne2000Config(Irq: irq));
        var ring = slave ? bus.InterruptController.Slave : bus.InterruptController.Master;
        // Ring 46h-80h, internal loopback so the frame the card sends arrives in its own ring (net-none has no peer).
        bus.Out(0x300, 0x21); bus.Out(0x30E, 0x48);
        bus.Out(0x301, 0x46); bus.Out(0x302, 0x80); bus.Out(0x303, 0x46); bus.Out(0x30C, 0x04); bus.Out(0x30D, 0x02);
        bus.Out(0x300, 0x61); for (var i = 0; i < 6; i++) bus.Out((ushort)(0x301 + i), (byte)(0x10 + i)); bus.Out(0x307, 0x47);
        bus.Out(0x300, 0x22); bus.Out(0x30F, 0x01); // IMR: PRX
        bus.Out(0x300, 0x22);
        // a 60-byte frame in the transmit buffer at 40h, addressed to the broadcast address
        bus.Out(0x30E, 0x48); bus.Out(0x308, 0); bus.Out(0x309, 0x40); bus.Out(0x30A, 60); bus.Out(0x30B, 0); bus.Out(0x300, 0x12);
        for (var i = 0; i < 60; i++) bus.Out(0x310, i < 6 ? (byte)0xFF : (byte)i);
        bus.Out(0x304, 0x40); bus.Out(0x305, 60); bus.Out(0x306, 0);
        bus.Out(0x300, 0x26); // transmit

        Assert.NotEqual(0, ring.RequestRegister & line);
        Assert.Equal(0x03, bus.In(0x307) & 0x03); // PRX and PTX
        bus.Out(0x307, 0x01); // acknowledge PRX
        Assert.Equal(0, ring.RequestRegister & line);
        Assert.Equal(1, bus.Ne2000!.Stats.RxPackets);
    }

    [Fact]
    public void NetNone_DropsFramesTheGuestSends()
    {
        var bus = Bus(new Ne2000Config());
        bus.Out(0x300, 0x22);
        bus.Out(0x304, 0x40); bus.Out(0x305, 64); bus.Out(0x306, 0);
        bus.Out(0x300, 0x26);

        Assert.Equal(1, bus.Ne2000!.Stats.TxPackets);
        Assert.Equal(0, bus.Ne2000.Stats.RxPackets);
        bus.Advance(10_000);
        Assert.Equal(0, bus.Ne2000.Stats.RxPackets); // nothing ever comes back
    }

    [Fact]
    public void BusReset_ShouldResetTheCard()
    {
        var bus = Bus(new Ne2000Config());
        bus.Out(0x300, 0x22);
        bus.Out(0x30F, 0x7F);
        Assert.Equal(0x22, bus.In(0x300));

        bus.Reset();

        Assert.Equal(0x21, bus.In(0x300));
    }

    [Fact]
    public void Cpu386_ShouldReadThePromWithRepInsw()
    {
        // F000:0000 in real mode: start the NIC, 16-bit remote DMA read of the 32-byte PROM into 0000:1000 with REP INSW, HLT.
        byte[] program =
        [
            0xBA, 0x00, 0x03, 0xB0, 0x22, 0xEE,             // CR = start
            0xBA, 0x0E, 0x03, 0xB0, 0x49, 0xEE,             // DCR = word transfers
            0xBA, 0x08, 0x03, 0x30, 0xC0, 0xEE,             // RSAR0 = 0
            0xBA, 0x09, 0x03, 0xEE,                         // RSAR1 = 0
            0xBA, 0x0A, 0x03, 0xB0, 0x20, 0xEE,             // RBCR0 = 32
            0xBA, 0x0B, 0x03, 0x30, 0xC0, 0xEE,             // RBCR1 = 0
            0xBA, 0x00, 0x03, 0xB0, 0x0A, 0xEE,             // CR = remote read
            0xBA, 0x10, 0x03, 0x31, 0xC0, 0x8E, 0xC0,       // DX = data port, ES = 0
            0xBF, 0x00, 0x10, 0xB9, 0x10, 0x00, 0xFC,       // DI = 1000h, CX = 16, CLD
            0xF3, 0x6D, 0xF4,                               // REP INSW, HLT
        ];
        var bios = Pc386Machine.CreateTestBios();
        program.CopyTo(bios, 0);
        var built = Build(new Ne2000Config(MacAddress: "52:54:00:0a:0b:0c"), bios);
        built.Machine.Reset();

        built.Machine.Run(100_000, CancellationToken.None);

        var bus = (AtBus)built.Machine.Bus;
        Assert.Equal(new byte[] { 0x52, 0x52, 0x54, 0x54, 0x00, 0x00, 0x0A, 0x0A, 0x0B, 0x0B, 0x0C, 0x0C }, Enumerable.Range(0, 12).Select(i => bus.Read((uint)(0x1000 + i))).ToArray());
        Assert.Equal(0x57, bus.Read(0x101F));
    }
}
