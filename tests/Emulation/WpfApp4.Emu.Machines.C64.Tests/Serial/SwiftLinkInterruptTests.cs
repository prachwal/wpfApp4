using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Serial;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

/// <summary>SwiftLink NMI in the cycle machine: every edge reaches the CPU, and releasing the cartridge frees the NMI line.</summary>
public sealed class SwiftLinkInterruptTests
{
    [Fact]
    public void Nmi_IsDeliveredForEveryByte_WhileTheProgramPollsTheStatusRegister()
    {
        const int bytes = 200;
        // $E000: LDA $DE01 (status read clears the IRQ) ; JMP $E000
        // NMI handler at $E100: LDA $DE00 (clears receive full) ; INC $C000 ; RTI
        var program = Enumerable.Repeat((byte)0xEA, 0x10A).ToArray();
        byte[] main = [0xAD, 0x01, 0xDE, 0x4C, 0x00, 0xE0];
        byte[] handler = [0xAD, 0x00, 0xDE, 0xEE, 0x00, 0xC0, 0x40];
        main.CopyTo(program, 0);
        handler.CopyTo(program, 0x100);
        var built = C64CycleMachine.Create(C64Machine.CreateTestRoms(program, nmiVector: 0xE100), serialInterface: C64SerialInterface.SwiftLinkDe);
        var acia = Assert.IsType<Mos6551>(built.Devices["serial-line"]);
        var bus = built.Machine.Bus;

        built.Machine.Run(100, CancellationToken.None); // the insertion requested a reset
        bus.Write(0xDE03, 0x1F);
        bus.Write(0xDE02, 0x09);
        acia.FarSettings = acia.ChipSettings!;
        for (var i = 0; i < bytes; i++) Assert.True(acia.TrySendToComputer((byte)i));

        built.Machine.Run(70_000, CancellationToken.None); // 200 frames of about 257 cycles at 38400 baud

        Assert.Equal(bytes, bus.Read(0xC000));
    }

    [Fact]
    public void Eject_ReleasesTheCartridgeNmi_SoRestoreReachesTheCpuAgain()
    {
        // $E000: JMP $E000 ; NMI handler at $E100: INC $C000 ; RTI. The handler does not read the ACIA, so the
        // cartridge keeps its NMI asserted until the cartridge is ejected.
        var program = Enumerable.Repeat((byte)0xEA, 0x104).ToArray();
        byte[] main = [0x4C, 0x00, 0xE0];
        byte[] handler = [0xEE, 0x00, 0xC0, 0x40];
        main.CopyTo(program, 0);
        handler.CopyTo(program, 0x100);
        var built = C64CycleMachine.Create(C64Machine.CreateTestRoms(program, nmiVector: 0xE100), serialInterface: C64SerialInterface.SwiftLinkDe);
        var acia = Assert.IsType<Mos6551>(built.Devices["serial-line"]);
        var bus = built.Machine.Bus;
        var keyboard = Assert.IsType<C64Keyboard>(built.Devices["keyboard"]);

        built.Machine.Run(100, CancellationToken.None); // the insertion requested a reset
        bus.Write(0xDE03, 0x1F);
        bus.Write(0xDE02, 0x09);
        acia.TrySendToComputer(0x41);
        built.Machine.Run(5_000, CancellationToken.None);
        Assert.Equal(1, bus.Read(0xC000));

        ((IC64ExpansionPort)bus).Eject();
        built.Machine.Run(100, CancellationToken.None); // the eject reset releases the cartridge sources

        keyboard.SetRestore(true);
        built.Machine.Run(100, CancellationToken.None);

        Assert.Equal(1, bus.Read(0xC000));
    }
}
