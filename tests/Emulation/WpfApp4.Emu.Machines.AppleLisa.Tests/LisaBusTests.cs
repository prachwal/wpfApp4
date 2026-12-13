using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The two windows the boot ROM uses besides the translated address space: bank 0 of the special space
/// ($0000-$3FFF, the ROM mirror with the RAM the 68000 stack lives in underneath) and the I/O window
/// ($FC0000-$FFFFFF, physical address = low 16 bits) that reaches the MMU, video and VIA registers.
/// </summary>
public sealed class LisaBusTests
{
    [Fact]
    public void LowRomWindowWritesReachTheRamUnderTheRomMirror()
    {
        byte[] rom = new byte[0x4000];
        rom[0x0400] = 0x5A;
        rom[0x1000] = 0x77;
        AppleLisaBus bus = new(rom, 512 * 1024);

        bus.WriteWordBigEndian(0x001000, 0xA55A, M68kFunctionCode.SupervisorData);

        Assert.False(bus.ConsumeBusError());
        Assert.Equal((byte)0xA5, bus.Ram[0x1000]);
        Assert.Equal((byte)0x5A, bus.Ram[0x1001]);
        Assert.Equal((byte)0xA5, bus.ReadByte(0x001000, M68kFunctionCode.SupervisorData));   // RAM took the byte over.
        Assert.Equal((byte)0x5A, bus.ReadByte(0x000400, M68kFunctionCode.SupervisorData));   // An untouched byte stays ROM.
        Assert.Equal((byte)0x77, bus.ReadByte(0x00FE1000, M68kFunctionCode.SupervisorData)); // The $FE mirror, where the ROM runs, always reads the image.
    }

    [Fact]
    public void SupervisorStackPushAndPopThroughTheRomWindowKeepTheirData()
    {
        byte[] rom = new byte[0x4000];
        rom[0] = 0x00; rom[1] = 0x00; rom[2] = 0x04; rom[3] = 0x80; // Reset SSP $000480, inside the ROM window.
        rom[4] = 0x00; rom[5] = 0xFE; rom[6] = 0x00; rom[7] = 0x10; // Reset PC $FE0010.
        byte[] code = [0x2F, 0x3C, 0x12, 0x34, 0x56, 0x78, 0x20, 0x17, 0x60, 0xFE]; // MOVE.L #$12345678,-(A7); MOVE.L (A7),D0; BRA.S *
        code.CopyTo(rom, 0x10);
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;

        for (int i = 0; i < 2; i++) _ = machine.Machine.RunInstruction();

        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
        Assert.Equal(0x1234_5678u, (uint)cpu.GetRegister("D0"));
        Assert.Equal(0x0000_047Cu, (uint)cpu.GetRegister("SP")); // The pushed long word is still on the stack.
        Assert.False(machine.Bus.ConsumeBusError());
    }

    [Fact]
    public void RomWindowTakeoverIsPartOfTheMachineSnapshot()
    {
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], new byte[0x4000]);
        machine.Bus.WriteWordBigEndian(0x000400, 0xBEEF, M68kFunctionCode.SupervisorData);
        AppleLisaMachineSnapshot saved = machine.Capture();

        machine.Reset();
        Assert.Equal((byte)0x00, machine.Bus.ReadByte(0x000400, M68kFunctionCode.SupervisorData)); // Back to the ROM image.

        machine.Restore(saved);
        Assert.Equal((byte)0xBE, machine.Bus.ReadByte(0x000400, M68kFunctionCode.SupervisorData));
    }

    [Fact]
    public void IoWindowReachesTheVblRegistersAndTheKeyboardViaWithoutMmuDescriptors()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);

        bus.WriteByte(0x00FC_E01A, 0, M68kFunctionCode.SupervisorData); // Physical $E01A: enable the vertical retrace mask.
        Assert.False(bus.ConsumeBusError());
        Assert.True(bus.VblankMasked);

        bus.RaiseVblank();
        Assert.Equal((byte)0x04, bus.ReadByte(0x00FC_F800, M68kFunctionCode.SupervisorData)); // Physical $F800: retrace status, bit 2.
        Assert.False(bus.ConsumeBusError());

        bus.WriteByte(0x00FC_DD85, 0x01, M68kFunctionCode.SupervisorData); // DDRB: PB0 drives the COPS reset line.
        bus.WriteByte(0x00FC_DD81, 0x00, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x00, bus.CopsVia.PortBOutput & 0x01);
        bus.WriteByte(0x00FC_DD81, 0x01, M68kFunctionCode.SupervisorData);
        Assert.Equal(0x01, bus.CopsVia.PortBOutput & 0x01);
        Assert.False(bus.ConsumeBusError());
    }

    [Fact]
    public void DescriptorRegistersLiveInSetupModeAndSelectTheSpaceAfterItIsDropped()
    {
        byte[] rom = new byte[0x4000];
        rom[0x00F6] = 0x30;
        AppleLisaBus bus = new(rom, 512 * 1024);
        Assert.True(bus.Mmu.Setup);

        // The boot ROM programmes its three descriptors with FCE010/FCE012 around each pair.
        bus.WriteWordBigEndian(0x00FC_8000, 0x0900, M68kFunctionCode.SupervisorData); // Segment 126 ($FC0000): I/O, base 0.
        bus.WriteWordBigEndian(0x00FC_8008, 0x0000, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0x00FE_8000, 0x0F00, M68kFunctionCode.SupervisorData); // Segment 127 ($FE0000): special space.
        Assert.Equal(new LisaSegment(0x0000, 0x0900), bus.Mmu.GetSegment(0, 126));
        Assert.Equal(new LisaSegment(0x0000, 0x0F00), bus.Mmu.GetSegment(0, 127));

        bus.WriteByte(0x00FC_E012, 0, M68kFunctionCode.SupervisorData); // CLR.B $FCE012: leave SETUP mode.
        Assert.False(bus.Mmu.Setup);

        LisaTranslation io = bus.Mmu.Translate(0x00FC_E00A, M68kFunctionCode.SupervisorData, write: false);
        Assert.True(io.Valid);
        Assert.Equal(LisaSpace.Io, io.Space);
        Assert.Equal(0x0000_E00Au, io.PhysicalAddress);

        LisaTranslation special = bus.Mmu.Translate(0x00FE_00F6, M68kFunctionCode.SupervisorData, write: false);
        Assert.True(special.Valid);
        Assert.Equal(LisaSpace.Special, special.Space);
        Assert.Equal((byte)0x30, bus.ReadByte(0x00FE_00F6, M68kFunctionCode.SupervisorData)); // Still the ROM image.
        Assert.False(bus.ConsumeBusError());
    }

    [Fact]
    public void SetupAndContextRegistersActOnReadAndReadBackAsZero()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.WriteByte(0x00FC_E012, 0, M68kFunctionCode.SupervisorData);
        Assert.False(bus.Mmu.Setup);

        Assert.Equal(0, bus.ReadByte(0x00FC_E010, M68kFunctionCode.SupervisorData)); // TST.B $FCE010 enters SETUP mode.
        Assert.True(bus.Mmu.Setup);
        Assert.Equal(0, bus.ReadByte(0x00FC_E00A, M68kFunctionCode.SupervisorData)); // TST.B $FCE00A sets context bit 0.
        Assert.Equal(1, bus.Mmu.Segment1Context);
        Assert.Equal(0, bus.ReadByte(0x00FC_E008, M68kFunctionCode.SupervisorData)); // TST.B $FCE008 clears it.
        Assert.Equal(0, bus.Mmu.Segment1Context);
        Assert.False(bus.ConsumeBusError());
    }
}
