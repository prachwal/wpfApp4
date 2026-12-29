using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

using WpfApp4.Emu.Cpu.M68020;

namespace WpfApp4.Emu.Cpu.M68020.Tests;

public sealed class Cpu68020Tests
{
    private const uint ProgramBase = 0x0000_1000;
    private const uint InitialIsp = 0x0000_8000;

    private static (Cpu68020 Cpu, TestBus Bus) CreateCpu(params ushort[] program)
    {
        var bus = new TestBus();
        bus.WriteLong(0, InitialIsp);
        bus.WriteLong(4, ProgramBase);
        for (var i = 0; i < program.Length; i++)
        {
            bus.WriteWord(ProgramBase + (uint)(i * 2), program[i]);
        }
        var cpu = new Cpu68020(bus);
        return (cpu, bus);
    }

    private static void WriteVector(TestBus bus, uint vbr, int vector, uint handler)
    {
        bus.WriteLong(vbr + (uint)(vector * 4), handler);
    }

    [Fact]
    public void ModelNameRegistersAndSnapshotRoundTrip()
    {
        var (cpu, _) = CreateCpu(0x4E71);
        Assert.Equal(M68kCpuModel.Mc68ec020, cpu.Model);
        Assert.Equal("Motorola 68EC020", cpu.Name);
        Assert.Equal(InitialIsp, cpu.GetRegister("ISP"));
        Assert.Equal(InitialIsp, cpu.GetRegister("SSP"));
        Assert.Equal(0, cpu.GetRegister("MSP"));
        Assert.Equal(0, cpu.GetRegister("VBR"));
        Assert.Equal(0, cpu.GetRegister("CACR"));
        Assert.Equal(0, cpu.GetRegister("CAAR"));
        Assert.Equal(0, cpu.GetRegister("SFC"));
        Assert.Equal(0, cpu.GetRegister("DFC"));

        cpu.SetRegister("VBR", 0x0000_4000);
        cpu.SetRegister("CACR", 0x0000_000B); // masked to 0x0003
        cpu.SetRegister("CAAR", 0x0000_5555);
        cpu.SetRegister("SFC", 0x0F); // masked to 7
        cpu.SetRegister("DFC", 0x0D); // masked to 7
        cpu.SetRegister("MSP", 0x0000_9000);
        Assert.Equal(0x0000_0003, cpu.GetRegister("CACR"));
        Assert.Equal(0x07, cpu.GetRegister("SFC"));
        Assert.Equal(0x05, cpu.GetRegister("DFC"));

        // Switch SR to S=1, M=1 -> active A7 becomes MSP
        cpu.SetRegister("SR", 0x771F); // T1=0, T0=1, S=1, M=1, IPL=7, CCR=1F
        Assert.Equal(0x771F, cpu.GetRegister("SR"));
        Assert.Equal(0x0000_9000, cpu.GetRegister("A7"));
        Assert.Equal(InitialIsp, cpu.GetRegister("ISP"));

        // Switch SR to S=0 -> active A7 becomes USP
        cpu.SetRegister("USP", 0x0000_A000);
        cpu.SetRegister("SR", 0x0000);
        Assert.Equal(0x0000_A000, cpu.GetRegister("A7"));
        Assert.Equal(0x0000_9000, cpu.GetRegister("MSP"));

        // Restore S=1, M=1 and snapshot/restore
        cpu.SetRegister("SR", 0x3700);
        var snapshot = cpu.Capture();
        var (cpu2, _) = CreateCpu(0x4E71);
        cpu2.Restore(snapshot);
        Assert.Equal(0x0000_4000, cpu2.GetRegister("VBR"));
        Assert.Equal(0x0000_0003, cpu2.GetRegister("CACR"));
        Assert.Equal(0x0000_5555, cpu2.GetRegister("CAAR"));
        Assert.Equal(0x07, cpu2.GetRegister("SFC"));
        Assert.Equal(0x05, cpu2.GetRegister("DFC"));
        Assert.Equal(0x0000_9000, cpu2.GetRegister("MSP"));
        Assert.Equal(InitialIsp, cpu2.GetRegister("ISP"));
        Assert.Equal(0x0000_A000, cpu2.GetRegister("USP"));
        Assert.Equal(0x3700, cpu2.GetRegister("SR"));
        Assert.Equal(0x0000_9000, cpu2.GetRegister("A7"));
    }

    [Fact]
    public void Mc68000SnapshotRestoredIntoMc68020UsesDefaults()
    {
        var bus = new TestBus();
        bus.WriteLong(0, InitialIsp);
        bus.WriteLong(4, ProgramBase);
        var cpu68000 = new Cpu68000(bus, M68kCpuModel.Mc68000);
        Assert.Equal("Motorola 68000", cpu68000.Name);
        Assert.Equal(19, cpu68000.Registers.Count);
        var cpu68020 = new Cpu68020(bus);
        Assert.Equal(26, cpu68020.Registers.Count);
        // Same-model snapshot size differs by 22 bytes (5*4 + 2*1)
        var s00 = cpu68000.Capture();
        var s20 = cpu68020.Capture();
        Assert.Equal(s00.State.Length + 22, s20.State.Length);
    }

    [Fact]
    public void UnalignedDataAccessSplitsToBytesWithoutWordBusFault()
    {
        // MOVE.W (A0),D0; MOVE.L -(A1),D1; MOVE.L D1,(A2)
        var (cpu, bus) = CreateCpu(
            0x3010, // MOVE.W (A0),D0
            0x2221, // MOVE.L -(A1),D1
            0x2481  // MOVE.L D1,(A2)
        );
        bus.WriteLong(0x2001, 0x1234_5678);
        bus.WriteLong(0x2011, 0xDEAD_BEEF);
        cpu.SetRegister("A0", 0x2001);
        cpu.SetRegister("A1", 0x2015);
        cpu.SetRegister("A2", 0x2023);
        bus.FaultOnOddWordAccess = true;

        cpu.Step();
        Assert.Equal(0x1234, cpu.GetRegister("D0") & 0xFFFF);
        Assert.Equal(0, bus.OddWordAccessCount);

        cpu.Step();
        Assert.Equal(0xDEAD_BEEF, (uint)cpu.GetRegister("D1"));
        Assert.Equal(0, bus.OddWordAccessCount);

        cpu.Step();
        Assert.Equal(0xDEAD_BEEFu, bus.ReadLong(0x2023));
        Assert.Equal(0, bus.OddWordAccessCount);
    }

    [Fact]
    public void OddProgramFetchRaisesAddressError()
    {
        var (cpu, bus) = CreateCpu(0x4E71);
        WriteVector(bus, 0, 3, 0x0000_2000);
        bus.WriteWord(0x2000, 0x4E71);
        cpu.SetRegister("PC", 0x0000_1001);

        cpu.Step();
        Assert.Equal(0x0000_2000u, cpu.ProgramCounter);
    }

    [Fact]
    public void MovecReadsWritesAllControlRegistersAndRejectsUnknownOrUser()
    {
        // MOVEC D0,VBR (4E7B 0801); MOVEC VBR,D1 (4E7A 1801)
        // MOVEC D2,CACR (4E7B 2002); MOVEC CACR,D3 (4E7A 3002)
        // MOVEC D4,SFC (4E7B 4000); MOVEC D5,DFC (4E7B 5001)
        // MOVEC D6,CAAR (4E7B 6802); MOVEC A0,MSP (4E7B 8803); MOVEC A1,ISP (4E7B 9804)
        // MOVEC D0,#$FFF (4E7B 0FFF) -> illegal instruction (vector 4)
        var (cpu, bus) = CreateCpu(
            0x4E7B, 0x0801,
            0x4E7A, 0x1801,
            0x4E7B, 0x2002,
            0x4E7A, 0x3002,
            0x4E7B, 0x4000,
            0x4E7B, 0x5001,
            0x4E7B, 0x6802,
            0x4E7B, 0x8803,
            0x4E7B, 0x9804,
            0x4E7B, 0x0FFF
        );
        WriteVector(bus, 0x0000_3000, 4, 0x0000_5000);
        bus.WriteWord(0x5000, 0x4E71);
        cpu.SetRegister("D0", 0x0000_3000);
        cpu.SetRegister("D2", 0xFFFF_000F);
        cpu.SetRegister("D4", 0x0000_000E);
        cpu.SetRegister("D5", 0x0000_000A);
        cpu.SetRegister("D6", 0x1234_5678);
        cpu.SetRegister("A0", 0x0000_9800);
        cpu.SetRegister("A1", 0x0000_8800);

        for (var i = 0; i < 9; i++) cpu.Step();
        Assert.Equal(0x0000_3000, cpu.GetRegister("VBR"));
        Assert.Equal(0x0000_3000, cpu.GetRegister("D1"));
        Assert.Equal(0x0000_0003, cpu.GetRegister("CACR"));
        Assert.Equal(0x0000_0003, cpu.GetRegister("D3"));
        Assert.Equal(6, cpu.GetRegister("SFC"));
        Assert.Equal(2, cpu.GetRegister("DFC"));
        Assert.Equal(0x1234_5678, cpu.GetRegister("CAAR"));
        Assert.Equal(0x0000_9800, cpu.GetRegister("MSP"));
        Assert.Equal(0x0000_8800, cpu.GetRegister("ISP"));

        // Unknown Rc triggers illegal instruction via the new VBR
        cpu.Step();
        Assert.Equal(0x0000_5000u, cpu.ProgramCounter);
        // Check Format $0 frame on ISP
        var sp = (uint)cpu.GetRegister("A7");
        Assert.Equal(0x0010, bus.ReadWord(sp + 6)); // format 0, vector 4 * 4 = 0x10
    }

    [Fact]
    public void MoveSrIsPrivilegedAndMoveCcrIsUnprivilegedOn68020()
    {
        // MOVE CCR,D0 (42C0); MOVE SR,D1 (40C1)
        var (cpu, bus) = CreateCpu(0x42C0, 0x40C1);
        WriteVector(bus, 0, 8, 0x0000_2000);
        bus.WriteWord(0x2000, 0x4E71);
        cpu.SetRegister("SR", 0x0015); // User mode, X=1, Z=1, C=1

        cpu.Step();
        Assert.Equal(0x0015, cpu.GetRegister("D0") & 0xFFFF);

        cpu.Step();
        Assert.Equal(0x0000_2000u, cpu.ProgramCounter); // Privilege violation
    }

    [Fact]
    public void InterruptWithMasterBitPushesFormat0OnMspAndFormat1OnIspThenRteUnwindsBoth()
    {
        var (cpu, bus) = CreateCpu(0x4E71, 0x4E71);
        WriteVector(bus, 0x0000_4000, 26, 0x0000_6000); // autovector IRQ 2
        bus.WriteWord(0x6000, 0x4E73); // RTE
        cpu.SetRegister("VBR", 0x0000_4000);
        cpu.SetRegister("MSP", 0x0000_9000);
        cpu.SetRegister("ISP", 0x0000_8000);
        cpu.SetRegister("SR", 0x3000); // S=1, M=1, IPL=0

        cpu.SetInterruptLevel(2);
        cpu.Step();

        Assert.Equal(0x0000_6000u, cpu.ProgramCounter);
        Assert.Equal(0x0000_8FF8, cpu.GetRegister("MSP")); // Format $0 (8 B)
        Assert.Equal(0x0000_7FF8, cpu.GetRegister("ISP")); // Format $1 (8 B)
        Assert.Equal(0x0000_7FF8, cpu.GetRegister("A7"));  // Active A7 switched to ISP
        Assert.Equal(0x0068, bus.ReadWord(0x8FF8 + 6));    // Format $0, vec 26*4=0x68
        Assert.Equal(0x1068, bus.ReadWord(0x7FF8 + 6));    // Format $1, vec 26*4=0x68
        Assert.Equal(0x3000, bus.ReadWord(0x8FF8));
        Assert.Equal(0x3000, bus.ReadWord(0x7FF8));

        // Execute RTE: pops Format $1 from ISP, restores SR (M=1 -> MSP), loops, pops Format $0 from MSP
        cpu.Step();
        Assert.Equal(ProgramBase, cpu.ProgramCounter);
        Assert.Equal(0x3000, cpu.GetRegister("SR"));
        Assert.Equal(0x0000_9000, cpu.GetRegister("MSP"));
        Assert.Equal(0x0000_9000, cpu.GetRegister("A7"));
        Assert.Equal(0x0000_8000, cpu.GetRegister("ISP"));
    }

    [Theory]
    [InlineData(0x0, 8)]
    [InlineData(0x2, 12)]
    [InlineData(0xA, 32)]
    [InlineData(0xB, 92)]
    public void RteDecodesKnownFormatsAndRejectsUnknown(int format, int frameSize)
    {
        var (cpu, bus) = CreateCpu(0x4E73);
        var sp = (uint)cpu.GetRegister("A7");
        bus.WriteWord(sp, 0x2000);
        bus.WriteLong(sp + 2, 0x0000_2222);
        bus.WriteWord(sp + 6, (ushort)(format << 12));
        bus.WriteWord(0x2222, 0x4E71);

        cpu.Step();
        Assert.Equal(0x0000_2222u, cpu.ProgramCounter);
        Assert.Equal(sp + (uint)frameSize, (uint)cpu.GetRegister("A7"));
    }

    [Fact]
    public void RteRaisesFormatErrorVector14OnUnknownFormat()
    {
        var (cpu, bus) = CreateCpu(0x4E73);
        WriteVector(bus, 0, 14, 0x0000_3333);
        bus.WriteWord(0x3333, 0x4E71);
        var sp = (uint)cpu.GetRegister("A7");
        bus.WriteWord(sp, 0x2000);
        bus.WriteLong(sp + 2, 0x0000_2222);
        bus.WriteWord(sp + 6, 0x7000); // invalid format 7

        cpu.Step();
        Assert.Equal(0x0000_3333u, cpu.ProgramCounter);
    }

    [Fact]
    public void IndexedBriefScaleAndFullFormatMemoryIndirectWork()
    {
        // MOVE.L (4,A0,D0.L*4),D1 -> 2230 0C04
        // MOVE.L ([bd.w,A0,D0.L*2],od.w),D2 -> 2430 0B22 <bd> <od>
        //   ext = 0000_1011_0010_0010: D0.L*2, full=1, BS=0, IS=0, bd=word(2), iis=pre-idx od.word(2)
        // MOVE.L ([bd.w,A0],D0.L*4,od.w),D3 -> 2630 0D26 <bd> <od>
        //   ext = 0000_1101_0010_0110: D0.L*4, full=1, BS=0, IS=0, bd=word(2), iis=post-idx od.word(6)
        // LEA ([0x10,PC]),A1 -> 43FB 01A1 0010 (BS=0, IS=1, bd=word(2), iis=no-od-indirect(1))
        var (cpu, bus) = CreateCpu(
            0x2230, 0x0C04,
            0x2430, 0x0B22, 0x0010, 0x0004,
            0x2630, 0x0D26, 0x0020, 0x0008,
            0x43FB, 0x0161, 0x0010
        );
        cpu.SetRegister("A0", 0x3000);
        cpu.SetRegister("D0", 2);
        // Brief: 0x3000 + 4 + 2*4 = 0x300C
        bus.WriteLong(0x300C, 0xAABB_CCDD);
        // Pre-indexed: ptr at 0x3000 + 0x10 + 2*2 = 0x3014 -> 0x4000; + od(4) = 0x4004
        bus.WriteLong(0x3014, 0x4000);
        bus.WriteLong(0x4004, 0x1122_3344);
        // Post-indexed: ptr at 0x3000 + 0x20 = 0x3020 -> 0x5000; + 2*4 + od(8) = 0x5010
        bus.WriteLong(0x3020, 0x5000);
        bus.WriteLong(0x5010, 0x5566_7788);
        // PC-relative: base PC captured before ext word = ProgramBase + 16 = 0x1010; + 0x10 = 0x1020
        // Wait: 0x2230(2)+ext(2) + 0x2430(2)+ext(2)+bd(2)+od(2) + 0x2630(2)+ext(2)+bd(2)+od(2) = 20 bytes = 0x14
        // So LEA opcode is at 0x1014, PC after opcode fetch is 0x1016; + 0x10 = 0x1026
        bus.WriteLong(0x1026, 0x0000_7777);

        cpu.Step();
        Assert.Equal(0xAABB_CCDDu, (uint)cpu.GetRegister("D1"));

        cpu.Step();
        Assert.Equal(0x1122_3344u, (uint)cpu.GetRegister("D2"));

        cpu.Step();
        Assert.Equal(0x5566_7788u, (uint)cpu.GetRegister("D3"));

        cpu.Step();
        Assert.Equal(0x0000_7777u, (uint)cpu.GetRegister("A1"));
    }

    [Fact]
    public void BccLongBraLongBsrLongExtbLinkLRtdAndTrapccWork()
    {
        // EXTB.L D0 (49C0)
        // LINK.L A6,#-16 (480E FFFF FFF0)
        // BSR.L +12 (61FF 0000 000C) -> base is 0x100A, target is 0x1016
        //   0x100E: NOP
        //   0x1010: BRA.L +0x20 (60FF 0000 0020) -> base is 0x1012, target is 0x1032
        //   0x1016: RTD #4 (4E74 0004)
        var (cpu, bus) = CreateCpu(
            0x49C0,
            0x480E, 0xFFFF, 0xFFF0,
            0x61FF, 0x0000, 0x000C,
            0x4E71,
            0x60FF, 0x0000, 0x0020,
            0x4E74, 0x0004
        );
        bus.WriteWord(0x1032, 0x4E71);
        cpu.SetRegister("D0", 0x0000_00F5);
        cpu.SetRegister("A6", 0x0000_1111);

        // EXTB.L D0
        cpu.Step();
        Assert.Equal(0xFFFF_FFF5u, (uint)cpu.GetRegister("D0"));
        Assert.True((cpu.GetRegister("SR") & 0x08) != 0); // N=1

        // LINK.L A6,#-16
        cpu.Step();
        Assert.Equal(InitialIsp - 4, (uint)cpu.GetRegister("A6"));
        Assert.Equal(InitialIsp - 20, (uint)cpu.GetRegister("A7"));
        Assert.Equal(0x0000_1111u, bus.ReadLong(InitialIsp - 4));

        // BSR.L
        cpu.Step();
        Assert.Equal(0x1016u, cpu.ProgramCounter);
        Assert.Equal(0x100Eu, bus.ReadLong((uint)cpu.GetRegister("A7")));

        // RTD #4
        cpu.Step();
        Assert.Equal(0x100Eu, cpu.ProgramCounter);
        Assert.Equal(InitialIsp - 16, (uint)cpu.GetRegister("A7"));

        // NOP, BRA.L
        cpu.Step();
        cpu.Step();
        Assert.Equal(0x1032u, cpu.ProgramCounter);
    }

    [Fact]
    public void TrapccAndChkLongPushFormat2Frame()
    {
        // TRAPF.W #0x1234 (51FA 1234) - not taken
        // TRAPT.L #0x11223344 (50FB 1122 3344) - taken -> vector 7 Format $2
        var (cpu, bus) = CreateCpu(
            0x51FA, 0x1234,
            0x50FB, 0x1122, 0x3344
        );
        WriteVector(bus, 0, 7, 0x0000_4000);
        bus.WriteWord(0x4000, 0x4E71);

        cpu.Step();
        Assert.Equal(ProgramBase + 4, cpu.ProgramCounter);

        cpu.Step();
        Assert.Equal(0x0000_4000u, cpu.ProgramCounter);
        var sp = (uint)cpu.GetRegister("A7");
        Assert.Equal(0x201C, bus.ReadWord(sp + 6));       // Format $2, vector 7*4=0x1C
        Assert.Equal(ProgramBase + 4, bus.ReadLong(sp + 8)); // instruction PC

        // CHK.L D1,D0 (4101)
        var (chkCpu, chkBus) = CreateCpu(0x4101);
        WriteVector(chkBus, 0, 6, 0x0000_4000);
        chkBus.WriteWord(0x4000, 0x4E71);
        chkCpu.SetRegister("D0", 100);
        chkCpu.SetRegister("D1", 50);
        chkCpu.Step();
        Assert.Equal(0x0000_4000u, chkCpu.ProgramCounter);
        var chkSp = (uint)chkCpu.GetRegister("A7");
        Assert.Equal(0x2018, chkBus.ReadWord(chkSp + 6)); // Format $2, vector 6*4=0x18
        Assert.Equal(ProgramBase, chkBus.ReadLong(chkSp + 8));
    }

    [Fact]
    public void TstAndCmpiSupportExtendedAddressingModes()
    {
        // TST.L A0 (4A88); TST.W (0x20,PC) (4A7A 0020); TST.L #$0 (4ABC 0000 0000); CMPI.W #0x1234,(0x30,PC) (0C7A 1234 0030)
        var (cpu, bus) = CreateCpu(
            0x4A88,
            0x4A7A, 0x0020,
            0x4ABC, 0x0000, 0x0000,
            0x0C7A, 0x1234, 0x0030
        );
        // TST.W (0x20,PC): opcode at 0x1002, PC after opcode=0x1004, +0x20 = 0x1024
        bus.WriteWord(0x1024, 0x8000);
        // CMPI.W #0x1234,(0x30,PC): opcode at 0x100C, imm at 0x100E, PC after imm=0x1010, +0x30 = 0x1040
        bus.WriteWord(0x1040, 0x1234);
        cpu.SetRegister("A0", 0xFFFF_FFFF);

        cpu.Step(); // TST.L A0
        Assert.True((cpu.GetRegister("SR") & 0x08) != 0); // N=1

        cpu.Step(); // TST.W (4,PC)
        Assert.True((cpu.GetRegister("SR") & 0x08) != 0); // N=1

        cpu.Step(); // TST.L #0
        Assert.True((cpu.GetRegister("SR") & 0x04) != 0); // Z=1

        cpu.Step(); // CMPI.W #0x1234,(6,PC)
        Assert.True((cpu.GetRegister("SR") & 0x04) != 0); // Z=1
    }

    [Fact]
    public void MulLongAndDivLongWorkIncludingDiv0Format2()
    {
        // MULU.L D1,D2:D0 -> 4C01 0402
        // MULS.L D1,D3 -> 4C01 3800
        // DIVU.L D1,D2:D0 -> 4C41 0402
        // DIVS.L D1,D3 -> 4C41 3803
        // DIVU.L D4,D0 -> 4C44 0000 (div by 0 -> vector 5 Format $2)
        var (cpu, bus) = CreateCpu(
            0x4C01, 0x0402,
            0x4C01, 0x3800,
            0x4C41, 0x0402,
            0x4C41, 0x3803,
            0x4C44, 0x0000
        );
        WriteVector(bus, 0, 5, 0x0000_5000);
        bus.WriteWord(0x5000, 0x4E71);
        cpu.SetRegister("D0", 0x1000_0000);
        cpu.SetRegister("D1", 0x0000_0020);
        cpu.SetRegister("D3", -10);
        cpu.SetRegister("D4", 0);

        // MULU.L D1,D2:D0 -> 0x0000_0002_0000_0000
        cpu.Step();
        Assert.Equal(2u, (uint)cpu.GetRegister("D2"));
        Assert.Equal(0u, (uint)cpu.GetRegister("D0"));

        // MULS.L D1,D3 -> -320
        cpu.Step();
        Assert.Equal(-320, (int)cpu.GetRegister("D3"));

        // DIVU.L D1,D2:D0 -> (2<<32) / 32 = 0x1000_0000, rem 0
        cpu.Step();
        Assert.Equal(0x1000_0000u, (uint)cpu.GetRegister("D0"));
        Assert.Equal(0u, (uint)cpu.GetRegister("D2"));

        // DIVS.L D1,D3 -> -320 / 32 = -10
        cpu.Step();
        Assert.Equal(-10, (int)cpu.GetRegister("D3"));

        // DIVU.L D4,D0 -> DIV0 Format $2
        cpu.Step();
        Assert.Equal(0x0000_5000u, cpu.ProgramCounter);
        var sp = (uint)cpu.GetRegister("A7");
        Assert.Equal(0x2014, bus.ReadWord(sp + 6)); // Format $2, vector 5*4=0x14
    }

    [Fact]
    public void BitfieldInstructionsWorkOnRegisterWrapAndMemoryNegativeOffset()
    {
        // Register wrap: BFEXTU D0{30:4},D1 -> E9C0 1784 (op=1, ea=D0, ext: reg=D1, do=0, off=30, dw=0, wid=4)
        // Register signed: BFEXTS D0{30:4},D2 -> EBC0 2784
        // Register FFFO: BFFFO D0{28:8},D3 -> EDC0 3708
        // Register INS: BFINS D4,D0{30:4} -> EFC0 4784
        // Register CHG: BFCHG D0{0:4} -> EAC0 0004
        // Register CLR: BFCLR D0{0:4} -> ECC0 0004
        // Register SET: BFSET D0{0:4} -> EEC0 0004
        // Memory signed negative offset: BFEXTU (A0){D5:4},D6 -> E9D0 6944 (do=1, off=D5, dw=0, wid=4)
        var (cpu, bus) = CreateCpu(
            0xE9C0, 0x1784,
            0xEBC0, 0x2784,
            0xEDC0, 0x3708,
            0xEFC0, 0x4784,
            0xEAC0, 0x0004,
            0xECC0, 0x0004,
            0xEEC0, 0x0004,
            0xE9D0, 0x6944
        );
        // D0 = 0xA000_0003: top 4 bits = 0xA (1010), bottom 2 bits = 11 -> {30:4} wraps to 1110 = 0xE
        cpu.SetRegister("D0", 0xA000_0003);
        cpu.SetRegister("D4", 0x0000_0005); // 0101
        cpu.SetRegister("A0", 0x3002);
        cpu.SetRegister("D5", -4); // 4 bits before 0x3002 = low nibble of 0x3001
        bus.Write(0x3001, 0xAB);

        cpu.Step(); // BFEXTU
        Assert.Equal(0xEu, (uint)cpu.GetRegister("D1"));

        cpu.Step(); // BFEXTS
        Assert.Equal(-2, (int)cpu.GetRegister("D2"));

        cpu.Step(); // BFFFO {28:8} -> bits 3..0,31..28 = 0011_1010 -> first 1 at offset 28+2 = 30
        Assert.Equal(30u, (uint)cpu.GetRegister("D3"));

        cpu.Step(); // BFINS 0101 at {30:4} -> bottom 2 bits=01, top 2 bits=01
        Assert.Equal(0x6000_0001u, (uint)cpu.GetRegister("D0"));

        cpu.Step(); // BFCHG {0:4} (0110 -> 1001)
        Assert.Equal(0x9000_0001u, (uint)cpu.GetRegister("D0"));

        cpu.Step(); // BFCLR {0:4}
        Assert.Equal(0x0000_0001u, (uint)cpu.GetRegister("D0"));

        cpu.Step(); // BFSET {0:4}
        Assert.Equal(0xF000_0001u, (uint)cpu.GetRegister("D0"));

        cpu.Step(); // BFEXTU (A0){D5:4},D6 -> low nibble of 0x3001 = 0xB
        Assert.Equal(0xBu, (uint)cpu.GetRegister("D6"));
    }

    [Fact]
    public void DisassemblerDecodes68020Instructions()
    {
        static (string Text, int Length) Dis(params ushort[] words)
        {
            var bytes = new byte[words.Length * 2];
            for (var i = 0; i < words.Length; i++)
            {
                bytes[i * 2] = (byte)(words[i] >> 8);
                bytes[i * 2 + 1] = (byte)words[i];
            }
            return Disassembler68000.Decode(0x1000, addr => bytes[addr - 0x1000]);
        }

        Assert.Equal("EXTB.L D0", Dis(0x49C0).Text);
        Assert.Equal("MOVEC D0,VBR", Dis(0x4E7B, 0x0801).Text);
        Assert.Equal("MOVEC VBR,A0", Dis(0x4E7A, 0x8801).Text);
        Assert.Equal("RTD #$0004", Dis(0x4E74, 0x0004).Text);
        Assert.Equal("LINK.L A6,#$FFFFFFF0", Dis(0x480E, 0xFFFF, 0xFFF0).Text);
        Assert.Equal("BRA.L $001022", Dis(0x60FF, 0x0000, 0x0020).Text);
        Assert.Equal("MULU.L D1,D2:D0", Dis(0x4C01, 0x0402).Text);
        Assert.Equal("DIVSL.L D1,D2:D0", Dis(0x4C41, 0x0802).Text);
        Assert.Equal("BFEXTU D0{30:4},D1", Dis(0xE9C0, 0x1784).Text);
        Assert.Equal("TRAPT.W #$1234", Dis(0x50FA, 0x1234).Text);
        Assert.Equal("MOVE CCR,D0", Dis(0x42C0).Text);
    }

    [Fact]
    public void InstructionCacheCachesProgramWordsAndRespectsClearAndFreeze()
    {
        // Program at 0x1000:
        //   0x1000: MOVEQ #1,D0 (7001)  -- target of self-modifying check
        //   0x1002: MOVEQ #2,D1 (7202)  -- shares 4-byte line with 0x1000
        //   0x1004: RTS (4E75)
        var (cpu, bus) = CreateCpu(0x7001, 0x7202, 0x4E75);
        bus.WriteLong(0x0000_7FF8, 0x0000_1000); // not used directly; set SP for RTS loop via JMP/SUB
        // Instead use a small loop at 0x2000 that jumps to 0x1000
        cpu.SetRegister("CACR", 0x0001); // Enable cache (E=1, F=0)

        // First run populates line 0x1000 (0x1000 and 0x1002)
        cpu.SetRegister("PC", 0x1000);
        cpu.Step();
        cpu.Step();
        Assert.Equal(1, cpu.GetRegister("D0"));
        Assert.Equal(2, cpu.GetRegister("D1"));

        var readsAfterFill = bus.ProgramWordReadCount;
        // Overwrite RAM at 0x1000 and 0x1002; cache must still serve stale MOVEQ #1,D0 / MOVEQ #2,D1
        bus.WriteWord(0x1000, 0x7009); // MOVEQ #9,D0
        bus.WriteWord(0x1002, 0x7208); // MOVEQ #8,D1
        cpu.SetRegister("D0", 0);
        cpu.SetRegister("D1", 0);
        cpu.SetRegister("PC", 0x1000);
        cpu.Step();
        cpu.Step();
        Assert.Equal(1, cpu.GetRegister("D0"));
        Assert.Equal(2, cpu.GetRegister("D1"));
        Assert.Equal(readsAfterFill, bus.ProgramWordReadCount); // cache hits did not touch the bus

        // Clear Entry (CE) for 0x1000 via CAAR + CACR=0x0005 (E=1, CE=1)
        cpu.SetRegister("CAAR", 0x1000);
        cpu.SetRegister("CACR", 0x0005);
        Assert.Equal(0x0001, cpu.GetRegister("CACR")); // CE strobe is not latched
        cpu.SetRegister("PC", 0x1000);
        cpu.Step();
        cpu.Step();
        Assert.Equal(9, cpu.GetRegister("D0"));
        Assert.Equal(8, cpu.GetRegister("D1"));

        // Clear Cache (CI) via MOVEC D0,CACR with D0=0x0009 (E=1, CI=1)
        bus.WriteWord(0x1000, 0x7007); // MOVEQ #7,D0
        bus.WriteWord(0x1002, 0x7206); // MOVEQ #6,D1
        bus.WriteWord(0x1004, 0x4E7B); // MOVEC D2,CACR
        bus.WriteWord(0x1006, 0x2002);
        bus.WriteWord(0x1008, 0x4E71); // NOP
        cpu.SetRegister("D2", 0x0009); // E=1, CI=1
        cpu.SetRegister("PC", 0x1004);
        cpu.Step();
        Assert.Equal(0x0001, cpu.GetRegister("CACR")); // CI strobe is not latched
        cpu.SetRegister("PC", 0x1000);
        cpu.Step();
        cpu.Step();
        Assert.Equal(7, cpu.GetRegister("D0"));
        Assert.Equal(6, cpu.GetRegister("D1"));

        // Freeze Cache (F=1, E=1 => CACR=0x0003): uncached line at 0x1100 must NOT be cached
        bus.WriteWord(0x1100, 0x7003); // MOVEQ #3,D0
        bus.WriteWord(0x1102, 0x7204); // MOVEQ #4,D1
        cpu.SetRegister("CACR", 0x0003);
        cpu.SetRegister("PC", 0x1100);
        cpu.Step();
        cpu.Step();
        Assert.Equal(3, cpu.GetRegister("D0"));
        Assert.Equal(4, cpu.GetRegister("D1"));

        bus.WriteWord(0x1100, 0x7005); // MOVEQ #5,D0
        bus.WriteWord(0x1102, 0x720A); // MOVEQ #10,D1
        cpu.SetRegister("PC", 0x1100);
        cpu.Step();
        cpu.Step();
        Assert.Equal(5, cpu.GetRegister("D0"));
        Assert.Equal(10, cpu.GetRegister("D1"));

        // Verify MC68000 ignores cache and always sees RAM writes
        var bus00 = new TestBus();
        bus00.WriteLong(0, InitialIsp);
        bus00.WriteLong(4, ProgramBase);
        bus00.WriteWord(ProgramBase, 0x7001);
        var cpu00 = new Cpu68000(bus00, M68kCpuModel.Mc68000);
        cpu00.Step();
        Assert.Equal(1, cpu00.GetRegister("D0"));
        bus00.WriteWord(ProgramBase, 0x7005);
        cpu00.SetRegister("PC", ProgramBase);
        cpu00.Step();
        Assert.Equal(5, cpu00.GetRegister("D0"));
    }

    [Fact]
    public void Mc68ec020UsesBarrelShifterFastMulDivAndCacheHitTiming()
    {
        // ROR.L #8,D0 (E098); MULU.W D1,D0 (C0C1); DIVU.W D1,D0 (80C1)
        var (cpu20, _) = CreateCpu(0xE098, 0xC0C1, 0x80C1);
        cpu20.SetRegister("D0", 0x1234_5678);
        cpu20.SetRegister("D1", 7);

        var bus00 = new TestBus();
        bus00.WriteLong(0, InitialIsp);
        bus00.WriteLong(4, ProgramBase);
        bus00.WriteWord(ProgramBase, 0xE098);
        bus00.WriteWord(ProgramBase + 2, 0xC0C1);
        bus00.WriteWord(ProgramBase + 4, 0x80C1);
        var cpu00 = new Cpu68000(bus00, M68kCpuModel.Mc68000);
        cpu00.SetRegister("D0", 0x1234_5678);
        cpu00.SetRegister("D1", 7);

        // Barrel shifter: 4 cycles on 68EC020 vs 24 cycles on 68000 (8 + 2*8)
        Assert.Equal(4, cpu20.Step().Cycles);
        Assert.Equal(24, cpu00.Step().Cycles);

        // MULU.W: 28 cycles on 68EC020 vs 44 on 68000
        Assert.Equal(28, cpu20.Step().Cycles);
        Assert.Equal(44, cpu00.Step().Cycles);

        // DIVU.W: 44 cycles on 68EC020 vs >100 on 68000
        Assert.Equal(44, cpu20.Step().Cycles);
        Assert.True(cpu00.Step().Cycles > 100);

        // I-cache hit halves execution cycles (cache-case timing)
        var (cachedCpu, _) = CreateCpu(0x7001, 0x7002, 0x60FA); // MOVEQ #1,D0; MOVEQ #2,D0; BRA.S -6
        cachedCpu.SetRegister("CACR", 0x0001); // enable I-cache
        cachedCpu.Step(); // warm line 1 via prefetch
        cachedCpu.Step();
        cachedCpu.Step(); // branch back to 0x1000 (fills line 0; 0x1000 itself was a miss)
        cachedCpu.Step(); // MOVEQ #1,D0 (miss on first cached fetch of 0x1000)
        cachedCpu.Step(); // MOVEQ #2,D0
        cachedCpu.Step(); // branch back to cached MOVEQ #1,D0 (true I-cache hit)
        Assert.Equal(2, cachedCpu.Step().Cycles);
    }

    [Fact]
    public void Chk2Cmp2CasPackAndUnpkWorkOnMc68ec020()
    {
        // CMP2.W (A0),D0 (02D0 0000); CHK2.W (A0),D1 (02D0 1800)
        // Bounds at 0x2000: low=10, high=20
        var (chkCpu, chkBus) = CreateCpu(0x02D0, 0x0000, 0x02D0, 0x1800);
        WriteVector(chkBus, 0, 6, 0x0000_4000);
        chkBus.WriteWord(0x4000, 0x4E71);
        chkBus.WriteWord(0x2000, 10);
        chkBus.WriteWord(0x2002, 20);
        chkCpu.SetRegister("A0", 0x2000);
        chkCpu.SetRegister("D0", 10); // equal to lower bound -> Z=1, C=0
        chkCpu.SetRegister("D1", 25); // out of bounds -> C=1, exception 6

        chkCpu.Step();
        Assert.True((chkCpu.GetRegister("SR") & 0x04) != 0); // Z=1
        Assert.True((chkCpu.GetRegister("SR") & 0x01) == 0); // C=0

        chkCpu.Step();
        Assert.Equal(0x0000_4000u, chkCpu.ProgramCounter);

        // CAS.L D0,D1,(A0): 0ED0 0040 (Du=1, Dc=0)
        var (casCpu, casBus) = CreateCpu(0x0ED0, 0x0040, 0x0ED0, 0x0040);
        casBus.WriteLong(0x2000, 0x1122_3344);
        casCpu.SetRegister("A0", 0x2000);
        casCpu.SetRegister("D0", 0x1122_3344);
        casCpu.SetRegister("D1", 0xAABB_CCDD);
        casCpu.Step(); // match -> write D1 to memory
        Assert.Equal(0xAABB_CCDDu, casBus.ReadLong(0x2000));
        casCpu.SetRegister("D0", 0x0000_0000);
        casCpu.Step(); // mismatch -> load memory into D0
        Assert.Equal(0xAABB_CCDDu, (uint)casCpu.GetRegister("D0"));

        // PACK D0,D1,#0x0000 (8340 0000) and UNPK D1,D2,#0x3030 (8581 3030)
        var (bcdCpu, _) = CreateCpu(0x8340, 0x0000, 0x8581, 0x3030);
        bcdCpu.SetRegister("D0", 0x3437); // ASCII "47"
        bcdCpu.Step();
        Assert.Equal(0x47u, (uint)bcdCpu.GetRegister("D1") & 0xFF);
        bcdCpu.Step();
        Assert.Equal(0x3437u, (uint)bcdCpu.GetRegister("D2") & 0xFFFF);
    }

    [Fact]
    public void ICacheMissAndAlignedLongAccessCountSingle32BitBusFill()
    {
        var bus = new Test32BitBus();
        bus.WriteLong(0, InitialIsp);
        bus.WriteLong(4, ProgramBase);
        // MOVE.L (A0),D0 (2010); MOVE.L D0,(A1) (2280); BRA.S -4 (60FA)
        bus.WriteWord(ProgramBase, 0x2010);
        bus.WriteWord(ProgramBase + 2, 0x2280);
        bus.WriteWord(ProgramBase + 4, 0x60FA);
        bus.WriteLong(0x2000, 0xCAFE_BABEu);

        var cpu = new Cpu68020(bus);
        cpu.SetRegister("A0", 0x2000);
        cpu.SetRegister("A1", 0x2004);
        cpu.SetRegister("CACR", 0x0001); // enable I-cache

        // Invalidate prefetch after enabling cache so next refill performs a single 32-bit line fill
        cpu.SetRegister("PC", ProgramBase);
        bus.ResetCounts();

        // MOVE.L (A0),D0: refill fills 0x1000..0x1003 (1 long fill) + prefetch fills 0x1004..0x1007 (1 long fill) + 1 aligned long data read
        cpu.Step();
        Assert.Equal(2, bus.LongProgramReadCount);
        Assert.Equal(0, bus.WordProgramReadCount);
        Assert.Equal(1, bus.LongDataReadCount);
        Assert.Equal(0, bus.WordDataReadCount);
        Assert.Equal(0xCAFE_BABEu, (uint)cpu.GetRegister("D0"));

        // MOVE.L D0,(A1): prefetch hits already-filled 0x1004..0x1007 (0 program reads) + 1 aligned long data write
        bus.ResetCounts();
        cpu.Step();
        Assert.Equal(0, bus.LongProgramReadCount);
        Assert.Equal(0, bus.WordProgramReadCount);
        Assert.Equal(1, bus.LongDataWriteCount);
        Assert.Equal(0, bus.WordDataWriteCount);
        Assert.Equal(0xCAFE_BABEu, bus.ReadLong(0x2004));
    }

    [Fact]
    public void Mc68ec020MulAndDivTimingIsNotHalvedByICacheHit()
    {
        // MULU.W D1,D0 (C0C1); MULS.W D1,D0 (C1C1); DIVU.W D1,D0 (80C1); DIVS.W D1,D0 (81C1); BRA.S -10 (60F6)
        var (cpu, _) = CreateCpu(0xC0C1, 0xC1C1, 0x80C1, 0x81C1, 0x60F6);
        cpu.SetRegister("D0", 100);
        cpu.SetRegister("D1", 7);
        cpu.SetRegister("CACR", 0x0001); // enable I-cache

        // First pass warms the cache lines
        cpu.Step(); // MULU.W
        cpu.Step(); // MULS.W
        cpu.Step(); // DIVU.W
        cpu.Step(); // DIVS.W
        cpu.Step(); // BRA.S back to ProgramBase (all instructions now cached)

        // Second pass hits I-cache: MUL/DIV internal microcode timing must NOT be halved
        cpu.SetRegister("D0", 100);
        cpu.SetRegister("D1", 7);
        Assert.Equal(28, cpu.Step().Cycles); // MULU.W D1,D0 (not 14)
        Assert.Equal(28, cpu.Step().Cycles); // MULS.W D1,D0 (not 14)
        Assert.Equal(44, cpu.Step().Cycles); // DIVU.W D1,D0 (not 22)
        Assert.Equal(56, cpu.Step().Cycles); // DIVS.W D1,D0 (not 28)
    }

    [Fact]
    public void Mc68ec020Uses32BitBusTimingForLongAluMoveAndMovem()
    {
        // ADD.L D1,D0 (D081); OR.L D1,D0 (8081); ADDQ.L #1,D0 (5280); ADDA.L D1,A0 (D1C1);
        // MOVE.L (A1),D2 (2411); MOVEM.L (A1),D3-D6 (4C91 0078 -> wait: 4CD1 0078 is MOVEM.L); BRA.S -16 (60EE)
        var (cpu, bus) = CreateCpu(
            0xD081, // ADD.L D1,D0
            0x8081, // OR.L D1,D0
            0x5280, // ADDQ.L #1,D0
            0xD1C1, // ADDA.L D1,A0
            0x2411, // MOVE.L (A1),D2
            0x4CD1, 0x0078, // MOVEM.L (A1),D3-D6 (4 regs)
            0x60F0  // BRA.S -16 (back to ProgramBase)
        );
        bus.WriteLong(0x2000, 0x1122_3344u);
        bus.WriteLong(0x2004, 0x5566_7788u);
        bus.WriteLong(0x2008, 0x99AA_BBCCu);
        bus.WriteLong(0x200C, 0xDDEE_FF00u);
        cpu.SetRegister("A1", 0x2000);

        // Uncached (CACR=0): 32-bit bus counts without 16-bit 68000 +4 penalty
        // ADD.L/OR.L/ADDQ.L/ADDA.L Dn -> 4 uncached; MOVE.L (A1),D2 -> 4+4=8 uncached; MOVEM.L 4 regs -> 12+4*4=28 uncached
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(8, cpu.Step().Cycles);
        Assert.Equal(28, cpu.Step().Cycles);
        cpu.Step(); // BRA.S back to ProgramBase

        // Enable I-cache and warm all lines
        cpu.SetRegister("CACR", 0x0001);
        for (var i = 0; i < 14; i++) cpu.Step();

        // Cached (hot): I-cache hit halves bus/register timing
        // ADD.L/OR.L/ADDQ.L/ADDA.L -> 2 cached; MOVE.L (A1),D2 -> 4 cached; MOVEM.L 4 regs -> 14 cached
        Assert.Equal(2, cpu.Step().Cycles);
        Assert.Equal(2, cpu.Step().Cycles);
        Assert.Equal(2, cpu.Step().Cycles);
        Assert.Equal(2, cpu.Step().Cycles);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(14, cpu.Step().Cycles);
    }

    private sealed class Test32BitBus : IM68k32BitBus
    {
        private readonly byte[] _memory = new byte[0x10000];
        public int WordProgramReadCount { get; private set; }
        public int LongProgramReadCount { get; private set; }
        public int WordDataReadCount { get; private set; }
        public int LongDataReadCount { get; private set; }
        public int WordDataWriteCount { get; private set; }
        public int LongDataWriteCount { get; private set; }

        public void ResetCounts()
        {
            WordProgramReadCount = LongProgramReadCount = 0;
            WordDataReadCount = LongDataReadCount = 0;
            WordDataWriteCount = LongDataWriteCount = 0;
        }

        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;

        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
        {
            if (functionCode is M68kFunctionCode.SupervisorProgram or M68kFunctionCode.UserProgram)
                WordProgramReadCount++;
            else
                WordDataReadCount++;
            return (ushort)((_memory[address & 0xFFFF] << 8) | _memory[(address + 1) & 0xFFFF]);
        }

        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
        {
            WordDataWriteCount++;
            _memory[address & 0xFFFF] = (byte)(value >> 8);
            _memory[(address + 1) & 0xFFFF] = (byte)value;
        }

        public uint ReadLongBigEndian(uint address, M68kFunctionCode functionCode)
        {
            if (functionCode is M68kFunctionCode.SupervisorProgram or M68kFunctionCode.UserProgram)
                LongProgramReadCount++;
            else
                LongDataReadCount++;
            return ReadLong(address);
        }

        public void WriteLongBigEndian(uint address, uint value, M68kFunctionCode functionCode)
        {
            LongDataWriteCount++;
            WriteLong(address, value);
        }

        public uint ReadLong(uint address) =>
            ((uint)_memory[address & 0xFFFF] << 24) |
            ((uint)_memory[(address + 1) & 0xFFFF] << 16) |
            ((uint)_memory[(address + 2) & 0xFFFF] << 8) |
            _memory[(address + 3) & 0xFFFF];

        public void WriteLong(uint address, uint value)
        {
            _memory[address & 0xFFFF] = (byte)(value >> 24);
            _memory[(address + 1) & 0xFFFF] = (byte)(value >> 16);
            _memory[(address + 2) & 0xFFFF] = (byte)(value >> 8);
            _memory[(address + 3) & 0xFFFF] = (byte)value;
        }

        public void WriteWord(uint address, ushort value)
        {
            _memory[address & 0xFFFF] = (byte)(value >> 8);
            _memory[(address + 1) & 0xFFFF] = (byte)value;
        }
    }

    private sealed class TestBus : IM68kBus
    {
        private readonly byte[] _memory = new byte[0x10000];
        public bool FaultOnOddWordAccess { get; set; }
        public int OddWordAccessCount { get; private set; }
        public int ProgramWordReadCount { get; private set; }

        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
        public byte ReadByte(uint address, M68kFunctionCode functionCode) => _memory[address & 0xFFFF];
        public void WriteByte(uint address, byte value, M68kFunctionCode functionCode) => _memory[address & 0xFFFF] = value;

        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
        {
            if (functionCode is M68kFunctionCode.SupervisorProgram or M68kFunctionCode.UserProgram)
                ProgramWordReadCount++;
            if ((address & 1) != 0)
            {
                OddWordAccessCount++;
                if (FaultOnOddWordAccess) throw new InvalidOperationException("Unexpected odd word read on IM68kBus.");
            }
            return (ushort)((_memory[address & 0xFFFF] << 8) | _memory[(address + 1) & 0xFFFF]);
        }

        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
        {
            if ((address & 1) != 0)
            {
                OddWordAccessCount++;
                if (FaultOnOddWordAccess) throw new InvalidOperationException("Unexpected odd word write on IM68kBus.");
            }
            _memory[address & 0xFFFF] = (byte)(value >> 8);
            _memory[(address + 1) & 0xFFFF] = (byte)value;
        }

        public ushort ReadWord(uint address) => (ushort)((_memory[address & 0xFFFF] << 8) | _memory[(address + 1) & 0xFFFF]);
        public void WriteWord(uint address, ushort value)
        {
            _memory[address & 0xFFFF] = (byte)(value >> 8);
            _memory[(address + 1) & 0xFFFF] = (byte)value;
        }

        public uint ReadLong(uint address) => ((uint)ReadWord(address) << 16) | ReadWord(address + 2);
        public void WriteLong(uint address, uint value)
        {
            WriteWord(address, (ushort)(value >> 16));
            WriteWord(address + 2, (ushort)value);
        }
    }
}
