using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaCopsViaTests
{
    [Fact]
    public void MappedViaCarriesRomResetAndCopsDataReadySignals()
    {
        byte[] rom = new byte[0x4000];
        rom[0x10] = 0x4E; rom[0x11] = 0x71;
        rom[0x12] = 0x4E; rom[0x13] = 0x71;
        rom[0x68] = 0; rom[0x69] = 0; rom[0x6A] = 0; rom[0x6B] = 0x30;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        AppleLisaBus bus = machine.Bus;
        bus.Mmu.SetSegment(0, 0, 0, 0x0900); // Segment 0 is the I/O space: physical $D000-$FFFF.

        bus.WriteByte(0xDD81, 0x00, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xDD85, 0x01, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x00, bus.CopsVia.PortBOutput & 0x01); // PB0 asserts COPS reset.
        bus.WriteByte(0xDD81, 0x01, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x01, bus.CopsVia.PortBOutput & 0x01); // PB0 releases COPS reset.

        bus.WriteByte(0xDD97, 0x01, M68kFunctionCode.SupervisorData); // Latch port A on CA1.
        bus.WriteByte(0xDD99, 0x09, M68kFunctionCode.SupervisorData); // CA1 rising edge, CA2 handshake.
        bus.WriteByte(0xDD9D, 0x82, M68kFunctionCode.SupervisorData); // Enable CA1 interrupt.
        bus.CopsVia.PortAInput = 0xB6;
        bus.CopsVia.SetCa1(true);

        Assert.True(bus.CopsVia.Irq);
        Assert.Equal(0x02, bus.ReadByte(0xDD9B, M68kFunctionCode.SupervisorData) & 0x02);
        Assert.Equal(0xB6, bus.ReadByte(0xDD83, M68kFunctionCode.SupervisorData));
        Assert.False(bus.CopsVia.Irq); // Reading ORA consumes the latched byte and CA1 flag.

        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        cpu.SetRegister("SP", 0x1FFFE);
        cpu.SetRegister("SR", 0x2000);
        cpu.SetRegister("PC", 0x10);
        bus.CopsVia.PortAInput = 0x80;
        bus.CopsVia.SetCa1(false);
        bus.CopsVia.SetCa1(true);
        Assert.True(bus.CopsVia.Irq);
        machine.Machine.Idle(1);

        _ = machine.Machine.RunInstruction();

        Assert.Equal(0x30u, cpu.ProgramCounter);
    }
}
