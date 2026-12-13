using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaMmuTests
{
    [Fact]
    public void SupervisorSegmentTranslatesUsingSorAndSeventeenBitOffset()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        mmu.SetSegment(0, 0, 0x20, 0x0700);
        LisaTranslation t = mmu.Translate(0x0000_4000, M68kFunctionCode.SupervisorData, write: false);
        Assert.True(t.Valid);
        Assert.Equal(0x0000_8000u, t.PhysicalAddress);
    }

    [Fact]
    public void ReadOnlyAndStackLimitsUseDistinctDirections()
    {
        LisaMmu mmu = new();
        mmu.SetSegment(0, 0, 0, 0x0500);
        Assert.True(mmu.Translate(0x4000, M68kFunctionCode.SupervisorData, false).Valid);
        Assert.True(mmu.Translate(0x4000, M68kFunctionCode.SupervisorData, true).BusError);
        mmu.SetSegment(0, 0, 0, 0x0680);
        Assert.True(mmu.Translate(0x14000, M68kFunctionCode.SupervisorData, true).Valid);
        Assert.True(mmu.Translate(0x4DFF, M68kFunctionCode.SupervisorData, true).BusError);
    }

    /// <summary>
    /// SEG1 and SEG2 are the two bits of one context number and both user function codes use it: the boot ROM walks
    /// 0 → 1 → 3 → 2 → 0 with $FCE00A, $FCE00E, $FCE008 and $FCE00C while it keeps the context it expects in D6
    /// (<c>MOVEQ #3,D6</c> after SEG2 is set from context 1, then <c>MOVEQ #2,D6</c> after SEG1 is cleared).
    /// </summary>
    [Fact]
    public void SegmentFlipFlopsFormOneTwoBitContextForBothUserFunctionCodes()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        for (int context = 0; context < 4; context++)
            mmu.SetSegment(context, 5, (ushort)(0x10 * (context + 1)), 0x0700);
        const uint address = 0x000A_0000; // segment 5, offset 0: the physical address is the context's SOR base

        static void Select(LisaMmu mmu, int context)
        {
            mmu.SetSegment1Context((byte)(context & 1));
            mmu.SetSegment2Context((byte)(context >> 1));
        }

        for (int context = 0; context < 4; context++)
        {
            Select(mmu, context);
            Assert.Equal(context, mmu.Context);
            Assert.Equal((uint)(0x10 * (context + 1)) << 9, mmu.Translate(address, M68kFunctionCode.UserProgram, false).PhysicalAddress);
            Assert.Equal((uint)(0x10 * (context + 1)) << 9, mmu.Translate(address, M68kFunctionCode.UserData, false).PhysicalAddress);
        }
    }

    [Fact]
    public void SupervisorAccessesAlwaysUseContextZeroAndSetupModeOverridesTheLatch()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        for (int context = 0; context < 4; context++)
            mmu.SetSegment(context, 7, (ushort)(0x10 * (context + 1)), 0x0700);
        mmu.SetSegment1Context(1); mmu.SetSegment2Context(1);
        const uint address = 0x000E_0000; // segment 7, offset 0

        Assert.Equal(0x2000u, mmu.Translate(address, M68kFunctionCode.SupervisorData, false).PhysicalAddress);
        Assert.Equal(0x2000u, mmu.Translate(address, M68kFunctionCode.SupervisorProgram, false).PhysicalAddress);
        Assert.Equal(0x8000u, mmu.Translate(address, M68kFunctionCode.UserData, false).PhysicalAddress);

        mmu.SetSetup(true);
        Assert.Equal(0x2000u, mmu.Translate(address, M68kFunctionCode.UserData, false).PhysicalAddress);
        Assert.Equal(0x2000u, mmu.Translate(address, M68kFunctionCode.UserProgram, false).PhysicalAddress);
    }

    [Fact]
    public void EachContextKeepsItsOwnSorSlrTypesAndLimits()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        mmu.SetSegment(0, 3, 0x100, 0x0700); // read/write, whole segment
        mmu.SetSegment(1, 3, 0x100, 0x0500); // read-only
        mmu.SetSegment(2, 3, 0x100, 0x0680); // read/write stack, offsets from $FE00 upwards
        mmu.SetSegment(3, 3, 0x100, 0x0480); // read-only stack, offsets from $FE00 upwards
        const uint inside = 0x0006_4000;     // segment 3, offset $4000
        const uint top = 0x0006_FFF0;        // segment 3, offset $FFF0
        static void Select(LisaMmu mmu, int context)
        {
            mmu.SetSegment1Context((byte)(context & 1));
            mmu.SetSegment2Context((byte)(context >> 1));
        }

        Select(mmu, 0);
        Assert.True(mmu.Translate(inside, M68kFunctionCode.UserData, true).Valid);
        Select(mmu, 1);
        Assert.True(mmu.Translate(inside, M68kFunctionCode.UserData, false).Valid);
        Assert.True(mmu.Translate(inside, M68kFunctionCode.UserData, true).BusError);
        Select(mmu, 2);
        Assert.True(mmu.Translate(inside, M68kFunctionCode.UserData, true).BusError); // below the stack limit
        Assert.True(mmu.Translate(top, M68kFunctionCode.UserData, true).Valid);
        Select(mmu, 3);
        Assert.True(mmu.Translate(top, M68kFunctionCode.UserData, false).Valid);
        Assert.True(mmu.Translate(top, M68kFunctionCode.UserData, true).BusError); // read-only stack
        Assert.True(mmu.Translate(inside, M68kFunctionCode.UserData, false).BusError);
    }

    /// <summary>
    /// A type-15 segment is translated like every other one - SOR selects the 512-byte base, the 17-bit offset is added
    /// to it and the limit is checked - and only then routed to the special space; MAME's `lisa_mmu_device::mmu::read`
    /// does the same for its non-SETUP contexts. The ROM programmes its own special descriptor with SOR 0.
    /// </summary>
    [Fact]
    public void SpecialSegmentsApplyTheirSorBaseAndLimit()
    {
        LisaMmu mmu = new();
        mmu.SetSetup(false);
        mmu.SetSegment(0, 9, 0x080, 0x0F80);
        LisaTranslation hit = mmu.Translate(0x0012_0100, M68kFunctionCode.SupervisorProgram, false);
        Assert.True(hit.Valid);
        Assert.Equal(LisaSpace.Special, hit.Space);
        Assert.Equal((0x080u << 9) + 0x100, hit.PhysicalAddress);
        Assert.True(mmu.Translate(0x0013_0000, M68kFunctionCode.SupervisorProgram, false).BusError); // past the limit
    }

    [Fact]
    public void ContextFlipFlopsHoldOneBitEach()
    {
        LisaMmu mmu = new();
        mmu.SetSegment1Context(7);
        mmu.SetSegment2Context(0xFD);
        Assert.Equal(1, mmu.Segment1Context);
        Assert.Equal(1, mmu.Segment2Context);
        Assert.Equal(3, mmu.Context);
    }

    [Fact]
    public void SpecialSpaceRomAliasesAndSegmentRegistersWork()
    {
        byte[] rom = new byte[0x4000]; rom[0x123] = 0xA5;
        AppleLisaBus bus = new(rom, 512 * 1024);
        Assert.Equal(0xA5, bus.ReadByte(0x0004_0123, M68kFunctionCode.SupervisorData));
        bus.WriteWordBigEndian(0x0004_8000, 0x0700, M68kFunctionCode.SupervisorData);
        bus.WriteWordBigEndian(0x0004_8008, 0x0040, M68kFunctionCode.SupervisorData);
        Assert.Equal(new LisaSegment(0x0040, 0x0700), bus.Mmu.GetSegment(0, 2));
    }

    /// <summary>
    /// A descriptor access is addressed by the segment number in bits 23-17 plus the SEG1/SEG2 latch, not by the
    /// function code of the access: the hardware forces supervisor accesses into context 0 "unless a read/write access
    /// to the MMU registers is being performed" (Hardware Manual Sep 1982, 4.4), which is how the ROM programmes
    /// contexts 1-3 from supervisor code.
    /// </summary>
    [Fact]
    public void DescriptorRegistersFollowTheContextLatchNotTheFunctionCode()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        Assert.True(bus.Mmu.Setup);
        Assert.Equal(0, bus.ReadByte(0x00FC_E00A, M68kFunctionCode.SupervisorData)); // set SEG1
        Assert.Equal(0, bus.ReadByte(0x00FC_E00E, M68kFunctionCode.SupervisorData)); // set SEG2 -> context 3
        Assert.Equal(3, bus.Mmu.Context);

        bus.WriteWordBigEndian(0x0004_8000, 0x0700, M68kFunctionCode.SupervisorData); // SLR of segment 2
        bus.WriteWordBigEndian(0x0004_8008, 0x0080, M68kFunctionCode.SupervisorData); // SOR of segment 2

        Assert.Equal(new LisaSegment(0x0080, 0x0700), bus.Mmu.GetSegment(3, 2));
        Assert.Equal(new LisaSegment(0x0000, 0x0000), bus.Mmu.GetSegment(0, 2));
        // Both directions address the register file by the latch, so both see context 3 here.
        Assert.Equal(0x0700, bus.ReadWordBigEndian(0x0004_8000, M68kFunctionCode.SupervisorData));
        Assert.Equal(0x0700, bus.ReadWordBigEndian(0x0004_8000, M68kFunctionCode.UserData));
        Assert.False(bus.ConsumeBusError());
    }

    [Fact]
    public void BadLogicalReadStacksGroupZeroFaultAddressDirectionAndFunctionCode()
    {
        byte[] rom = new byte[0x4000];
        rom[0] = 0x00; rom[1] = 0x1F; rom[2] = 0x00; rom[3] = 0x00; // initial SSP $1F0000
        rom[4] = 0x00; rom[5] = 0x00; rom[6] = 0x00; rom[7] = 0x10; // reset PC $10
        rom[8] = 0x00; rom[9] = 0x00; rom[10] = 0x00; rom[11] = 0x20; // bus-error vector
        rom[0x10] = 0x10; rom[0x11] = 0x39; rom[0x12] = 0; rom[0x13] = 0; rom[0x14] = 0x40; rom[0x15] = 0;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], rom);
        machine.Bus.Mmu.SetSegment(0, 15, 0, 0x0680); // descending supervisor stack in physical RAM
        machine.Machine.Reset();

        _ = machine.Machine.RunInstruction();

        int frame = 0xFFF2;
        Assert.Equal((byte)0x10, machine.Bus.Ram[frame]);
        Assert.Equal((byte)0x35, machine.Bus.Ram[frame + 1]); // read cycle, supervisor data FC
        Assert.Equal((byte)0x27, machine.Bus.Ram[frame + 8]); // reset SR = $2700
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 9]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 2]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 3]);
        Assert.Equal((byte)0x40, machine.Bus.Ram[frame + 4]);
        Assert.Equal((byte)0, machine.Bus.Ram[frame + 5]);
        Assert.Equal(0x20u, machine.Machine.Cpu.ProgramCounter);
    }

    /// <summary>
    /// The frame the Lisa OS needs for stack growth: a user-mode push that crosses below a down-growing stack limit
    /// raises a bus error, the handler runs on the supervisor stack (A7 is the frame, not the user page that faulted)
    /// and the frame carries the user address, the write direction, the user data function code, the faulting opcode,
    /// the interrupted user SR and a return PC. Growing the segment makes the very same access translate again.
    /// </summary>
    [Fact]
    public void UserStackGrowthBusErrorLeavesASupervisorFrameAndGrowsAfterwards()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        Cpu68000 cpu = new(bus);
        bus.Mmu.SetSegment(0, 0, 0x0000, 0x0700); // code and vectors in physical RAM
        bus.Mmu.SetSegment(0, 1, 0x0100, 0x06F0); // down-growing stack in $020000-$03FFFF, offsets from $1E00
        bus.Mmu.SetSetup(false);

        ushort[] code =
        [
            0x207C, 0x0002, 0x1E06, // $0800 MOVE.L #$021E06,A0
            0x4E60,                 // $0806 MOVE.L A0,USP
            0x46FC, 0x0000,         // $0808 MOVE #$0000,SR -> user mode, A7 = $021E06
            0x2F3C, 0x1111, 0x1111, // $080C MOVE.L #$11111111,-(A7) -> offset $1E02, valid
            0x2F3C, 0x2222, 0x2222, // $0812 MOVE.L #$22222222,-(A7) -> offset $1DFE, below the limit
            0x4E71,                 // $0818 NOP
        ];
        for (int i = 0; i < code.Length; i++) WriteWord(bus, 0x0800 + i * 2, code[i]);
        WriteWord(bus, 0x0008, 0x0000); WriteWord(bus, 0x000A, 0x1000); // bus-error vector -> $001000

        cpu.SetRegister("SR", 0x2700);
        cpu.SetRegister("SP", 0x0001_0000);
        cpu.SetRegister("PC", 0x0800);

        for (int step = 0; step < 4; step++) _ = cpu.Step();
        Assert.Equal(0x0812u, cpu.ProgramCounter);
        Assert.Equal(0x021E02L, cpu.GetRegister("USP")); // the first push moved the user stack by four bytes
        Assert.Equal(0x1111_1111u, ReadLong(bus, 0x0002_1E02));

        _ = cpu.Step(); // the second push crosses the limit

        Assert.Equal(0x1000u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR"));    // the handler runs in supervisor mode
        Assert.Equal(0x00FFF2L, cpu.GetRegister("SSP"));
        Assert.Equal(0x00FFF2L, cpu.GetRegister("SP"));  // A7 is the frame, not the user page that faulted
        Assert.Equal(0x021DFEL, cpu.GetRegister("USP")); // the hardware has already decremented the user stack
        Assert.False(cpu.Halted || cpu.Shutdown);

        Assert.Equal(0x2F21, ReadWord(bus, 0x00FFF2));       // opcode $2F3C, write cycle, user data FC
        Assert.Equal(0x0002_1DFEu, ReadLong(bus, 0x00FFF4)); // the user address that faulted
        Assert.Equal(0x2F3C, ReadWord(bus, 0x00FFF8));       // the faulting instruction
        Assert.Equal(0x0000, ReadWord(bus, 0x00FFFA));       // the user SR it interrupted
        Assert.Equal(0x0000_081Au, ReadLong(bus, 0x00FFFC)); // the 68000's "inside the instruction" PC

        // What the handler does next: raise the limit so the same address translates, which is stack growth.
        Assert.True(bus.Mmu.Translate(0x0002_1DFE, M68kFunctionCode.UserData, write: true).BusError);
        bus.Mmu.SetSegment(0, 1, 0x0100, 0x06F4);
        LisaTranslation grown = bus.Mmu.Translate(0x0002_1DFE, M68kFunctionCode.UserData, write: true);
        Assert.True(grown.Valid);
        Assert.Equal(0x0002_1DFEu, grown.PhysicalAddress);
    }

    private static void WriteWord(AppleLisaBus bus, int address, ushort value) =>
        bus.WriteWordBigEndian((uint)address, value, M68kFunctionCode.SupervisorData);

    private static ushort ReadWord(AppleLisaBus bus, uint address) =>
        (ushort)((bus.Ram[address] << 8) | bus.Ram[address + 1]);

    private static uint ReadLong(AppleLisaBus bus, uint address) =>
        (uint)(bus.Ram[address] << 24 | bus.Ram[address + 1] << 16 | bus.Ram[address + 2] << 8 | bus.Ram[address + 3]);
}
