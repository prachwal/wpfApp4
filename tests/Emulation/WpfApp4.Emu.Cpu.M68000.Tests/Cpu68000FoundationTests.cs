using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68000.Tests;

public sealed class Cpu68000FoundationTests
{
    [Fact]
    public void ResetLoadsBigEndianStackAndProgramVectors()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x00001000);
        bus.WriteLong(4, 0x00000200);
        var cpu = new Cpu68000(bus);
        Assert.Equal(0x200u, cpu.ProgramCounter);
        Assert.Equal(0x1000L, cpu.GetRegister("SSP"));
        Assert.Equal(0x2700L, cpu.GetRegister("SR"));
    }

    [Fact]
    public void StepExecutesPrefetchedNopAndSnapshotRestoresState()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x4E; bus.Memory[0x201] = 0x71;
        var cpu = new Cpu68000(bus);
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x202u, cpu.ProgramCounter);
        var snapshot = cpu.Capture();
        cpu.SetRegister("D0", 123);
        cpu.Restore(snapshot);
        Assert.Equal(0, cpu.GetRegister("D0"));
        Assert.Equal(0x202u, cpu.ProgramCounter);
    }

    [Fact]
    public void MoveqAndMoveUpdateDataAndConditionCodes()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x70; bus.Memory[0x201] = 0xFF; // MOVEQ #-1,D0
        bus.Memory[0x202] = 0x22; bus.Memory[0x203] = 0x00; // MOVE.L D0,D1
        var cpu = new Cpu68000(bus);

        cpu.Step(); cpu.Step();

        Assert.Equal(uint.MaxValue, cpu.GetRegister("D0"));
        Assert.Equal(uint.MaxValue, cpu.GetRegister("D1"));
        Assert.Equal(8L, cpu.GetRegister("CCR") & 8);
    }

    [Fact]
    public void BranchAndRtsFlushPrefetchQueue()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.Memory[0x200] = 0x60; bus.Memory[0x201] = 0x02; // BRA.S $204
        bus.Memory[0x202] = 0x70; bus.Memory[0x203] = 0x11;
        bus.Memory[0x204] = 0x70; bus.Memory[0x205] = 0x22;
        var cpu = new Cpu68000(bus);

        cpu.Step(); cpu.Step();

        Assert.Equal(0x22L, cpu.GetRegister("D0"));
        Assert.Equal(0x206u, cpu.ProgramCounter);
    }

    [Fact]
    public void AddressErrorBuildsGroupZeroFrameAndKeepsSupervisorMode()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.WriteLong(12, 0x300);
        var cpu = new Cpu68000(bus);

        cpu.RaiseAddressError(0x1235, true);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x0FF2L, cpu.GetRegister("SP"));
        Assert.Equal(0x2700L, cpu.GetRegister("SR"));
        Assert.Equal(0x0005, (bus.Memory[0x0FF2] << 8) | bus.Memory[0x0FF3]);
        Assert.Equal(0x00001235u, (uint)(bus.Memory[0x0FF4] << 24 | bus.Memory[0x0FF5] << 16 | bus.Memory[0x0FF6] << 8 | bus.Memory[0x0FF7]));
    }

    [Fact]
    public void BusErrorFramePreservesAddressDirectionAndFunctionCode()
    {
        var bus = new FaultBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.WriteLong(8, 0x300);
        var cpu = new Cpu68000(bus);

        bus.FaultNextAccess = true;
        _ = cpu.ReadByte(0x123456, M68kFunctionCode.UserData);

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x0FF2L, cpu.GetRegister("SP"));
        Assert.Equal(0x00123456u, ReadLong(bus.Memory, 0x0FF4));
        Assert.Equal((byte)0x11, bus.Memory[0x0FF3]); // read cycle, User Data FC

        bus.WriteLong(8, 0x300);
        cpu.Reset();
        bus.FaultNextAccess = true;
        cpu.WriteByte(0x654321, 0xAA, M68kFunctionCode.UserProgram);

        Assert.Equal(0x00654321u, ReadLong(bus.Memory, 0x0FF4));
        Assert.Equal((byte)0x02, bus.Memory[0x0FF3]); // write cycle, User Program FC
    }

    /// <summary>
    /// A faulted push in user mode leaves A7 on the group-0 frame: the frame was written through the supervisor A7, so
    /// rolling the pre-decrement back (as the core does for the other address registers, so that a retry re-reads the
    /// same address) would hand the handler a stack pointer that still points at the page that just faulted. The user
    /// stack pointer keeps the hardware value, which is already incremented or decremented for the failed cycle.
    /// </summary>
    [Fact]
    public void FaultedUserPushLeavesSupervisorA7OnTheFrame()
    {
        var bus = new FaultBus();
        bus.WriteLong(0, 0x0000_1000); // initial SSP
        bus.WriteLong(4, 0x0000_0200); // reset PC
        bus.WriteLong(8, 0x0000_0300); // bus-error vector
        bus.WriteWord(0x200, 0x207C); bus.WriteWord(0x202, 0x0000); bus.WriteWord(0x204, 0x8004); // MOVE.L #$00008004,A0
        bus.WriteWord(0x206, 0x4E60);                                                          // MOVE.L A0,USP
        bus.WriteWord(0x208, 0x46FC); bus.WriteWord(0x20A, 0x0000);                             // MOVE #$0000,SR
        bus.WriteWord(0x20C, 0x2F3C); bus.WriteWord(0x20E, 0x1111); bus.WriteWord(0x210, 0x1111); // MOVE.L #$11111111,-(A7)
        var cpu = new Cpu68000(bus);

        for (var step = 0; step < 3; step++) Assert.True(cpu.Step().Cycles > 0);
        Assert.Equal(0x8004L, cpu.GetRegister("USP"));
        bus.FaultNextAccess = true;
        _ = cpu.Step();

        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(0x0FF2L, cpu.GetRegister("SSP"));
        Assert.Equal(0x0FF2L, cpu.GetRegister("SP"));
        Assert.Equal(0x8000L, cpu.GetRegister("USP"));
        Assert.Equal(0x2F21, (bus.Memory[0x0FF2] << 8) | bus.Memory[0x0FF3]); // write cycle, user data FC
        Assert.Equal(0x0000_8002u, ReadLong(bus.Memory, 0x0FF4)); // a long store writes its low word first
        Assert.Equal(0x2F3C, (bus.Memory[0x0FF8] << 8) | bus.Memory[0x0FF9]);
        Assert.Equal(0x0000, (bus.Memory[0x0FFA] << 8) | bus.Memory[0x0FFB]); // the interrupted user SR
    }

    [Fact]
    public void MaskedInterruptWaitsThenAcknowledgesVectorAndWakesStop()
    {
        var bus = new FaultBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.WriteLong(0x64, 0x300); // level 1 autovector
        bus.WriteWord(0x200, 0x4E72); // STOP #$2000
        bus.WriteWord(0x202, 0x2100);
        bus.WriteWord(0x204, 0x4E71); // next instruction
        var cpu = new Cpu68000(bus);

        Assert.Equal(4, cpu.Step().Cycles);
        Assert.True(cpu.Halted);
        Assert.Equal(0x204u, cpu.ProgramCounter);
        cpu.SetInterruptLevel(1);
        Assert.Equal(4, cpu.Step().Cycles); // STOP still advances clocks while masked

        cpu.SetRegister("SR", 0x2000); // level 1 is now unmasked
        var result = cpu.Step();

        Assert.Equal(44, result.Cycles);
        Assert.False(cpu.Halted);
        Assert.Equal(0x300u, cpu.ProgramCounter);
        Assert.Equal(1, bus.LastAcknowledgedLevel);
        Assert.Equal(0x2100L, cpu.GetRegister("SR"));
        Assert.Equal(0x204u, ReadLong(bus.Memory, 0x0FFC));
    }

    [Fact]
    public void PrefetchQueue_SelfModifyingWriteUsesPrefetchedOpcodeUntilControlFlowRefill()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        // 0x200: MOVE.W #$7055,($0206).W  (writes MOVEQ #$55,D0 over 0x206)
        // 0x206: MOVEQ #$2A,D0            (already in prefetch IRC/IRD when write completes)
        // 0x208: BRA.S $0206              (flushes prefetch and fetches the newly written MOVEQ #$55,D0)
        bus.Memory[0x200] = 0x31; bus.Memory[0x201] = 0xFC;
        bus.Memory[0x202] = 0x70; bus.Memory[0x203] = 0x55;
        bus.Memory[0x204] = 0x02; bus.Memory[0x205] = 0x06;
        bus.Memory[0x206] = 0x70; bus.Memory[0x207] = 0x2A;
        bus.Memory[0x208] = 0x60; bus.Memory[0x209] = 0xFC;
        var cpu = new Cpu68000(bus);

        cpu.Step(); // MOVE.W writes 0x7055 to 0x206 after 0x206 was prefetched
        cpu.Step(); // executes prefetched MOVEQ #$2A,D0
        Assert.Equal(0x2AL, cpu.GetRegister("D0"));

        cpu.Step(); // BRA.S $206 refills IRC/IRD from 0x206
        cpu.Step(); // executes newly written MOVEQ #$55,D0
        Assert.Equal(0x55L, cpu.GetRegister("D0"));
    }

    [Fact]
    public void SetRegisterPcAndLegacySnapshotInvalidateAndRefillPrefetchCleanly()
    {
        var bus = new TestBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        var cpu = new Cpu68000(bus);

        // SetRegister("PC", ...) followed by writing memory before Step() must execute the new instruction.
        cpu.SetRegister("PC", 0x300);
        bus.Memory[0x300] = 0x70; bus.Memory[0x301] = 0x4D; // MOVEQ #$4D,D0
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x4DL, cpu.GetRegister("D0"));

        // Legacy 97-byte CpuSnapshot (without trailing _prefetchValid byte) restores and refills cleanly.
        var full = cpu.Capture();
        Assert.Equal(98, full.State.Length);
        var legacy = new CpuSnapshot(full.CpuName, full.FormatVersion, full.State[..97]);
        bus.Memory[0x302] = 0x72; bus.Memory[0x303] = 0x11; // MOVEQ #$11,D1
        cpu.SetRegister("D0", 0);
        cpu.Restore(legacy);
        Assert.Equal(0x4DL, cpu.GetRegister("D0"));
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(0x11L, cpu.GetRegister("D1"));
    }

    [Fact]
    public void Stop_DoesNotReadPastImmediateAndCanDropToUserMode()
    {
        var bus = new FaultBus();
        bus.WriteLong(0, 0x1000);
        bus.WriteLong(4, 0x200);
        bus.WriteLong(8, 0x300); // Bus Error vector if a spurious read occurs
        bus.WriteWord(0x200, 0x4E72); // STOP #$0000 (drops S=0 while halting)
        bus.WriteWord(0x202, 0x0000);
        bus.WriteWord(0x204, 0x4E71);
        var cpu = new Cpu68000(bus);
        cpu.SetRegister("USP", 0x2000);

        bus.FaultNextAccess = true; // Would fault if STOP read 0x204 or 0x206
        var result = cpu.Step();

        Assert.Equal(4, result.Cycles);
        Assert.True(result.Halted);
        Assert.Equal(0x204u, cpu.ProgramCounter);
        Assert.Equal(0x0000L, cpu.GetRegister("SR"));
        Assert.Equal(0x2000L, cpu.GetRegister("A7"));
        Assert.True(bus.FaultNextAccess); // No bus access happened during STOP execution
    }

    private static uint ReadLong(byte[] memory, int address) =>
        (uint)(memory[address] << 24 | memory[address + 1] << 16 | memory[address + 2] << 8 | memory[address + 3]);

    private sealed class FaultBus : IM68kBus
    {
        public readonly byte[] Memory = new byte[1 << 24];
        public bool FaultNextAccess;
        public int LastAcknowledgedLevel;
        private bool _busError;

        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte ReadByte(uint address, M68kFunctionCode functionCode)
        {
            if (FaultNextAccess) { FaultNextAccess = false; _busError = true; return 0; }
            return Memory[address];
        }
        public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
        {
            if (FaultNextAccess) { FaultNextAccess = false; _busError = true; return; }
            Memory[address] = value;
        }
        public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode) => (ushort)((Memory[address] << 8) | Memory[address + 1]);
        public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode) { WriteByte(address, (byte)(value >> 8), functionCode); WriteByte(address + 1, (byte)value, functionCode); }
        public byte AcknowledgeInterrupt(int level) { LastAcknowledgedLevel = level; return 0xFF; }
        public bool ConsumeBusError() { var pending = _busError; _busError = false; return pending; }
        public void WriteLong(int address, uint value)
        { WriteWord((uint)address, (ushort)(value >> 16)); WriteWord((uint)address + 2, (ushort)value); }
        public void WriteWord(uint address, ushort value) { Memory[address] = (byte)(value >> 8); Memory[address + 1] = (byte)value; }
    }

    private sealed class TestBus : IBus
    {
        public readonly byte[] Memory = new byte[1 << 20];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public void WriteLong(int address, uint value)
        {
            Memory[address] = (byte)(value >> 24); Memory[address + 1] = (byte)(value >> 16);
            Memory[address + 2] = (byte)(value >> 8); Memory[address + 3] = (byte)value;
        }
    }
}
