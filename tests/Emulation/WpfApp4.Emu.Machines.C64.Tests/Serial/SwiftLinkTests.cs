using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

/// <summary>SwiftLink-232 and Turbo232 cartridges: register windows, crystal, enhanced speeds, line wiring and NMI.</summary>
public sealed class SwiftLinkTests
{
    private const int Clock = 985_248;

    private static Mos6551 NewAcia() => new(new SerialHostEndpoint(), Clock, crystalMultiplier: 2);

    [Fact]
    public void RegistersAreInIo1_OrIo2()
    {
        var io1 = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        io1.WriteIo1(3, 0x1E);
        Assert.Equal(0x1E, io1.ReadIo1(3));
        Assert.Equal(0xFF, io1.ReadIo2(3));

        var io2 = new SwiftLinkCartridge(NewAcia(), io2: true, turbo: false);
        io2.WriteIo2(3, 0x1E);
        Assert.Equal(0x1E, io2.ReadIo2(3));
        Assert.Equal(0xFF, io2.ReadIo1(3));
    }

    [Fact]
    public void SwiftLink_MirrorsFourRegisters_Turbo232EveryThirtyTwoBytes()
    {
        var swiftLink = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        swiftLink.WriteIo1(3, 0x1E);
        Assert.Equal(swiftLink.ReadIo1(3), swiftLink.ReadIo1(7));

        var turbo = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: true);
        turbo.WriteIo1(3, 0x1E);
        Assert.Equal(turbo.ReadIo1(3), turbo.ReadIo1(0x23));
        Assert.Equal(0xFF, turbo.ReadIo1(4));
    }

    [Fact]
    public void DoubleCrystal_Doubles_TheTable()
    {
        var cart = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        cart.WriteIo1(3, 0x1F);
        Assert.Equal(38_400, cart.Acia.ChipSettings!.Baud);
    }

    [Fact]
    public void EnhancedSpeed()
    {
        var cart = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: true);

        cart.WriteIo1(3, 0x1E);
        Assert.Equal(0, cart.ReadIo1(7) & 4);
        cart.WriteIo1(7, 0);
        Assert.Equal(19_200, cart.Acia.ChipSettings!.Baud);

        cart.WriteIo1(3, 0x10);
        Assert.Equal(4, cart.ReadIo1(7) & 4);

        cart.WriteIo1(7, 0);
        Assert.Equal(230_400, cart.Acia.ChipSettings!.Baud);
        cart.WriteIo1(7, 1);
        Assert.Equal(115_200, cart.Acia.ChipSettings!.Baud);
        cart.WriteIo1(7, 2);
        Assert.Equal(57_600, cart.Acia.ChipSettings!.Baud);
        cart.WriteIo1(7, 3);
        Assert.Null(cart.Acia.ChipSettings);

        cart.WriteIo1(3, 0x1E);
        Assert.Equal(19_200, cart.Acia.ChipSettings!.Baud);
    }

    [Fact]
    public void Turbo232RunsAt230400FromPowerOnAndAfterReset()
    {
        var turbo = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: true);
        Assert.Equal(230_400, turbo.Acia.ChipSettings!.Baud);

        turbo.WriteIo1(3, 0x1E);
        turbo.WriteIo1(7, 2);
        turbo.Reset();
        Assert.Equal(230_400, turbo.Acia.ChipSettings!.Baud);
    }

    [Fact]
    public void SwiftLinkHasNoEnhancedBaudAfterReset()
    {
        var swiftLink = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        swiftLink.WriteIo1(3, 0x1E);
        swiftLink.Reset();
        Assert.Null(swiftLink.Acia.EnhancedBaud);
    }

    [Fact]
    public void DcdAndDsr_AreSwapped_AndOpenInputsAreActive()
    {
        var cart = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        Assert.Equal(0, cart.ReadIo1(1) & 0x60);

        cart.Acia.SetDeviceLines(new(Cts: true, Dsr: false, Dcd: true, Ri: false));
        Assert.Equal(0x20, cart.ReadIo1(1) & 0x60);
    }

    [Fact]
    public void Nmi_FollowsTheChipIrq()
    {
        var cart = new SwiftLinkCartridge(NewAcia(), io2: false, turbo: false);
        cart.WriteIo1(3, 0x1F);
        cart.WriteIo1(2, 0x09); // DTR on, receiver interrupt enabled

        cart.Acia.TrySendToComputer(0x41);
        for (var i = 0; i < 100_000 && !cart.Nmi; i++) cart.Advance(1);
        Assert.True(cart.Nmi);

        cart.ReadIo1(0);
        cart.ReadIo1(1); // status read clears the interrupt
        Assert.False(cart.Nmi);
    }

    [Fact]
    public void CycleMachine_DeliversNmiToTheCpu()
    {
        // NMI handler at $E100: read the data and status registers to acknowledge, count in $C000, RTI.
        var program = Enumerable.Repeat((byte)0xEA, 0x10A).ToArray();
        byte[] code =
        [
            0x4C, 0x00, 0xE0,       // $E000: JMP $E000
        ];
        code.CopyTo(program, 0);
        byte[] handler =
        [
            0xAD, 0x00, 0xDE,       // LDA $DE00
            0xAD, 0x01, 0xDE,       // LDA $DE01
            0xEE, 0x00, 0xC0,       // INC $C000
            0x40,                   // RTI
        ];
        handler.CopyTo(program, 0x100);
        var roms = C64CycleMachine.CreateTestRoms(program, nmiVector: 0xE100);
        var built = C64CycleMachine.Create(roms, serialInterface: C64SerialInterface.SwiftLinkDe);
        var acia = Assert.IsType<Mos6551>(built.Devices["serial-line"]);
        var bus = built.Machine.Bus;

        built.Machine.Run(100, CancellationToken.None); // the insertion requested a reset
        bus.Write(0xDE03, 0x1F);
        bus.Write(0xDE02, 0x09);
        acia.TrySendToComputer(0x41);
        built.Machine.Run(20_000, CancellationToken.None);

        Assert.Equal(1, bus.Read(0xC000));
    }
}
