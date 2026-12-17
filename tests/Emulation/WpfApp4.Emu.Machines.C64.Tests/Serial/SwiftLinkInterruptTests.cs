using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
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
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(program, nmiVector: 0xE100), serialInterface: C64SerialInterface.SwiftLinkDe);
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

    /// <summary>
    /// The NMI pin stays low until the status register is read, and the 6502 holds a detected edge until it serves it.
    /// An edge that falls while the CPU is entering an IRQ must not be lost, or the pin never produces another one.
    /// </summary>
    [Fact]
    public void Nmi_ThatFallsDuringAnIrqEntry_IsNotLost()
    {
        const int bytes = 2_000;
        // $E000: CIA1 timer A interrupts every 98 cycles, which drifts across the byte time; CLI ; JMP self.
        // NMI handler at $E100: PHA ; LDA $DE01 ; LDA $DE00 ; INC $C000 ; BNE +3 ; INC $C001 ; PLA ; RTI
        // IRQ handler at $E200: PHA ; LDA $DC0D ; PLA ; RTI
        var program = Enumerable.Repeat((byte)0xEA, 0x210).ToArray();
        byte[] main =
        [
            0xA9, 0x61, 0x8D, 0x04, 0xDC, 0xA9, 0x00, 0x8D, 0x05, 0xDC, 0xA9, 0x81, 0x8D, 0x0D, 0xDC,
            0xA9, 0x11, 0x8D, 0x0E, 0xDC, 0x58, 0x4C, 0x15, 0xE0,
        ];
        byte[] nmi = [0x48, 0xAD, 0x01, 0xDE, 0xAD, 0x00, 0xDE, 0xEE, 0x00, 0xC0, 0xD0, 0x03, 0xEE, 0x01, 0xC0, 0x68, 0x40];
        byte[] irq = [0x48, 0xAD, 0x0D, 0xDC, 0x68, 0x40];
        main.CopyTo(program, 0);
        nmi.CopyTo(program, 0x100);
        irq.CopyTo(program, 0x200);
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(program, irqVector: 0xE200, nmiVector: 0xE100),
            serialInterface: C64SerialInterface.SwiftLinkDe);
        var acia = Assert.IsType<Mos6551>(built.Devices["serial-line"]);
        var bus = built.Machine.Bus;

        built.Machine.Run(100, CancellationToken.None); // the insertion requested a reset
        bus.Write(0xDE03, 0x1F);
        bus.Write(0xDE02, 0x09);
        acia.FarSettings = acia.ChipSettings!;
        var sent = 0;
        // 2000 characters of 257 cycles each, with room for the handlers.
        for (var i = 0; i < 700; i++)
        {
            while (sent < bytes && acia.TrySendToComputer((byte)sent)) sent++;
            built.Machine.Run(1_000, CancellationToken.None);
        }

        Assert.Equal(bytes, bus.Read(0xC000) | (bus.Read(0xC001) << 8));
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
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(program, nmiVector: 0xE100), serialInterface: C64SerialInterface.SwiftLinkDe);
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
