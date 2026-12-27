using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000ControlExtraTests
{
    [Fact]
    public void SwapAndExt_UpdateRegisterValuesAndFlags()
    {
        var bus = CreateBus(0x4840, 0x4881);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_5678);
        cpu.SetRegister("D1", 0xABCD_0080);

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x5678_1234L, cpu.GetRegister("D0"));
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0xABCD_FF80L, cpu.GetRegister("D1"));
        Assert.Equal(0x08L, cpu.GetRegister("CCR"));
    }

    [Fact]
    public void Dbcc_DecrementsLowWordAndBranchesWhileCounterIsNotMinusOne()
    {
        var bus = CreateBus(0x51C8, 0xFFFE, 0x4E71);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_0002);

        Assert.Equal(10, cpu.Step().Cycles);

        Assert.Equal(0x1234_0001L, cpu.GetRegister("D0"));
        Assert.Equal(0x200u, cpu.ProgramCounter);
    }

    [Fact]
    public void Scc_WritesTrueAsAllBitsSetToDataRegisterByte()
    {
        var bus = CreateBus(0x50C0);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("D0", 0x1234_5678);

        Assert.Equal(6, cpu.Step().Cycles);

        Assert.Equal(0x1234_56FFL, cpu.GetRegister("D0"));
    }

    [Fact]
    public void Trap_UsesTrapVectorAndStacksException()
    {
        var bus = CreateBus(0x4E43);
        bus.WriteLong(35 * 4, 0x0000_0300);
        var cpu = new Cpu68000(bus);

        Assert.Equal(34, cpu.Step().Cycles);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
    }

    [Fact]
    public void TraceMode_RaisesVector9AfterInstructionAndClearsTraceInHandler()
    {
        var bus = CreateBus(0x702A, 0x4E71); // MOVEQ #42,D0 ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71); // NOP in trace handler
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0x8000); // User mode, T=1

        Assert.Equal(38, cpu.Step().Cycles);

        Assert.Equal(42L, cpu.GetRegister("D0"));
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR")); // T cleared, S=1
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x8000, bus.ReadWord(0x7FA)); // Stacked SR has T=1
        Assert.Equal(0x0000_0202u, bus.ReadLong(0x7FC)); // Stacked PC is next instruction

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x302u, cpu.ProgramCounter);
    }

    [Fact]
    public void TraceMode_MoveToSrClearingTraceStillTracesOnce()
    {
        var bus = CreateBus(0x46FC, 0x2000, 0x4E71); // MOVE #$2000,SR ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71); // NOP in trace handler
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0xA700); // Supervisor mode, T=1, IPL=7

        Assert.Equal(50, cpu.Step().Cycles);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR"));
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x2000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0204u, bus.ReadLong(0x7FC));

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x302u, cpu.ProgramCounter);
    }

    [Fact]
    public void TraceMode_StopWithTraceSetExecutesTraceImmediatelyWithNewSr()
    {
        var bus = CreateBus(0x4E72, 0x2000, 0x4E71); // STOP #$2000 ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71); // NOP in trace handler
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0xA700); // Supervisor mode, T=1, IPL=7

        Assert.Equal(38, cpu.Step().Cycles); // STOP (4) + Trace exception (34)

        Assert.False(cpu.Halted);
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x2000L, cpu.GetRegister("SR")); // T cleared, new SR=0x2000 preserved
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x2000, bus.ReadWord(0x7FA)); // Stacked SR is new SR from STOP
        Assert.Equal(0x0000_0204u, bus.ReadLong(0x7FC)); // Stacked PC is instruction after STOP
    }

    [Fact]
    public void TraceMode_StatusImmediateInstructionsToggleTraceAtBoundary()
    {
        // ORI #$8000,SR (0x007C) with T=0 does not trace itself, then NOP (0x4E71) traces.
        var bus = CreateBus(0x007C, 0x8000, 0x4E71, 0x027C, 0x7FFF, 0x4E71); // ORI #$8000,SR ; NOP ; ANDI #$7FFF,SR ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E73); // RTE
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0x2000); // T=0

        Assert.Equal(20, cpu.Step().Cycles); // ORI #$8000,SR does not trace itself
        Assert.Equal(0x204u, cpu.ProgramCounter);
        Assert.Equal(0xA000L, cpu.GetRegister("SR"));

        Assert.Equal(38, cpu.Step().Cycles); // NOP triggers Trace -> enters 0x300
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal((ushort)0xA000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0206u, bus.ReadLong(0x7FC));

        Assert.Equal(20, cpu.Step().Cycles); // RTE returns to 0x206 with T=1
        Assert.Equal(0x206u, cpu.ProgramCounter);
        Assert.Equal(0xA000L, cpu.GetRegister("SR"));

        Assert.Equal(54, cpu.Step().Cycles); // ANDI #$7FFF,SR (20) + Trace (34)
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal((ushort)0x2000, bus.ReadWord(0x7FA)); // Stacked SR has T=0
        Assert.Equal(0x0000_020Au, bus.ReadLong(0x7FC));
    }

    [Fact]
    public void TraceMode_RteRestoringTraceDoesNotTraceRteAndClearingTraceStillTracesOnce()
    {
        var bus = CreateBus(0x4E73, 0x4E71); // RTE ; NOP
        bus.WriteLong(9 * 4, 0x0000_0300);
        bus.WriteWord(0x300, 0x4E71);
        bus.WriteWord(0x400, 0x4E71);
        var cpu = new Cpu68000(bus);

        // Case 1: T=0 before RTE, stacked SR has T=1 -> RTE does not trace; target instruction traces.
        cpu.SetRegister("SSP", 0x7FA);
        bus.WriteWord(0x7FA, 0x8000); // User, T=1
        bus.WriteLong(0x7FC, 0x0000_0400);
        cpu.SetRegister("SR", 0x2000); // T=0

        Assert.Equal(20, cpu.Step().Cycles);
        Assert.Equal(0x400u, cpu.ProgramCounter);
        Assert.Equal(0x8000L, cpu.GetRegister("SR"));

        Assert.Equal(38, cpu.Step().Cycles); // NOP at 0x400 traces
        Assert.Equal(0x300u, cpu.ProgramCounter);

        // Case 2: T=1 before RTE, stacked SR has T=0 -> RTE still traces once, stacking restored SR and PC.
        cpu.Reset();
        cpu.SetRegister("SSP", 0x7FA);
        bus.WriteWord(0x7FA, 0x0000); // User, T=0
        bus.WriteLong(0x7FC, 0x0000_0400);
        cpu.SetRegister("SR", 0xA000); // Supervisor, T=1

        Assert.Equal(54, cpu.Step().Cycles); // RTE (20) + Trace (34)
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal((ushort)0x0000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0400u, bus.ReadLong(0x7FC));
    }

    [Fact]
    public void TraceMode_Group2TrapsStackTraceOverTrapHandlerWhileGroup1FaultsSuppressTrace()
    {
        // TRAP #0 with T=1 stacks TRAP frame first, then Trace frame pointing to TRAP handler entry.
        var bus = CreateBus(0x4E40, 0x4AFC); // TRAP #0 ; ILLEGAL
        bus.WriteLong(32 * 4, 0x0000_0400); // TRAP #0 handler
        bus.WriteWord(0x400, 0x4E71);
        bus.WriteLong(9 * 4, 0x0000_0300);  // Trace handler
        bus.WriteWord(0x300, 0x4E71);
        bus.WriteLong(4 * 4, 0x0000_0500);  // ILLEGAL handler
        bus.WriteWord(0x500, 0x4E71);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("SR", 0x8000); // User, T=1

        Assert.Equal(68, cpu.Step().Cycles); // TRAP #0 (34) + Trace (34)
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x7F4L, cpu.GetRegister("SSP"));
        // Top of stack: Trace frame (SR=0x2000, PC=0x400).
        Assert.Equal((ushort)0x2000, bus.ReadWord(0x7F4));
        Assert.Equal(0x0000_0400u, bus.ReadLong(0x7F6));
        // Underneath: TRAP #0 frame (SR=0x8000, PC=0x202).
        Assert.Equal((ushort)0x8000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0202u, bus.ReadLong(0x7FC));

        // Group 1 fault (ILLEGAL) with T=1 suppresses Trace and stacks only the ILLEGAL frame.
        cpu.Reset();
        cpu.SetRegister("PC", 0x202);
        cpu.SetRegister("SR", 0x8000); // User, T=1

        Assert.Equal(34, cpu.Step().Cycles);
        Assert.Equal(0x500u, cpu.ProgramCounter);
        Assert.Equal(0x7FAL, cpu.GetRegister("SSP"));
        Assert.Equal((ushort)0x8000, bus.ReadWord(0x7FA));
        Assert.Equal(0x0000_0202u, bus.ReadLong(0x7FC));
    }

    private static TestBus CreateBus(params ushort[] words)
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x0000_0800);
        bus.WriteLong(4, 0x0000_0200);
        for (var i = 0; i < words.Length; i++) bus.WriteWord(0x200 + (uint)(i * 2), words[i]);
        return bus;
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[1 << 20];
        public byte Read(uint address) => _memory[address];
        public void Write(uint address, byte value) => _memory[address] = value;
        public ushort ReadWord(uint address) => (ushort)((Read(address) << 8) | Read(address + 1));
        public uint ReadLong(uint address) => (uint)((ReadWord(address) << 16) | ReadWord(address + 2));
        public void WriteLong(uint address, uint value)
        {
            Write(address, (byte)(value >> 24)); Write(address + 1, (byte)(value >> 16));
            Write(address + 2, (byte)(value >> 8)); Write(address + 3, (byte)value);
        }
        public void WriteWord(uint address, ushort value) { Write(address, (byte)(value >> 8)); Write(address + 1, (byte)value); }
    }
}
