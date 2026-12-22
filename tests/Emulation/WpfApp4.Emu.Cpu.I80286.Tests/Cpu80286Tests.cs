using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286Tests
{
    [Theory]
    [InlineData(0x07, 0x8E, 0xC0, 0x26)] // POP ES; MOV ES:[0],AL
    [InlineData(0x17, 0x8E, 0xD0, 0x36)] // POP SS; MOV SS:[0],AL
    [InlineData(0x1F, 0x8E, 0xD8, 0x3E)] // POP DS; MOV DS:[0],AL
    public void ProtectedModePopSegment_ShouldReloadDescriptorCache(byte popOpcode, byte moveSegmentOpcode, byte moveSegmentModRm, byte readSegmentPrefix)
    {
        byte[] program =
        [
            0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
            0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // MOV AX,1; LMSW AX
            0xB8, 0x10, 0x00, moveSegmentOpcode, moveSegmentModRm, // MOV AX,10; MOV segment,AX
            popOpcode, // POP segment
            readSegmentPrefix,
            0xA0, 0x00, 0x00, // MOV AL,[0]
            0xF4
        ];
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x001F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0xF0000, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0x500, access: 0x92);
        WriteDescriptor(bus, 0x0318, limit: 0xFFFF, baseAddress: 0x900, access: 0x92);
        var stackAddress = popOpcode == 0x17 ? 0x0D00u : 0x0800u;
        bus.Write(stackAddress, 0x18);
        bus.Write(stackAddress + 1, 0x00);
        bus.Write(0x0500, 0x11);
        bus.Write(0x0900, 0x42);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);

        for (var index = 0; index < 7; index++) cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x42);
    }

    [Theory]
    [InlineData(0xE4)] // IN AL,Ib
    [InlineData(0xE5)] // IN AX,Ib
    [InlineData(0xE6)] // OUT Ib,AL
    [InlineData(0xE7)] // OUT Ib,AX
    [InlineData(0xEC)] // IN AL,DX
    [InlineData(0xED)] // IN AX,DX
    [InlineData(0xEE)] // OUT DX,AL
    [InlineData(0xEF)] // OUT DX,AX
    [InlineData(0x6C)] // INS BYTE PTR ES:[DI],DX
    [InlineData(0x6D)] // INS WORD PTR ES:[DI],DX
    [InlineData(0x6E)] // OUTS DX,BYTE PTR DS:[SI]
    [InlineData(0x6F)] // OUTS DX,WORD PTR DS:[SI]
    [InlineData(0xFA)] // CLI
    [InlineData(0xFB)] // STI
    [InlineData(0xF4)] // HLT
    [InlineData(0x0F)] // LOADALL (0F 05)
    public void ProtectedModeRing3_ShouldRejectPrivilegedInstructions(byte opcode)
    {
        var (cpu, bus, ports) = CreateWithPorts(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0]); // LMSW AX
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x006F);
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        // DPL 3, present, readable 16-bit code segment at selector 0x10.
        bus.Write(0x0310, 0xFF); bus.Write(0x0311, 0xFF); bus.Write(0x0312, 0x00); bus.Write(0x0313, 0x00);
        bus.Write(0x0314, 0x00); bus.Write(0x0315, 0xFA); bus.Write(0x0316, 0x00); bus.Write(0x0317, 0x00);
        // DPL 3 interrupt gate for #GP, targeting selector 0x13 and handler 0200.
        bus.WriteWord(0x0468, 0x0200); bus.WriteWord(0x046A, 0x0013);
        bus.Write(0x046C, 0x00); bus.Write(0x046D, 0xE6); bus.WriteWord(0x046E, 0x0000);
        bus.Write(0x0230, opcode);
        bus.Write(0x0231, 0x05);
        bus.Write(0x0200, 0xF4);
        cpu.SetRegister("FLAGS", 0x0202); // IOPL = 0, IF = 1.
        cpu.SetRegister("SP", 0x0800);

        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0013); // Enter ring 3 for this isolated privilege check.
        cpu.SetRegister("IP", 0x0100);
        cpu.SetRegister("DX", 0x1234);
        cpu.SetRegister("AL", 0x56);

        cpu.Step();

        ports.Outputs.Should().BeEmpty();
        cpu.GetRegister("CS").Should().Be(0x0013);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.Halted.Should().BeFalse();
    }

    [Fact]
    public void ProtectedModeIret_ShouldLoadValidatedCodeSegmentAndFlags()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x123000, access: 0x9A);
        bus.Write(0xF0100, 0xCF); // IRET
        bus.Write(0x123200, 0xF4); // HLT at restored CS:IP
        bus.WriteWord(0x0700, 0x0200);
        bus.WriteWord(0x0702, 0x0008);
        bus.WriteWord(0x0704, 0x3202); // IOPL 3, IF set
        cpu.SetRegister("SP", 0x0700);
        cpu.SetRegister("AX", 1);

        cpu.Step(); // LGDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // IRET

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x0706);
        cpu.GetRegister("FLAGS").Should().Be(0x3202);
        cpu.Step();
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeIretAtRing3_ShouldPreserveIoplAndIfWhenRestoringFlags()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0, access: 0xFA);
        bus.Write(0x0230, 0xCF);
        bus.WriteWord(0x0700, 0x0200);
        bus.WriteWord(0x0702, 0x0013);
        bus.WriteWord(0x0704, 0x3202); // Attempt to raise IOPL and enable IF.
        cpu.SetRegister("AX", 1);

        cpu.Step(); // LGDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0013);
        cpu.SetRegister("IP", 0x0100);
        cpu.SetRegister("SP", 0x0700);
        cpu.SetRegister("FLAGS", 0x0002); // CPL 3, IOPL 0, IF clear.
        cpu.Step(); // IRET

        cpu.GetRegister("CS").Should().Be(0x0013);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x0706);
        cpu.GetRegister("FLAGS").Should().Be(0x0002);
    }

    [Fact]
    public void ProtectedModeIret_ShouldRestoreOuterPrivilegeCodeAndStack()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x001F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x80, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0x123000, access: 0xFA);
        WriteDescriptor(bus, 0x0318, limit: 0x08FF, baseAddress: 0x50000, access: 0xF2);
        bus.Write(0x0180, 0xCF); // IRET at ring-0 CS:IP after test setup.
        bus.WriteWord(0x0700, 0x0200);
        bus.WriteWord(0x0702, 0x0013);
        bus.WriteWord(0x0704, 0x3202);
        bus.WriteWord(0x0706, 0x0900);
        bus.WriteWord(0x0708, 0x001B);
        cpu.SetRegister("AX", 1);

        cpu.Step(); // LGDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0008);
        cpu.SetRegister("IP", 0x0100);
        cpu.SetRegister("SP", 0x0700);
        cpu.Step(); // IRET to ring 3

        cpu.GetRegister("CS").Should().Be(0x0013);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SS").Should().Be(0x001B);
        cpu.GetRegister("SP").Should().Be(0x0900);
        using var snapshot = System.Text.Json.JsonDocument.Parse(cpu.Capture().State);
        var state = snapshot.RootElement.GetProperty("State");
        state.GetProperty("CsCache").GetProperty("Base").GetUInt32().Should().Be(0x123000);
        state.GetProperty("SsCache").GetProperty("Base").GetUInt32().Should().Be(0x50000);
        state.GetProperty("DsCache").GetProperty("Valid").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void ProtectedModeInterruptGate_ShouldSwitchToTssStackAndIretBackToRing3()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x002F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x0107);
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x100000, access: 0x9A); // ring-0 code
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0x50000, access: 0x92); // ring-0 stack
        WriteDescriptor(bus, 0x0318, limit: 0xFFFF, baseAddress: 0x000230, access: 0xFA); // ring-3 code
        WriteDescriptor(bus, 0x0320, limit: 0xFFFF, baseAddress: 0x000230, access: 0xF2); // ring-3 stack
        WriteDescriptor(bus, 0x0328, limit: 0x002B, baseAddress: 0x000600, access: 0x81); // available TSS
        bus.WriteWord(0x0602, 0x0900); // CPL 0 SP
        bus.WriteWord(0x0604, 0x0010); // CPL 0 SS
        bus.WriteWord(0x0500, 0x0200); // INT 20h gate -> selector 8:0200
        bus.WriteWord(0x0502, 0x0008);
        bus.Write(0x0505, 0xE6); // present, DPL 3, interrupt gate
        bus.Write(0xF0100, 0xB8); bus.Write(0xF0101, 0x28); bus.Write(0xF0102, 0x00);
        bus.Write(0xF0103, 0x0F); bus.Write(0xF0104, 0x00); bus.Write(0xF0105, 0xD8); // MOV AX,28; LTR AX
        bus.Write(0x02B0, 0xCD); bus.Write(0x02B1, 0x20); // INT 20h at ring 3 CS:0100
        bus.Write(0x100200, 0xCF); // IRET at ring 0 handler
        cpu.SetRegister("AX", 1);
        cpu.SetRegister("FLAGS", 0x0202);

        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // MOV AX,28
        cpu.Step(); // LTR
        cpu.SetRegister("CS", 0x001B);
        cpu.SetRegister("SS", 0x0023);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // INT 20h enters CPL 0 through the TSS stack.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SS").Should().Be(0x0010);
        cpu.GetRegister("SP").Should().Be(0x08F6);
        bus.ReadWord(0x508F6).Should().Be(0x0102);
        bus.ReadWord(0x508F8).Should().Be(0x001B);
        bus.ReadWord(0x508FA).Should().Be(0x0202);
        bus.ReadWord(0x508FC).Should().Be(0x0800);
        bus.ReadWord(0x508FE).Should().Be(0x0023);
        cpu.GetRegister("FLAGS").Should().Be(0x0002); // IF and TF cleared by the interrupt gate.

        cpu.Step(); // IRET restores the outer-level CS:IP and SS:SP.
        cpu.GetRegister("CS").Should().Be(0x001B);
        cpu.GetRegister("IP").Should().Be(0x0102);
        cpu.GetRegister("SS").Should().Be(0x0023);
        cpu.GetRegister("SP").Should().Be(0x0800);
        cpu.GetRegister("FLAGS").Should().Be(0x0202);
    }

    [Fact]
    public void ProtectedModeCallGate_ShouldSwitchToTssStackAndPushOuterReturnFrame()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x0037);
        bus.WriteWord(0x0202, 0x0400);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0408, limit: 0xFFFF, baseAddress: 0x100000, access: 0x9A); // ring-0 code
        WriteDescriptor(bus, 0x0410, limit: 0xFFFF, baseAddress: 0x50000, access: 0x92); // ring-0 stack
        WriteDescriptor(bus, 0x0418, limit: 0xFFFF, baseAddress: 0x000230, access: 0xFA); // ring-3 code
        WriteDescriptor(bus, 0x0420, limit: 0x0803, baseAddress: 0x000230, access: 0xF2); // ring-3 stack
        WriteDescriptor(bus, 0x0428, limit: 0x002B, baseAddress: 0x000600, access: 0x81); // available TSS
        bus.WriteWord(0x0602, 0x0900); // CPL 0 SP
        bus.WriteWord(0x0604, 0x0010); // CPL 0 SS
        bus.WriteWord(0x0430, 0x0200); // call gate target IP
        bus.WriteWord(0x0432, 0x0008); // call gate target CS
        bus.Write(0x0434, 0x02); // copy two words from the caller stack
        bus.Write(0x0435, 0xE4); // present, DPL 3, 286 call gate
        bus.Write(0x02B0, 0x9A); bus.WriteWord(0x02B1, 0x0000); bus.WriteWord(0x02B3, 0x0033);
        bus.Write(0x100200, 0xCA); bus.WriteWord(0x100201, 4); // RETF 4 returns and removes two caller words.
        bus.Write(0xF0100, 0xB8); bus.Write(0xF0101, 0x28); bus.Write(0xF0102, 0x00);
        bus.Write(0xF0103, 0x0F); bus.Write(0xF0104, 0x00); bus.Write(0xF0105, 0xD8); // MOV AX,28; LTR AX
        cpu.SetRegister("AX", 1);
        cpu.Step(); // LGDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // MOV AX,28
        cpu.Step(); // LTR
        cpu.SetRegister("CS", 0x001B);
        cpu.SetRegister("SS", 0x0023);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);
        bus.WriteWord(0x0A30, 0x1111);
        bus.WriteWord(0x0A32, 0x2222);

        cpu.Step(); // CALL through the ring-3 call gate.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SS").Should().Be(0x0010);
        cpu.GetRegister("SP").Should().Be(0x08F4);
        bus.ReadWord(0x508F4).Should().Be(0x0105);
        bus.ReadWord(0x508F6).Should().Be(0x001B);
        bus.ReadWord(0x508F8).Should().Be(0x1111);
        bus.ReadWord(0x508FA).Should().Be(0x2222);
        bus.ReadWord(0x508FC).Should().Be(0x0800);
        bus.ReadWord(0x508FE).Should().Be(0x0023);

        cpu.Step(); // RETF to ring 3 and discard the two original parameters.
        cpu.GetRegister("CS").Should().Be(0x001B);
        cpu.GetRegister("IP").Should().Be(0x0105);
        cpu.GetRegister("SS").Should().Be(0x0023);
        cpu.GetRegister("SP").Should().Be(0x0804);
    }

    [Fact]
    public void ProtectedModeFarJumpThroughCallGate_ShouldKeepPrivilegeAndStack()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x002F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x80, access: 0x9A);
        bus.WriteWord(0x0328, 0x0200); // call gate target IP
        bus.WriteWord(0x032A, 0x0008); // call gate target CS
        bus.Write(0x032C, 0x00);
        bus.Write(0x032D, 0x84); // present, DPL 0, 286 call gate
        bus.Write(0x0180, 0xEA); bus.WriteWord(0x0181, 0); bus.WriteWord(0x0183, 0x0028);
        bus.Write(0x0280, 0x90);
        cpu.SetRegister("AX", 1);
        cpu.Step(); // LGDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0008);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);

        cpu.Step(); // JMP through the call gate without changing CPL.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("SP").Should().Be(0x0800);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProtectedModeTaskCall_ShouldSaveCurrentTaskAndIretToBacklinkTask(bool indirect)
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x003F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x0107);
        bus.WriteWord(0x0212, 0x0500);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x80, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0x50000, access: 0x92);
        WriteDescriptor(bus, 0x0328, limit: 0x002B, baseAddress: 0x600, access: 0x81);
        WriteDescriptor(bus, 0x0330, limit: 0x002B, baseAddress: 0x700, access: 0x81);
        bus.WriteWord(0x033A, 0x0030); // task gate selects TSS 2
        bus.Write(0x033D, 0x85); // present, DPL 0, task gate
        bus.Write(0x0180, 0x9A); bus.WriteWord(0x0181, 0); bus.WriteWord(0x0183, 0x0038); // CALL task gate
        bus.Write(0x0187, 0xEA); bus.WriteWord(0x0188, 0); bus.WriteWord(0x018A, 0x0030); // JMP TSS 2
        if (indirect)
        {
            // CS:CALL FAR [0400] uses the same task gate and has the same return IP.
            bus.Write(0x0180, 0x2E); bus.Write(0x0181, 0xFF); bus.Write(0x0182, 0x1E);
            bus.WriteWord(0x0183, 0x0400);
            bus.WriteWord(0x0480, 0); bus.WriteWord(0x0482, 0x0038);
            // CS:JMP FAR [0404] targets the TSS directly.
            bus.Write(0x0187, 0x2E); bus.Write(0x0188, 0xFF); bus.Write(0x0189, 0x2E);
            bus.WriteWord(0x018A, 0x0404);
            bus.WriteWord(0x0484, 0); bus.WriteWord(0x0486, 0x0030);
        }
        bus.Write(0x0185, 0xCD); bus.Write(0x0186, 0x20); // INT 20h task gate
        bus.WriteWord(0x0602, 0x0030); // IDT task gate targets TSS 2 (vector 20h)
        bus.Write(0x0605, 0x85); // present, DPL 0, task gate
        bus.Write(0x0280, 0xCF); // IRET in task 2 returns through backlink.
        WriteTssWord(bus, 0x700, 14, 0x0200);
        WriteTssWord(bus, 0x700, 16, 0x0002);
        WriteTssWord(bus, 0x700, 18, 0xBEEF);
        WriteTssWord(bus, 0x700, 26, 0x0900);
        WriteTssWord(bus, 0x700, 36, 0x0008);
        WriteTssWord(bus, 0x700, 38, 0x0010);
        bus.Write(0xF0100, 0xB8); bus.Write(0xF0101, 0x28); bus.Write(0xF0102, 0x00);
        bus.Write(0xF0103, 0x0F); bus.Write(0xF0104, 0x00); bus.Write(0xF0105, 0xD8); // MOV AX,28; LTR AX
        cpu.SetRegister("AX", 1);
        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // MOV AX,28
        cpu.Step(); // LTR
        cpu.SetRegister("CS", 0x0008);
        cpu.SetRegister("SS", 0x0010);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("AX", 0x1234);
        cpu.SetRegister("IP", 0x0100);

        cpu.Step(); // CALL switches to task 2.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("AX").Should().Be(0xBEEF);
        cpu.GetRegister("FLAGS").Should().Be(0x4002);
        cpu.GetRegister("MSW").Should().Be(0x0009);
        bus.ReadWord(0x700).Should().Be(0x0028);
        (bus.Read(0x0335) & 0x0F).Should().Be(3);

        cpu.Step(); // IRET switches to the backlink task.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0105);
        cpu.GetRegister("AX").Should().Be(0x1234);
        (cpu.GetRegister("FLAGS") & 0x4000).Should().Be(0);
        cpu.GetRegister("MSW").Should().Be(0x0009);
        (bus.Read(0x0335) & 0x0F).Should().Be(1);

        cpu.Step(); // INT 20h switches through an IDT task gate.
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("FLAGS").Should().Be(0x4002);
        cpu.Step(); // IRET returns through the backlink again.
        cpu.GetRegister("IP").Should().Be(0x0107);
        (bus.Read(0x0335) & 0x0F).Should().Be(1);

        cpu.Step(); // JMP through the TSS descriptor switches without setting NT.
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("AX").Should().Be(0xBEEF);
        (cpu.GetRegister("FLAGS") & 0x4000).Should().Be(0);
        (bus.Read(0x0335) & 0x0F).Should().Be(3);
    }

    [Fact]
    public void ProtectedModeTaskSwitch_WithShortTss_ShouldRaiseTsWithTaskSelector()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x0037);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x0107);
        bus.WriteWord(0x0212, 0x0500);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x80, access: 0x9A);
        WriteDescriptor(bus, 0x0328, limit: 0x002B, baseAddress: 0x600, access: 0x81);
        WriteDescriptor(bus, 0x0330, limit: 0x002A, baseAddress: 0x700, access: 0x81); // too short for a 286 TSS
        bus.WriteWord(0x0550, 0x0300); // #TS handler -> selector 8:0300
        bus.WriteWord(0x0552, 0x0008);
        bus.Write(0x0555, 0x86);
        bus.Write(0x0180, 0x9A); bus.WriteWord(0x0181, 0); bus.WriteWord(0x0183, 0x0030); // CALL short TSS
        bus.Write(0xF0100, 0xB8); bus.Write(0xF0101, 0x28); bus.Write(0xF0102, 0x00);
        bus.Write(0xF0103, 0x0F); bus.Write(0xF0104, 0x00); bus.Write(0xF0105, 0xD8); // MOV AX,28; LTR AX
        cpu.SetRegister("AX", 1);
        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("IP", 0x0100);
        cpu.Step(); // MOV AX,28
        cpu.Step(); // LTR
        cpu.SetRegister("CS", 0x0008);
        cpu.SetRegister("SS", 0x0010);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);

        cpu.Step(); // The failed task switch delivers #TS through the IDT.

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0300);
        cpu.GetRegister("SP").Should().Be(0x07F8);
        bus.ReadWord(0x08F8).Should().Be(0x0030);
        cpu.Shutdown.Should().BeFalse();
    }

    private static void WriteTssWord(TestBus bus, uint tssBase, int offset, ushort value) =>
        bus.WriteWord(tssBase + (uint)offset, value);

    [Fact]
    public void ProtectedModeFaultDuringFaultDelivery_ShouldDispatchDoubleFault()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,1; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x0047); // IDT includes vector 8, not #GP.
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x123000, access: 0x9E); // conforming code
        bus.WriteWord(0x0440, 0x0300); // #DF gate -> selector 8:0300
        bus.WriteWord(0x0442, 0x0008);
        bus.Write(0x0445, 0x86);
        bus.Write(0x0230, 0xF4); // HLT at CPL 3 raises #GP.
        bus.Write(0x123300, 0x90); // #DF handler NOP.
        cpu.SetRegister("AX", 1);
        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,1
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0013);
        cpu.SetRegister("IP", 0x0100);
        cpu.SetRegister("SP", 0x0800);

        cpu.Step(); // #GP cannot be delivered; #DF is delivered instead.

        cpu.Shutdown.Should().BeFalse();
        cpu.GetRegister("CS").Should().Be(0x000B);
        cpu.GetRegister("IP").Should().Be(0x0300);
        cpu.Halted.Should().BeFalse();
    }

    [Fact]
    public void EscWithTaskSwitchedButMonitorCoprocessorDisabled_ShouldNotRaiseNm()
    {
        var (cpu, _) = Create([0xB8, 0x08, 0x00, 0x0F, 0x01, 0xF0, 0xD8, 0xC0]);
        cpu.Step(); // MOV AX,TS
        cpu.Step(); // LMSW AX

        cpu.GetRegister("MSW").Should().Be(0x0008);
        cpu.Step(); // TS alone does not raise #NM when MP and EM are clear.

        cpu.GetRegister("IP").Should().Be(0xFFF8);
        cpu.Shutdown.Should().BeFalse();
    }

    [Fact]
    public void EscWithMonitorAndTaskSwitched_ShouldDispatchNmThenRunAfterClts()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x0B, 0x00, 0x0F, 0x01, 0xF0], // MOV AX,PE|MP|TS; LMSW AX
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x003F);
        bus.WriteWord(0x0212, 0x0500);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x80, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0x50000, access: 0x92);
        bus.WriteWord(0x0538, 0x0200); // #NM gate -> selector 8:0200
        bus.WriteWord(0x053A, 0x0008);
        bus.Write(0x053D, 0x86); // present, ring-0 interrupt gate
        bus.Write(0x0180, 0xD8); bus.Write(0x0181, 0xC0); // ESC
        bus.Write(0x0280, 0x0F); bus.Write(0x0281, 0x06); // CLTS
        bus.Write(0x0282, 0xCF); // IRET
        cpu.SetRegister("AX", 0x000B);
        cpu.Step(); // LGDT
        cpu.Step(); // LIDT
        cpu.Step(); // MOV AX,PE|MP
        cpu.Step(); // LMSW
        cpu.SetRegister("CS", 0x0008);
        cpu.SetRegister("SS", 0x0010);
        cpu.SetRegister("SP", 0x0800);
        cpu.SetRegister("IP", 0x0100);

        cpu.Step(); // #NM handler
        cpu.GetRegister("IP").Should().Be(0x0200);
        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("SP").Should().Be(0x07FA);
        cpu.Step(); // CLTS
        cpu.GetRegister("MSW").Should().Be(0x0003);
        cpu.Step(); // IRET
        cpu.GetRegister("IP").Should().Be(0x0100);
        cpu.GetRegister("SP").Should().Be(0x0800);
        cpu.Step(); // ESC now runs because TS is clear.
        cpu.GetRegister("IP").Should().Be(0x0102);
    }

    [Fact]
    public void StateReset_ShouldInitializeRealModeSegmentCachesAndCloneThem()
    {
        var state = new Cpu80286State();
        state.Reset();

        state.ProtectedModeEnabled.Should().BeFalse();
        state.CsCache.Should().Be(new Cpu80286SegmentCache(0xF000, 0x000F0000, 0xFFFF, 0x9B, true));
        state.DsCache.Should().Be(new Cpu80286SegmentCache(0, 0, 0xFFFF, 0x93, true));
        state.LdtrCache.Valid.Should().BeFalse();
        state.TrCache.Valid.Should().BeFalse();

        var clone = state.Clone();
        clone.CsCache.Should().Be(state.CsCache);
        clone.DsCache.Should().Be(state.DsCache);
        clone.LdtrCache.Should().Be(state.LdtrCache);
        clone.TrCache.Should().Be(state.TrCache);
    }

    [Fact]
    public void Reset_ShouldStartAt286ResetVectorAndExposeMswFlags()
    {
        var (cpu, _) = Create([]);

        cpu.Name.Should().Be("Intel 80286");
        cpu.ProgramCounter.Should().Be(0xFFFF0);
        cpu.GetRegister("CS").Should().Be(0xF000);
        cpu.GetRegister("IP").Should().Be(0xFFF0);
        cpu.GetRegister("FLAGS").Should().Be(0x0002);
        cpu.GetRegister("MSW").Should().Be(0);
        cpu.SetRegister("FLAGS", 0x7102);
        cpu.GetRegister("FLAGS").Should().Be(0x7102);
    }

    [Fact]
    public void PushAllAndPopAll_ShouldUseOriginalSpAndSkipSavedSp()
    {
        var (push, pushBus) = Create([0x60]);
        push.SetRegister("SS", 0x2000);
        push.SetRegister("SP", 0x0100);
        push.SetRegister("AX", 0x1111);
        push.SetRegister("CX", 0x2222);
        push.SetRegister("DX", 0x3333);
        push.SetRegister("BX", 0x4444);
        push.SetRegister("BP", 0x5555);
        push.SetRegister("SI", 0x6666);
        push.SetRegister("DI", 0x7777);

        push.Step();

        push.GetRegister("SP").Should().Be(0x00F0);
        pushBus.ReadWord(0x200F0).Should().Be(0x7777);
        pushBus.ReadWord(0x200F2).Should().Be(0x6666);
        pushBus.ReadWord(0x200F4).Should().Be(0x5555);
        pushBus.ReadWord(0x200F6).Should().Be(0x0100);
        pushBus.ReadWord(0x200FE).Should().Be(0x1111);

        pushBus.Write(0xFFFF0, 0x61);
        push.SetRegister("IP", 0xFFF0);
        push.Step();

        push.GetRegister("SP").Should().Be(0x0100);
        push.GetRegister("AX").Should().Be(0x1111);
        push.GetRegister("BX").Should().Be(0x4444);
        push.GetRegister("DI").Should().Be(0x7777);
    }

    [Fact]
    public void PushImmediateAndImulImmediate_ShouldSignExtendAndSetOverflow()
    {
        var (push, bus) = Create([0x6A, 0xFF]);
        push.SetRegister("SS", 0x2000);
        push.SetRegister("SP", 0x0100);
        push.Step();
        push.GetRegister("SP").Should().Be(0x00FE);
        bus.ReadWord(0x200FE).Should().Be(0xFFFF);

        var (imul, _) = Create([0x6B, 0xC3, 0xFE]); // IMUL AX,BX,-2
        imul.SetRegister("BX", 2);
        imul.Step();
        imul.GetRegister("AX").Should().Be(0xFFFC);
        imul.LastStepCycles.Should().Be(21);
        (imul.GetRegister("FLAGS") & 0x0801).Should().Be(0);

        var (imulMemory, imulMemoryBus) = Create([0x6B, 0x06, 0x00, 0x02, 0x02]); // IMUL AX,[0200],2
        imulMemoryBus.WriteWord(0x0200, 3);
        imulMemory.Step();
        imulMemory.GetRegister("AX").Should().Be(6);
        imulMemory.LastStepCycles.Should().Be(24);

        imul.SetRegister("IP", 0xFFF0);
        imul.SetRegister("BX", 0x8000);
        imul.Step();
        (imul.GetRegister("FLAGS") & 0x0801).Should().Be(0x0801);
    }

    [Fact]
    public void PushSp_ShouldPushTheOriginalStackPointer()
    {
        var (cpu, bus) = Create([0x54]);
        cpu.SetRegister("SS", 0x2000);
        cpu.SetRegister("SP", 0x0100);

        cpu.Step();

        cpu.GetRegister("SP").Should().Be(0x00FE);
        bus.ReadWord(0x200FE).Should().Be(0x0100);
    }

    [Fact]
    public void Popf_InRealMode_ShouldPreserveIoplAndNestedTaskFlags()
    {
        var (cpu, bus) = Create([0x9D]);
        cpu.SetRegister("SS", 0x2000);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0002);
        bus.WriteWord(0x20100, 0x7617);

        cpu.Step();

        cpu.GetRegister("FLAGS").Should().Be(0x0617);
        cpu.GetRegister("SP").Should().Be(0x0102);
    }

    [Fact]
    public void Iret_InRealMode_ShouldPreserveIoplAndNestedTaskFlags()
    {
        var (cpu, bus) = Create([0xCF]);
        cpu.SetRegister("SS", 0x2000);
        cpu.SetRegister("SP", 0x0100);
        cpu.SetRegister("FLAGS", 0x0002);
        bus.WriteWord(0x20100, 0x1234);
        bus.WriteWord(0x20102, 0x3000);
        bus.WriteWord(0x20104, 0x7002);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x1234);
        cpu.GetRegister("FLAGS").Should().Be(0x0002);
        cpu.GetRegister("SP").Should().Be(0x0106);
    }

    [Fact]
    public void Bound_ShouldContinueInRangeAndRaiseBrWithInstructionAddressOtherwise()
    {
        var (cpu, bus) = Create([0x62, 0x06, 0x00, 0x02]); // BOUND AX,[0200]
        bus.WriteWord(0x0200, 0xFFFE);
        bus.WriteWord(0x0202, 10);
        cpu.SetRegister("AX", 5);
        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0xFFF4);

        bus.WriteWord(0x0014, 0x2345);
        bus.WriteWord(0x0016, 0x3000);
        cpu.SetRegister("AX", 11);
        cpu.SetRegister("IP", 0xFFF0);
        cpu.Step();
        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x2345);
        bus.ReadWord(0xFFFA).Should().Be(0xFFF0);
    }

    [Fact]
    public void BoundAndLea_ShouldUseDocumentedMemoryOperandsAndClockCounts()
    {
        var (bound, boundBus) = Create([0x62, 0x06, 0x00, 0x02]); // BOUND AX,[0200]
        boundBus.WriteWord(0x0200, 0xFFFE);
        boundBus.WriteWord(0x0202, 10);
        bound.SetRegister("AX", 5);
        bound.Step();
        bound.LastStepCycles.Should().Be(13);

        var (lea, _) = Create([0x8D, 0x07]); // LEA AX,[BX]
        lea.SetRegister("BX", 0x2345);
        lea.Step();
        lea.GetRegister("AX").Should().Be(0x2345);
        lea.LastStepCycles.Should().Be(3);

        var (invalidLea, invalidBus) = Create([0x8D, 0xC0]); // LEA AX,AX is invalid
        invalidBus.WriteWord(0x0018, 0x3456);
        invalidBus.WriteWord(0x001A, 0x3000);
        invalidLea.Step();
        invalidLea.GetRegister("CS").Should().Be(0x3000);
        invalidLea.GetRegister("IP").Should().Be(0x3456);
    }

    [Fact]
    public void FarPointerLoadsAndTransfers_ShouldRespectSegmentLimit()
    {
        var (les, lesBus) = Create([0xC4, 0x07]); // LES AX,[BX]
        les.SetRegister("BX", 0x0200);
        lesBus.WriteWord(0x0200, 0x1234);
        lesBus.WriteWord(0x0202, 0x5678);
        les.Step();
        les.GetRegister("AX").Should().Be(0x1234);
        les.GetRegister("ES").Should().Be(0x5678);
        les.LastStepCycles.Should().Be(7);

        foreach (var program in new[]
        {
            new byte[] { 0xC4, 0x07 }, // LES AX,[BX]
            new byte[] { 0xC5, 0x07 }, // LDS AX,[BX]
            new byte[] { 0xFF, 0x1F }, // CALL FAR [BX]
            new byte[] { 0xFF, 0x2F }, // JMP FAR [BX]
        })
        {
            var (cpu, bus) = Create(program);
            cpu.SetRegister("BX", 0xFFFD);
            cpu.SetRegister("SS", 0x2000);
            cpu.SetRegister("SP", 0x0100);
            bus.WriteWord(0x0034, 0x3456);
            bus.WriteWord(0x0036, 0x3000);

            cpu.Step();

            cpu.GetRegister("CS").Should().Be(0x3000);
            cpu.GetRegister("IP").Should().Be(0x3456);
            cpu.GetRegister("SP").Should().Be(0x00FA);
            bus.ReadWord(0x200FA).Should().Be(0xFFF0);
        }
    }

    [Fact]
    public void ImmediateShift_ShouldMaskCountToFiveBits()
    {
        var (cpu, _) = Create([0xC1, 0xE0, 0x21]); // SHL AX,33
        cpu.SetRegister("AX", 1);

        cpu.Step();

        cpu.GetRegister("AX").Should().Be(2);
        cpu.LastStepCycles.Should().Be(6);

        var (memory, memoryBus) = Create([0xC1, 0x26, 0x00, 0x02, 0x01]); // SHL WORD PTR [0200],1
        memoryBus.WriteWord(0x0200, 1);
        memory.Step();
        memoryBus.ReadWord(0x0200).Should().Be(2);
        memory.LastStepCycles.Should().Be(9);
    }

    [Fact]
    public void Group2Extension6_ShouldAliasShlOn80286()
    {
        var (cpu, _) = Create([0xC0, 0xF6, 0x03]); // SHL DH,3 using the undocumented /6 encoding
        cpu.SetRegister("DX", 0x0100);

        cpu.Step();

        cpu.GetRegister("DX").Should().Be(0x0800);
    }

    [Fact]
    public void Salc_ShouldSetAlFromCarryFlag()
    {
        var (cpu, _) = Create([0xD6]);
        cpu.SetRegister("AX", 0x1272);
        cpu.SetRegister("FLAGS", 0x0003);

        cpu.Step();

        cpu.GetRegister("AX").Should().Be(0x12FF);
        (cpu.GetRegister("FLAGS") & 1).Should().Be(1);
    }

    [Fact]
    public void Group3Extension1_ShouldAliasTestOn80286()
    {
        var (cpu, bus) = Create([0xF6, 0x0E, 0x00, 0x02, 0x01]); // TEST BYTE [0200],1 using /1
        bus.Write(0x0200, 0x01);

        cpu.Step();

        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0);
        cpu.GetRegister("IP").Should().Be(0xFFF5);
    }

    [Fact]
    public void InsAndOuts_ShouldTransferBytesAndUpdateIndexRegisters()
    {
        var ports = new TestPorts { Input = 0x5A };
        var (ins, bus) = Create([0x6C], ports);
        ins.SetRegister("DX", 0x1234);
        ins.SetRegister("ES", 0x0100);
        ins.SetRegister("DI", 0x0020);
        ins.Step();
        bus.Read(0x1020).Should().Be(0x5A);
        ins.GetRegister("DI").Should().Be(0x21);

        var (outs, outBus) = Create([0x6E], ports);
        outBus.Write(0x2010, 0xA5);
        outs.SetRegister("DS", 0x0200);
        outs.SetRegister("SI", 0x0010);
        outs.SetRegister("DX", 0x5678);
        outs.Step();
        ports.Outputs.Should().Contain((0x5678, 0xA5));
        outs.GetRegister("SI").Should().Be(0x11);
    }

    [Fact]
    public void DescriptorInstructions_ShouldLoadAndStoreSixByteTableRegisters()
    {
        var (cpu, bus) = Create([0x0F, 0x01, 0x16, 0x00, 0x02, 0x0F, 0x01, 0x06, 0x10, 0x02]); // LGDT [0200], SGDT [0210]
        bus.WriteWord(0x0200, 0x1234);
        bus.WriteWord(0x0202, 0x3456);
        bus.WriteWord(0x0204, 0x0012);

        cpu.Step();
        cpu.GetRegister("IP").Should().Be(0xFFF5);
        cpu.LastStepCycles.Should().Be(11);
        cpu.Step();
        cpu.LastStepCycles.Should().Be(11);

        bus.ReadWord(0x0210).Should().Be(0x1234);
        bus.ReadWord(0x0212).Should().Be(0x3456);
        bus.ReadWord(0x0214).Should().Be(0x0012);
    }

    [Fact]
    public void SmswAndLmsw_ShouldReadAndUpdateMachineStatusWord()
    {
        var (cpu, _) = Create([0x0F, 0x01, 0xF0, 0x0F, 0x01, 0xE3]); // LMSW AX, SMSW BX
        cpu.SetRegister("AX", 7);
        cpu.Step();
        cpu.GetRegister("MSW").Should().Be(7);
        cpu.SetRegister("AX", 0);
        cpu.Step();
        cpu.GetRegister("BX").Should().Be(7);
        cpu.GetRegister("MSW").Should().Be(7);
    }

    [Fact]
    public void ProtectedModeDataSegment_ShouldTranslateThroughItsDescriptorCache()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, 0x0F, 0x01, 0xF0, 0xB8, 0x08, 0x00,
             0x8E, 0xD8, 0xC7, 0x06, 0x00, 0x00, 0x34, 0x12, 0xF4],
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.Write(0x0308, 0xFF);
        bus.Write(0x0309, 0xFF);
        bus.Write(0x030A, 0x00);
        bus.Write(0x030B, 0x30);
        bus.Write(0x030C, 0x12);
        bus.Write(0x030D, 0x92);
        cpu.SetRegister("AX", 1);

        cpu.Step(); // LGDT
        cpu.GetRegister("IP").Should().Be(0xFFF5);
        cpu.Step(); // LMSW
        cpu.GetRegister("MSW").Should().Be(1);
        cpu.Step(); // MOV AX,8
        cpu.GetRegister("AX").Should().Be(8);
        cpu.Step(); // MOV DS,AX
        cpu.GetRegister("DS").Should().Be(8);
        using var snapshot = System.Text.Json.JsonDocument.Parse(cpu.Capture().State);
        var protectedState = snapshot.RootElement.GetProperty("State");
        protectedState.GetProperty("ProtectedModeEnabled").GetBoolean().Should().BeTrue();
        protectedState.GetProperty("DsCache").GetProperty("Base").GetUInt32().Should().Be(0x123000);
        bus.Write(0x030A, 0x00);
        bus.Write(0x030B, 0x00);
        bus.Write(0x030C, 0x00); // Changing the GDT entry must not change the hidden DS cache.
        cpu.SetRegister("IP", 0x0100);
        bus.Write(0xF0100, 0xC7);
        bus.Write(0xF0101, 0x06);
        bus.Write(0xF0102, 0x00);
        bus.Write(0xF0103, 0x00);
        bus.Write(0xF0104, 0x34);
        bus.Write(0xF0105, 0x12);
        cpu.Step(); // MOV DS:[0],1234
        bus.Writes.Should().Contain(0x00123000u);
        bus.ReadWord(0x123000).Should().Be(0x1234);
        bus.ReadWord(0x00000).Should().Be(0);
        bus.Read(0x030D).Should().Be(0x93);
    }

    [Fact]
    public void ProtectedModeFarJump_ShouldLoadCodeDescriptorAndFetchAboveOneMegabyte()
    {
        var (cpu, bus) = Create(
            [0x0F, 0x01, 0x16, 0x00, 0x02, 0x0F, 0x01, 0xF0, 0xEA, 0x00, 0x00, 0x08, 0x00],
            memorySize: 0x1000000);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.Write(0x0308, 0xFF);
        bus.Write(0x0309, 0xFF);
        bus.Write(0x030A, 0x00);
        bus.Write(0x030B, 0x30);
        bus.Write(0x030C, 0x12);
        bus.Write(0x030D, 0x9A);
        bus.Write(0x123000, 0xF4);
        cpu.SetRegister("AX", 1);

        cpu.Step();
        cpu.Step();
        cpu.Step();
        cpu.GetRegister("CS").Should().Be(8);
        cpu.GetRegister("IP").Should().Be(0);
        cpu.Step();

        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeDataLimitViolation_ShouldWritePmOkFromGpHandler()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xB8, 0x10, 0x00, 0x8E, 0xD8, // MOV DS,AX
             0xB8, 0x18, 0x00, 0x8E, 0xC0, // MOV ES, video selector
             0xC7, 0x06, 0x00, 0x00, 0x50, 0x4D, // MOV DS:[0],"PM"
             0xA0, 0x00, 0x00, // MOV AL,[0] verifies data above 1 MiB
             0xA0, 0x02, 0x00, 0xF4]; // MOV AL,[2] violates DS limit
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x001F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x007F);
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        // Ring-0 16-bit code segment, selector 8, base 0x123000.
        bus.Write(0x0308, 0xFF);
        bus.Write(0x0309, 0xFF);
        bus.Write(0x030A, 0x00);
        bus.Write(0x030B, 0x30);
        bus.Write(0x030C, 0x12);
        bus.Write(0x030D, 0x9A);
        // Writable data segment, selector 0x10, base 1 MiB, limit one.
        WriteDescriptor(bus, 0x0310, limit: 1, baseAddress: 0x100000, access: 0x92);
        // Writable color text memory, selector 0x18.
        WriteDescriptor(bus, 0x0318, limit: 0xFFFF, baseAddress: 0x0B8000, access: 0x92);
        // #GP interrupt gate targeting selector 8, offset zero.
        bus.Write(0x0468, 0x00);
        bus.Write(0x0469, 0x00);
        bus.Write(0x046A, 0x08);
        bus.Write(0x046B, 0x00);
        bus.Write(0x046D, 0x86);
        byte[] handler =
        [0x26, 0xC7, 0x06, 0x00, 0x00, 0x50, 0x2F, // P
         0x26, 0xC7, 0x06, 0x02, 0x00, 0x4D, 0x2F, // M
         0x26, 0xC7, 0x06, 0x04, 0x00, 0x20, 0x2F, // space
         0x26, 0xC7, 0x06, 0x06, 0x00, 0x4F, 0x2F, // O
         0x26, 0xC7, 0x06, 0x08, 0x00, 0x4B, 0x2F, // K
         0xF4];
        for (var index = 0; index < handler.Length; index++) bus.Write(0x123000u + (uint)index, handler[index]);
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 17; index++) cpu.Step();
        cpu.Halted.Should().BeTrue();
        cpu.GetRegister("CS").Should().Be(8);
        cpu.GetRegister("IP").Should().Be(handler.Length);
        cpu.GetRegister("SP").Should().Be(0xFFF8);
        bus.ReadWord(0xFFF8).Should().Be(0);
        bus.ReadWord(0x100000).Should().Be(0x4D50);
        cpu.GetRegister("AL").Should().Be(0x50);
        bus.ReadWord(0x0B8000).Should().Be(0x2F50);
        bus.ReadWord(0x0B8002).Should().Be(0x2F4D);
        bus.ReadWord(0x0B8004).Should().Be(0x2F20);
        bus.ReadWord(0x0B8006).Should().Be(0x2F4F);
        bus.ReadWord(0x0B8008).Should().Be(0x2F4B);
    }

    [Theory]
    [InlineData(0xD8, 11, "DS")] // MOV DS,AX -> #NP
    [InlineData(0xD0, 12, "SS")] // MOV SS,AX -> #SS
    public void ProtectedModeLoadingNonPresentSegment_ShouldRaiseSelectorFault(byte modRm, byte vector, string register)
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xB8, 0x10, 0x00, 0x8E, modRm, 0xF4]; // load non-present data selector
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x007F);
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x123000, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0xFFFF, baseAddress: 0, access: 0x12); // absent writable data
        uint gateAddress = 0x0400u + (uint)vector * 8;
        bus.WriteWord(gateAddress, 0);
        bus.WriteWord(gateAddress + 2, 8);
        bus.Write(gateAddress + 5, 0x86);
        bus.Write(0x123000, 0xF4);
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 7; index++) cpu.Step();

        cpu.Halted.Should().BeTrue();
        cpu.GetRegister("CS").Should().Be(8);
        cpu.GetRegister("IP").Should().Be(1);
        cpu.GetRegister(register).Should().Be(0);
        cpu.GetRegister("SP").Should().Be(0xFFF8);
        bus.ReadWord(0xFFF8).Should().Be(0x10);
    }

    [Fact]
    public void ProtectedModeWriteThroughCodeSegment_ShouldFaultBeforeMemoryChanges()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xB8, 0x08, 0x00, 0x8E, 0xD8, // MOV DS, readable code selector
             0xB0, 0x42, 0xA2, 0x00, 0x00, 0xF4]; // MOV [0],AL must #GP
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x123000, access: 0x9A);
        bus.Write(0x123000, 0x55);
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 6; index++) cpu.Step();
        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x42);
        cpu.GetRegister("IP").Should().Be(0x0112);
        bus.Read(0x123000).Should().Be(0x55);
    }

    [Fact]
    public void Lar_ShouldAllowConformingCodeDescriptorsAtAnyPrivilege()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xB9, 0x0B, 0x00, 0x0F, 0x02, 0xC1, 0xF4]; // CX=selector 8/RPL3, LAR AX,CX
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.Write(0x0308, 0xFF);
        bus.Write(0x0309, 0xFF);
        bus.Write(0x030A, 0x00);
        bus.Write(0x030B, 0x00);
        bus.Write(0x030C, 0x00);
        bus.Write(0x030D, 0xFC); // present DPL-3 conforming code segment
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 6; index++) cpu.Step();

        cpu.GetRegister("AX").Should().Be(0xFC00);
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040);
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeLdtAndTaskRegisters_ShouldLoadStoreAndUseDescriptorCaches()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xB8, 0x08, 0x00, 0x0F, 0x00, 0xD0, // LLDT AX
             0x0F, 0x00, 0xC3, // SLDT BX
             0xB8, 0x10, 0x00, 0x0F, 0x00, 0xD8, // LTR AX
             0x0F, 0x00, 0xC9, // STR CX
             0xB8, 0x0C, 0x00, 0x8E, 0xD8, 0xF4]; // MOV DS, LDT selector
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0x000F, baseAddress: 0x000400, access: 0x82); // LDT
        WriteDescriptor(bus, 0x0310, limit: 0x0067, baseAddress: 0x000500, access: 0x81); // available TSS
        WriteDescriptor(bus, 0x0408, limit: 0xFFFF, baseAddress: 0x000600, access: 0x92); // LDT data
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 12; index++) cpu.Step();

        using var snapshot = System.Text.Json.JsonDocument.Parse(cpu.Capture().State);
        var state = snapshot.RootElement.GetProperty("State");
        state.GetProperty("LdtrSelector").GetUInt16().Should().Be(8);
        state.GetProperty("TrSelector").GetUInt16().Should().Be(0x10);
        state.GetProperty("TrCache").GetProperty("AccessRights").GetByte().Should().Be(0x83);
        cpu.GetRegister("BX").Should().Be(8);
        cpu.GetRegister("CX").Should().Be(0x10);
        cpu.GetRegister("DS").Should().Be(0x0C);
        state.GetProperty("DsCache").GetProperty("Base").GetUInt32().Should().Be(0x600);
        bus.Read(0x0315).Should().Be(0x83);
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeDescriptorInstructions_ShouldCheckAndLoadRightsAndLimits()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX
             0xBB, 0x08, 0x00, // BX=code selector
             0x0F, 0x02, 0xC3, // LAR AX,BX
             0x0F, 0x03, 0xCB, // LSL CX,BX
             0x0F, 0x00, 0xE3, // VERR BX
             0x0F, 0x00, 0xEB, // VERW BX
             0xBB, 0x10, 0x00, // BX=data selector
             0x0F, 0x00, 0xE3, // VERR BX
             0x0F, 0x00, 0xEB, // VERW BX
             0xF4];
        var (cpu, bus) = Create(program);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x0F0000, access: 0x9A);
        WriteDescriptor(bus, 0x0310, limit: 0x1234, baseAddress: 0x000500, access: 0x92);
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 6; index++) cpu.Step();
        cpu.GetRegister("AX").Should().Be(0x9A00);
        cpu.GetRegister("CX").Should().Be(0xFFFF);
        cpu.Step();
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040); // readable code
        cpu.Step();
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0); // code is not writable
        cpu.Step();
        cpu.Step();
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040); // readable data
        cpu.Step();
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040); // writable data
        cpu.Step();
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeFarCallAndReturn_ShouldRestoreCodeSelectorCache()
    {
        byte[] program = [0x0F, 0x01, 0x16, 0x00, 0x02, 0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0,
            0x9A, 0x20, 0x01, 0x08, 0x00, 0xF4]; // CALL 0008:0120; HLT after RETF
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.Write(0xF0120, 0xCB); // RETF
        bus.WriteWord(0x0200, 0xF007);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x0F0000, access: 0x9A);
        WriteDescriptor(bus, 0xF300, limit: 0xFFFF, baseAddress: 0x0F0000, access: 0x9A); // return selector F000
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 6; index++) cpu.Step();

        using var snapshot = System.Text.Json.JsonDocument.Parse(cpu.Capture().State);
        var state = snapshot.RootElement.GetProperty("State");
        cpu.GetRegister("CS").Should().Be(0xF000);
        cpu.GetRegister("IP").Should().Be(0x0111);
        cpu.GetRegister("SP").Should().Be(0);
        state.GetProperty("CsCache").GetProperty("Base").GetUInt32().Should().Be(0x0F0000);
        cpu.Halted.Should().BeTrue();
    }

    [Theory]
    [InlineData(3)]
    [InlineData(0x201D)]
    public void ProtectedModeEntry_ShouldStartAtRingZeroRegardlessOfRealModeCs(ushort realCs)
    {
        byte[] program = [0x0F, 0x01, 0x16, 0x00, 0x02, 0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0,
            0xEA, 0x00, 0x02, 0x08, 0x00]; // JMP 0008:0200
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("CS", realCs);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(((uint)realCs << 4) + 0x0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0x100000, access: 0x9A); // DPL-0 code
        bus.Write(0x100200, 0xF4); // HLT
        cpu.SetRegister("AX", 1);

        for (var index = 0; index < 3; index++) cpu.Step(); // LGDT, MOV, LMSW
        var entry = cpu.Capture();
        cpu.Step(); // First protected far jump.
        cpu.Restore(entry);
        cpu.Step();
        cpu.Step(); // HLT

        cpu.GetRegister("CS").Should().Be(0x0008);
        cpu.GetRegister("IP").Should().Be(0x0201);
        cpu.Halted.Should().BeTrue();
        cpu.Shutdown.Should().BeFalse();
    }

    [Fact]
    public void Arpl_InRealAddressMode_ShouldRaiseInvalidOpcode()
    {
        var (cpu, bus) = Create([0x63, 0xC8]); // ARPL AX,CX
        bus.WriteWord(0x0018, 0x1234);
        bus.WriteWord(0x001A, 0x3000);
        cpu.SetRegister("AX", 0);
        cpu.SetRegister("CX", 3);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x1234);
        cpu.GetRegister("AX").Should().Be(0);
    }

    [Fact]
    public void Arpl_InProtectedMode_ShouldRaiseDestinationRplAndSetZeroFlag()
    {
        var (cpu, _) = Create([0xB8, 0x01, 0x00, 0x0F, 0x01, 0xF0,
            0xB8, 0x00, 0x00, 0xB9, 0x03, 0x00, 0x63, 0xC8, 0xF4]); // ARPL AX,CX

        for (var index = 0; index < 6; index++) cpu.Step();

        cpu.GetRegister("AX").Should().Be(3);
        (cpu.GetRegister("FLAGS") & 0x0040).Should().Be(0x0040);
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void LoadAndStoreDescriptorTableRegisters_ShouldRoundTripSixBytePointers()
    {
        byte[] program =
            [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
             0x0F, 0x01, 0x1E, 0x06, 0x02, // LIDT [0206]
             0x0F, 0x01, 0x06, 0x10, 0x02, // SGDT [0210]
             0x0F, 0x01, 0x0E, 0x16, 0x02, // SIDT [0216]
             0xF4];
        var (cpu, bus) = Create(program);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0xF0100u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x0017);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0206, 0x007F);
        bus.WriteWord(0x0208, 0x0400);
        bus.WriteWord(0x020A, 0x0000);

        for (var index = 0; index < 5; index++) cpu.Step();

        bus.ReadWord(0x0210).Should().Be(0x0017);
        bus.ReadWord(0x0212).Should().Be(0x0300);
        bus.ReadWord(0x0214).Should().Be(0x0000);
        bus.ReadWord(0x0216).Should().Be(0x007F);
        bus.ReadWord(0x0218).Should().Be(0x0400);
        bus.ReadWord(0x021A).Should().Be(0x0000);
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void Clts_ShouldClearTaskSwitchedFlagInRealMode()
    {
        var (cpu, _) = Create([0x0F, 0x06]);
        cpu.SetRegister("MSW", 0x000A); // MP + TS

        cpu.Step();

        cpu.GetRegister("MSW").Should().Be(0x0002);
    }

    [Fact]
    public void Clts_AtNonzeroPrivilege_ShouldRaiseGeneralProtection()
    {
        byte[] program = [0x0F, 0x01, 0x16, 0x00, 0x02, // LGDT [0200]
            0x0F, 0x01, 0x1E, 0x10, 0x02, // LIDT [0210]
            0xB8, 0x09, 0x00, 0x0F, 0x01, 0xF0, // LMSW AX: PE + TS
            0x0F, 0x06, 0xF4]; // CLTS must fault at CPL 3
        var (cpu, bus) = Create(program, memorySize: 0x1000000);
        cpu.SetRegister("CS", 3);
        cpu.SetRegister("IP", 0x0100);
        for (var index = 0; index < program.Length; index++) bus.Write(0x0130u + (uint)index, program[index]);
        bus.WriteWord(0x0200, 0x000F);
        bus.WriteWord(0x0202, 0x0300);
        bus.WriteWord(0x0204, 0x0000);
        bus.WriteWord(0x0210, 0x007F);
        bus.WriteWord(0x0212, 0x0400);
        bus.WriteWord(0x0214, 0x0000);
        WriteDescriptor(bus, 0x0308, limit: 0xFFFF, baseAddress: 0, access: 0x9E); // conforming ring-0 code
        bus.WriteWord(0x0468, 0);
        bus.WriteWord(0x046A, 8);
        bus.Write(0x046D, 0x86);
        bus.Write(0, 0x90); // #GP handler: NOP, valid at CPL 3.

        for (var index = 0; index < 4; index++) cpu.Step(); // Enter protected mode at CPL 0.
        cpu.SetRegister("CS", 3); // Set CPL 3 for the isolated CLTS check.
        cpu.Step();
        cpu.Step();

        cpu.Halted.Should().BeFalse();
        cpu.GetRegister("CS").Should().Be(0x000B);
        cpu.GetRegister("IP").Should().Be(1);
        cpu.GetRegister("MSW").Should().Be(9); // fault leaves TS set
        bus.ReadWord(0xFFF8).Should().Be(0); // #GP(0)
    }

    private static void WriteDescriptor(TestBus bus, uint address, ushort limit, uint baseAddress, byte access)
    {
        bus.Write(address, (byte)limit);
        bus.Write(address + 1, (byte)(limit >> 8));
        bus.Write(address + 2, (byte)baseAddress);
        bus.Write(address + 3, (byte)(baseAddress >> 8));
        bus.Write(address + 4, (byte)(baseAddress >> 16));
        bus.Write(address + 5, access);
    }

    [Theory]
    [InlineData(0xD8, 0xC0, 0x0004)] // ESC with EM set
    [InlineData(0x9B, 0x00, 0x000A)] // WAIT with MP and TS set
    public void ProcessorExtensionNotAvailable_ShouldRaiseNm(int opcode, int modrm, int msw)
    {
        byte[] program = opcode == 0x9B ? [0x9B] : [(byte)opcode, (byte)modrm];
        var (cpu, bus) = Create(program);
        bus.WriteWord(0x001C, 0x1234);
        bus.WriteWord(0x001E, 0x2000);
        cpu.SetRegister("MSW", msw);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x2000);
        cpu.GetRegister("IP").Should().Be(0x1234);
    }

    [Fact]
    public void MemorySmswAndLmsw_ShouldUseDocumentedClockCounts()
    {
        var (smsw, smsBus) = Create([0x0F, 0x01, 0x26, 0x00, 0x02]); // SMSW [0200]
        smsBus.WriteWord(0x0200, 0);
        smsw.Step();
        smsw.LastStepCycles.Should().Be(3);

        var (lmsw, lmsBus) = Create([0x0F, 0x01, 0x36, 0x00, 0x02]); // LMSW [0200]
        lmsBus.WriteWord(0x0200, 1);
        lmsw.Step();
        lmsw.GetRegister("MSW").Should().Be(1);
        lmsw.LastStepCycles.Should().Be(6);
    }

    [Fact]
    public void UndefinedOpcode_ShouldRaiseUdAndRestartAtInstructionStart()
    {
        var (cpu, bus) = Create([0xF1]);
        bus.WriteWord(0x0018, 0x2345);
        bus.WriteWord(0x001A, 0x3000);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x2345);
        bus.ReadWord(0xFFFA).Should().Be(0xFFF0);
    }

    [Fact]
    public void DivideError_ShouldRaiseDeAndRestartAtInstructionStart()
    {
        var (cpu, bus) = Create([0xF7, 0xF3]); // DIV BX
        bus.WriteWord(0x0000, 0x2345);
        bus.WriteWord(0x0002, 0x3000);
        cpu.SetRegister("BX", 0);
        cpu.SetRegister("AX", 0x1234);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x2345);
        cpu.GetRegister("AX").Should().Be(0x1234);
        bus.ReadWord(0xFFFA).Should().Be(0xFFF0);
    }

    [Fact]
    public void RepPrefix_ShouldNotChangeMultiplyOrSignedDivideResults()
    {
        var (imul, _) = Create([0xF3, 0xF6, 0xEB]); // REP IMUL BL
        imul.SetRegister("AL", 3);
        imul.SetRegister("BL", 2);
        imul.Step();
        imul.GetRegister("AX").Should().Be(6);

        var (idiv, _) = Create([0xF3, 0xF6, 0xFB]); // REP IDIV BL
        idiv.SetRegister("AX", 0xFF80); // -128 / 1 = -128
        idiv.SetRegister("BL", 1);
        idiv.Step();
        idiv.GetRegister("AL").Should().Be(0x80);
        idiv.GetRegister("AH").Should().Be(0);
    }

    [Fact]
    public void Enter_ShouldUseDocumented286ClockCountsForNestingLevels()
    {
        var (level0, _) = Create([0xC8, 0x00, 0x00, 0x00]);
        level0.Step();
        level0.LastStepCycles.Should().Be(11);

        var (level1, _) = Create([0xC8, 0x00, 0x00, 0x01]);
        level1.Step();
        level1.LastStepCycles.Should().Be(15);

        var (level2, _) = Create([0xC8, 0x00, 0x00, 0x02]);
        level2.Step();
        level2.LastStepCycles.Should().Be(20);
    }

    [Fact]
    public void GroupThreeMultiplyAndDivide_ShouldUseDocumented286ClockCounts()
    {
        var (mulByte, _) = Create([0xF6, 0xE3]); // MUL BL
        mulByte.SetRegister("AL", 3);
        mulByte.SetRegister("BL", 2);
        mulByte.Step();
        mulByte.LastStepCycles.Should().Be(13);

        var (mulWordMemory, _) = Create([0xF7, 0x20]); // MUL WORD PTR [BX+SI]
        mulWordMemory.SetRegister("BX", 0x0200);
        mulWordMemory.SetRegister("AX", 3);
        mulWordMemory.Step();
        mulWordMemory.LastStepCycles.Should().Be(24);

        var (divByte, _) = Create([0xF6, 0xF3]); // DIV BL
        divByte.SetRegister("AX", 6);
        divByte.SetRegister("BL", 2);
        divByte.Step();
        divByte.LastStepCycles.Should().Be(14);

        var (idivWord, _) = Create([0xF7, 0xFB]); // IDIV BX
        idivWord.SetRegister("AX", 6);
        idivWord.SetRegister("BX", 2);
        idivWord.Step();
        idivWord.LastStepCycles.Should().Be(25);
    }

    [Fact]
    public void AluMoveAndTest_ShouldUseDocumentedRegisterAndMemoryClockCounts()
    {
        var (addRegister, _) = Create([0x01, 0xD8]); // ADD AX,BX
        addRegister.Step();
        addRegister.LastStepCycles.Should().Be(2);

        var (addMemory, addBus) = Create([0x01, 0x07]); // ADD [BX],AX
        addMemory.SetRegister("BX", 0x0200);
        addBus.WriteWord(0x0200, 2);
        addMemory.Step();
        addMemory.LastStepCycles.Should().Be(7);

        var (movStore, _) = Create([0x89, 0x07]); // MOV [BX],AX
        movStore.SetRegister("BX", 0x0200);
        movStore.Step();
        movStore.LastStepCycles.Should().Be(3);

        var (movLoad, _) = Create([0x8B, 0x07]); // MOV AX,[BX]
        movLoad.SetRegister("BX", 0x0200);
        movLoad.Step();
        movLoad.LastStepCycles.Should().Be(5);

        var (testMemory, _) = Create([0x85, 0x07]); // TEST [BX],AX
        testMemory.SetRegister("BX", 0x0200);
        testMemory.Step();
        testMemory.LastStepCycles.Should().Be(6);
    }

    [Fact]
    public void Xchg_ShouldUseDocumentedRegisterAndMemoryClockCounts()
    {
        var (register, _) = Create([0x87, 0xD8]); // XCHG AX,BX
        register.SetRegister("AX", 0x1234);
        register.SetRegister("BX", 0x5678);
        register.Step();
        register.GetRegister("AX").Should().Be(0x5678);
        register.GetRegister("BX").Should().Be(0x1234);
        register.LastStepCycles.Should().Be(3);

        var (memory, bus) = Create([0x87, 0x07]); // XCHG [BX],AX
        memory.SetRegister("BX", 0x0200);
        memory.SetRegister("AX", 0x1234);
        bus.WriteWord(0x0200, 0x5678);
        memory.Step();
        memory.GetRegister("AX").Should().Be(0x5678);
        bus.ReadWord(0x0200).Should().Be(0x1234);
        memory.LastStepCycles.Should().Be(5);
    }

    [Fact]
    public void ImmediateStackAndIoInstructions_ShouldUseDocumented286ClockCounts()
    {
        var (movImmediate, _) = Create([0xB8, 0x34, 0x12]); // MOV AX,1234
        movImmediate.Step();
        movImmediate.LastStepCycles.Should().Be(2);

        var (push, _) = Create([0x50]); // PUSH AX
        push.SetRegister("SS", 0x2000);
        push.SetRegister("SP", 0x0100);
        push.Step();
        push.LastStepCycles.Should().Be(3);

        var (pop, _) = Create([0x58]); // POP AX
        pop.SetRegister("SS", 0x2000);
        pop.SetRegister("SP", 0x0100);
        pop.Step();
        pop.LastStepCycles.Should().Be(5);

        var (input, _) = Create([0xEC]); // IN AL,DX
        input.Step();
        input.LastStepCycles.Should().Be(5);

        var (aam, _) = Create([0xD4, 0x0A]);
        aam.Step();
        aam.LastStepCycles.Should().Be(16);
    }

    [Fact]
    public void ImmediateAluGroup_ShouldUseDocumentedRegisterAndMemoryClockCounts()
    {
        var (register, _) = Create([0x83, 0xC0, 0x02]); // ADD AX,2
        register.SetRegister("AX", 3);
        register.Step();
        register.GetRegister("AX").Should().Be(5);
        register.LastStepCycles.Should().Be(3);

        var (memory, bus) = Create([0x83, 0x07, 0x01]); // ADD WORD PTR [BX],1
        memory.SetRegister("BX", 0x0200);
        bus.WriteWord(0x0200, 4);
        memory.Step();
        bus.ReadWord(0x0200).Should().Be(5);
        memory.LastStepCycles.Should().Be(7);
    }

    [Fact]
    public void InvalidSegmentMoveAndImmediateMoveEncodings_ShouldRaiseUd()
    {
        foreach (var program in new[]
        {
            new byte[] { 0x8E, 0xC8 }, // MOV CS,AX is invalid
            new byte[] { 0x8C, 0xE0 }, // MOV AX,Sreg /4 is invalid
            new byte[] { 0xC6, 0xC8, 0x12 }, // MOV AL,Ib /1 is invalid
            new byte[] { 0xC4, 0xC0 }, // LES AX,AX is invalid
            new byte[] { 0xC5, 0xC0 }, // LDS AX,AX is invalid
            new byte[] { 0x0F, 0x00, 0xC0 }, // SLDT is not recognized in real-address mode
        })
        {
            var (cpu, bus) = Create(program);
            bus.WriteWord(0x0018, 0x2345);
            bus.WriteWord(0x001A, 0x3000);

            cpu.Step();

            cpu.GetRegister("CS").Should().Be(0x3000);
            cpu.GetRegister("IP").Should().Be(0x2345);
            bus.ReadWord(0xFFFA).Should().Be(0xFFF0);
        }
    }

    [Fact]
    public void ControlTransferInstructions_ShouldUseDocumented286ClockCounts()
    {
        var (nearCall, _) = Create([0xE8, 0x00, 0x00]); // CALL near
        nearCall.SetRegister("SS", 0x2000);
        nearCall.SetRegister("SP", 0x0100);
        nearCall.Step();
        nearCall.LastStepCycles.Should().Be(7);

        var (farCall, _) = Create([0x9A, 0x00, 0x00, 0x00, 0x20]); // CALL far
        farCall.SetRegister("SS", 0x2000);
        farCall.SetRegister("SP", 0x0100);
        farCall.Step();
        farCall.LastStepCycles.Should().Be(13);

        var (nearJump, _) = Create([0xE9, 0x00, 0x00]); // JMP near
        nearJump.Step();
        nearJump.LastStepCycles.Should().Be(7);

        var (nearReturn, _) = Create([0xC3]); // RET near
        nearReturn.SetRegister("SS", 0x2000);
        nearReturn.SetRegister("SP", 0x0100);
        nearReturn.Step();
        nearReturn.LastStepCycles.Should().Be(11);
    }

    [Fact]
    public void ConditionalJumpsAndLoops_ShouldUseDocumented286ClockCounts()
    {
        static void AssertCycles(byte opcode, ushort cx, ushort flags, int expected)
        {
            var (cpu, _) = Create([opcode, 0x00]);
            cpu.SetRegister("CX", cx);
            cpu.SetRegister("FLAGS", flags);
            cpu.Step();
            cpu.LastStepCycles.Should().Be(expected, $"opcode {opcode:X2}, CX={cx}, FLAGS={flags:X4}");
        }

        AssertCycles(0x75, 1, 0x0002, 7); // JNZ taken
        AssertCycles(0x75, 1, 0x0042, 3); // JNZ not taken
        AssertCycles(0xE0, 2, 0x0002, 8); // LOOPNZ taken
        AssertCycles(0xE0, 2, 0x0042, 4); // LOOPNZ not taken
        AssertCycles(0xE1, 2, 0x0042, 8); // LOOPE taken
        AssertCycles(0xE1, 2, 0x0002, 4); // LOOPE not taken
        AssertCycles(0xE2, 2, 0x0002, 8); // LOOP taken
        AssertCycles(0xE2, 1, 0x0002, 4); // LOOP not taken
        AssertCycles(0xE3, 0, 0x0002, 8); // JCXZ taken
        AssertCycles(0xE3, 1, 0x0002, 4); // JCXZ not taken
    }

    [Fact]
    public void Group4AndGroup5Instructions_ShouldUseDocumentedClockCounts()
    {
        var (incRegister, _) = Create([0xFE, 0xC0]); // INC AL
        incRegister.Step();
        incRegister.LastStepCycles.Should().Be(2);

        var (incMemory, _) = Create([0xFE, 0x07]); // INC BYTE PTR [BX]
        incMemory.SetRegister("BX", 0x0200);
        incMemory.Step();
        incMemory.LastStepCycles.Should().Be(7);

        var (callIndirect, _) = Create([0xFF, 0xD0]); // CALL AX
        callIndirect.SetRegister("SS", 0x2000);
        callIndirect.SetRegister("SP", 0x0100);
        callIndirect.SetRegister("AX", 0x1234);
        callIndirect.Step();
        callIndirect.LastStepCycles.Should().Be(7);

        var (jumpIndirectMemory, jumpBus) = Create([0xFF, 0x27]); // JMP WORD PTR [BX]
        jumpIndirectMemory.SetRegister("BX", 0x0200);
        jumpIndirectMemory.SetRegister("DS", 0x0000);
        jumpBus.WriteWord(0x0200, 0x1234);
        jumpIndirectMemory.Step();
        jumpIndirectMemory.LastStepCycles.Should().Be(11);
    }

    [Fact]
    public void StringAndOutputInstructions_ShouldUseDocumented286ClockCounts()
    {
        var (repMovs, movsBus) = Create([0xF3, 0xA4]); // REP MOVSB, 2 elements: 5+4*2
        repMovs.SetRegister("DS", 0x1000);
        repMovs.SetRegister("ES", 0x2000);
        repMovs.SetRegister("SI", 0x0010);
        repMovs.SetRegister("DI", 0x0020);
        repMovs.SetRegister("CX", 2);
        movsBus.Write(0x10010, 0x34);
        movsBus.Write(0x10011, 0x56);
        repMovs.Step();
        repMovs.LastStepCycles.Should().Be(13);
        movsBus.Read(0x20020).Should().Be(0x34);
        movsBus.Read(0x20021).Should().Be(0x56);

        var (repStos, stosBus) = Create([0xF3, 0xAA]); // REP STOSB, 2 elements: 4+3*2
        repStos.SetRegister("ES", 0x2000);
        repStos.SetRegister("DI", 0x0020);
        repStos.SetRegister("CX", 2);
        repStos.SetRegister("AL", 0xA5);
        repStos.Step();
        repStos.LastStepCycles.Should().Be(10);
        stosBus.Read(0x20020).Should().Be(0xA5);
        stosBus.Read(0x20021).Should().Be(0xA5);

        var (repCmps, cmpsBus) = Create([0xF3, 0xA6]); // REPE CMPSB, 2 equal elements: 5+9*2
        repCmps.SetRegister("DS", 0x1000);
        repCmps.SetRegister("ES", 0x2000);
        repCmps.SetRegister("SI", 0x0010);
        repCmps.SetRegister("DI", 0x0020);
        repCmps.SetRegister("CX", 2);
        cmpsBus.Write(0x10010, 0x55);
        cmpsBus.Write(0x10011, 0x66);
        cmpsBus.Write(0x20020, 0x55);
        cmpsBus.Write(0x20021, 0x66);
        repCmps.Step();
        repCmps.LastStepCycles.Should().Be(23);

        var (repScas, scasBus) = Create([0xF3, 0xAE]); // REPE SCASB, 2 equal elements: 5+8*2
        repScas.SetRegister("ES", 0x2000);
        repScas.SetRegister("DI", 0x0020);
        repScas.SetRegister("CX", 2);
        repScas.SetRegister("AL", 0x77);
        scasBus.Write(0x20020, 0x77);
        scasBus.Write(0x20021, 0x77);
        repScas.Step();
        repScas.LastStepCycles.Should().Be(21);

        var (repOuts, outsBus, ports) = CreateWithPorts([0xF3, 0x6E]); // REP OUTSB, 2 elements: 5+4*2
        repOuts.SetRegister("DS", 0x1000);
        repOuts.SetRegister("SI", 0x0010);
        repOuts.SetRegister("DX", 0x1234);
        repOuts.SetRegister("CX", 2);
        outsBus.Write(0x10010, 0x37);
        outsBus.Write(0x10011, 0x49);
        repOuts.Step();
        repOuts.LastStepCycles.Should().Be(13);
        ports.Outputs.Should().Contain((0x1234, (byte)0x37));
        ports.Outputs.Should().Contain((0x1234, (byte)0x49));

        var (output, _, outputPorts) = CreateWithPorts([0xE6, 0x20]); // OUT 20h,AL
        output.SetRegister("AL", 0x42);
        output.Step();
        output.LastStepCycles.Should().Be(3);
        outputPorts.Outputs.Should().Contain((0x0020, (byte)0x42));

        var (inputString, inputBus) = Create([0x6C]); // INS BYTE PTR ES:[DI],DX
        inputString.SetRegister("ES", 0x2000);
        inputString.SetRegister("DI", 0x0020);
        inputString.Step();
        inputString.LastStepCycles.Should().Be(5);
        inputBus.Read(0x20020).Should().Be(0xFF);
    }

    [Fact]
    public void WordAccessPastSegmentLimit_ShouldRaiseGpWithoutCompletingInstruction()
    {
        var (cpu, bus) = Create([0xA1, 0xFF, 0xFF]); // MOV AX,[FFFF]
        bus.WriteWord(0x0034, 0x3456);
        bus.WriteWord(0x0036, 0x3000);
        cpu.SetRegister("AX", 0x7777);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x3000);
        cpu.GetRegister("IP").Should().Be(0x3456);
        cpu.GetRegister("AX").Should().Be(0x7777);
        bus.ReadWord(0xFFFA).Should().Be(0xFFF0);
    }

    [Fact]
    public void RealModeLinearAddress_ShouldRetainA20ForMotherboard()
    {
        var (cpu, bus) = Create([0xA0, 0x10, 0x0F]);
        cpu.SetRegister("DS", 0xFFFF);
        bus.Write(0x100F00, 0x42);
        bus.Write(0x00F00, 0x24);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x42);
        cpu.SetRegister("CS", 0xFFFF);
        cpu.SetRegister("IP", 0xFFFF);
        cpu.ProgramCounter.Should().Be(0x10FFEF);
    }

    [Fact]
    public void Step_ShouldAllocateNothingAfterWarmup()
    {
        var (cpu, _) = Create([0xEB, 0xFE]);
        for (var index = 0; index < 16; index++) cpu.Step();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 256; index++) cpu.Step();
        GC.GetAllocatedBytesForCurrentThread().Should().Be(before);
    }

    private static (Cpu80286 Cpu, TestBus Bus) Create(byte[] program, TestPorts? ports = null, int memorySize = 0x110000)
    {
        var bus = new TestBus(memorySize);
        for (var index = 0; index < program.Length; index++) bus.Write(0xFFFF0u + (uint)index, program[index]);
        return (new Cpu80286(bus, ports ?? new TestPorts()), bus);
    }

    private static (Cpu80286 Cpu, TestBus Bus, TestPorts Ports) CreateWithPorts(byte[] program)
    {
        var bus = new TestBus();
        var ports = new TestPorts();
        for (var index = 0; index < program.Length; index++) bus.Write(0xFFFF0u + (uint)index, program[index]);
        return (new Cpu80286(bus, ports), bus, ports);
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory;
        public List<uint> Writes { get; } = [];
        public TestBus(int size = 0x110000) => _memory = new byte[size];
        public byte Read(uint address) => address < _memory.Length ? _memory[address] : (byte)0xFF;
        public void Write(uint address, byte value) { Writes.Add(address); if (address < _memory.Length) _memory[address] = value; }
        public ushort ReadWord(uint address) => (ushort)(Read(address) | (Read(address + 1) << 8));
        public void WriteWord(uint address, ushort value) { Write(address, (byte)value); Write(address + 1, (byte)(value >> 8)); }
    }

    private sealed class TestPorts : IPortBus
    {
        public byte Input { get; init; } = 0xFF;
        public List<(ushort Port, byte Value)> Outputs { get; } = [];
        public byte In(ushort port) => Input;
        public void Out(ushort port, byte value) => Outputs.Add((port, value));
    }
}
