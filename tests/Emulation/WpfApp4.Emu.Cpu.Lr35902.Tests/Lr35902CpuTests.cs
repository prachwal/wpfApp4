using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Lr35902;

namespace WpfApp4.Emu.Tests.Cpu.Lr35902;

public sealed class Lr35902CpuTests
{
    [Fact]
    public void Reset_Uses_Dmg_PostBoot_Register_State()
    {
        var cpu = Create(out _);
        Assert.Equal((uint)0x100, cpu.ProgramCounter);
        Assert.Equal(0x01, cpu.GetRegister("A"));
        Assert.Equal(0xB0, cpu.GetRegister("F"));
        Assert.Equal(0xFFFE, cpu.GetRegister("SP"));
    }

    [Fact]
    public void Arithmetic_And_Immediate_Load_Update_Registers_And_Flags()
    {
        var cpu = Create(out var bus);
        Put(bus, 0x3E, 0x0F, 0xC6, 0x01, 0xCE, 0xF0); // LD A,0F; ADD A,1; ADC A,F0
        Assert.Equal(8, cpu.Step().Cycles);
        Assert.Equal(8, cpu.Step().Cycles);
        Assert.Equal(0x10, cpu.GetRegister("A"));
        Assert.Equal(0x20, cpu.GetRegister("F"));
        Assert.Equal(8, cpu.Step().Cycles);
        Assert.Equal(0x00, cpu.GetRegister("A"));
        Assert.Equal(0x90, cpu.GetRegister("F"));
    }

    [Fact]
    public void Load_Indirect_And_Cb_Bit_Operations_Have_Correct_Cycles()
    {
        var cpu = Create(out var bus);
        Put(bus, 0x21, 0x00, 0xC0, 0x36, 0x81, 0xCB, 0x06, 0xCB, 0x46, 0xCB, 0xC6);
        Assert.Equal(12, cpu.Step().Cycles); // LD HL,C000
        Assert.Equal(12, cpu.Step().Cycles); // LD (HL),81
        Assert.Equal(16, cpu.Step().Cycles); // RLC (HL)
        Assert.Equal(0x03, bus.Memory[0xC000]);
        Assert.Equal(12, cpu.Step().Cycles); // BIT 0,(HL)
        Assert.Equal(0x30, cpu.GetRegister("F"));
        Assert.Equal(16, cpu.Step().Cycles); // SET 0,(HL)
        Assert.Equal(0x03, bus.Memory[0xC000]);
    }

    [Fact]
    public void Ld_Hl_Sp_Plus_Offset_Uses_Sp_Not_Hl()
    {
        var cpu = Create(out var bus);
        Put(bus, 0x31, 0x08, 0xC0, 0x21, 0x34, 0x12, 0xF8, 0xF8); // LD SP,C008; LD HL,1234; LD HL,SP-8
        cpu.Step(); cpu.Step();
        Assert.Equal(12, cpu.Step().Cycles);
        Assert.Equal(0xC000, cpu.GetRegister("HL"));
        Assert.Equal(0xC008, cpu.GetRegister("SP"));
        Assert.Equal(0x30, cpu.GetRegister("F")); // H and C come from the low byte of SP + offset
    }

    [Fact]
    public void Conditional_Jump_Takes_The_NotTaken_Cycle_Count()
    {
        var cpu = Create(out var bus);
        Put(bus, 0xAF, 0xC2, 0x34, 0x12, 0x00); // XOR A -> Z, JP NZ not taken
        Assert.Equal(4, cpu.Step().Cycles);
        Assert.Equal(12, cpu.Step().Cycles);
        Assert.Equal((uint)0x104, cpu.ProgramCounter);
    }

    [Fact]
    public void Call_Ret_And_Push_Pop_Preserve_Stack_Order()
    {
        var cpu = Create(out var bus);
        Put(bus, 0x31, 0x00, 0xC1, 0x01, 0x34, 0x12, 0xC5, 0xD1, 0xCD, 0x10, 0x01, 0x00);
        bus.Memory[0x110] = 0xC9;
        Assert.Equal(12, cpu.Step().Cycles); // LD SP,C100
        Assert.Equal(12, cpu.Step().Cycles); // LD BC,1234
        Assert.Equal(16, cpu.Step().Cycles); // PUSH BC
        Assert.Equal(0xC0FE, cpu.GetRegister("SP"));
        Assert.Equal(12, cpu.Step().Cycles); // POP DE
        Assert.Equal(0x1234, cpu.GetRegister("DE"));
        Assert.Equal(24, cpu.Step().Cycles); // CALL 0110
        Assert.Equal((uint)0x110, cpu.ProgramCounter);
        Assert.Equal(16, cpu.Step().Cycles); // RET
        Assert.Equal((uint)0x10B, cpu.ProgramCounter);
        Assert.Equal(0xC100, cpu.GetRegister("SP"));
    }

    [Fact]
    public void Ei_Enables_Interrupts_After_One_Following_Instruction()
    {
        var cpu = Create(out var bus);
        Put(bus, 0xFB, 0x00, 0x00);
        bus.Memory[0xFFFF] = 1; bus.Memory[0xFF0F] = 1;
        cpu.Step();
        Assert.Equal((uint)0x101, cpu.ProgramCounter);
        cpu.Step();
        Assert.Equal((uint)0x102, cpu.ProgramCounter);
        Assert.Equal(20, cpu.Step().Cycles);
        Assert.Equal((uint)0x40, cpu.ProgramCounter);
        Assert.Equal(0xFFFC, cpu.GetRegister("SP"));
        Assert.Equal(0x00, bus.Memory[0xFF0F]);
    }

    [Fact]
    public void Halt_Bug_Does_Not_Advance_The_Opcode_Fetch_Once()
    {
        var cpu = Create(out var bus);
        Put(bus, 0x76, 0x04, 0x00); // HALT; INC B; NOP
        bus.Memory[0xFFFF] = 1; bus.Memory[0xFF0F] = 1;
        cpu.Step();
        Assert.False(cpu.Halted);
        cpu.Step(); // INC B fetched at 101, PC remains 101
        cpu.Step(); // HALT bug suppresses only one increment, so this fetch reads 101 again
        Assert.Equal(2, cpu.GetRegister("B")); // same byte is read again
        Assert.Equal((uint)0x102, cpu.ProgramCounter);
    }

    [Fact]
    public void Snapshot_RoundTrips_And_Rejects_Wrong_Cpu()
    {
        var cpu = Create(out _);
        cpu.SetRegister("AF", 0x123F);
        cpu.Step();
        var snapshot = cpu.Capture();
        var restored = Create(out _);
        restored.Restore(snapshot);
        Assert.Equal(cpu.GetRegister("AF"), restored.GetRegister("AF"));
        Assert.Equal(cpu.ProgramCounter, restored.ProgramCounter);
        Assert.Equal(cpu.TotalCycles, restored.TotalCycles);
        Assert.Throws<ArgumentException>(() => restored.Restore(snapshot with { CpuName = "other" }));
    }

    [Fact]
    public void Stack_Accesses_Follow_Internal_Wait_Cycles()
    {
        var bus = new FlatBus();
        int elapsed = 0;
        var cpu = new Lr35902Cpu(bus, cycles => elapsed += cycles);
        cpu.Reset();
        Put(bus, 0xC5, 0xCD, 0x10, 0x01); // PUSH BC; CALL $0110
        var writes = new List<int>();
        bus.OnWrite = address => { if (address is 0xFFFC or 0xFFFD or 0xFFFA or 0xFFFB) writes.Add(elapsed); };
        Assert.Equal(16, cpu.Step().Cycles);
        Assert.Equal(24, cpu.Step().Cycles);
        Assert.Equal([12, 16, 36, 40], writes);
    }

    [Fact]
    public void Interrupt_Writes_Stack_After_Two_Wait_Cycles()
    {
        var bus = new FlatBus();
        int elapsed = 0;
        var cpu = new Lr35902Cpu(bus, cycles => elapsed += cycles);
        cpu.Reset();
        Put(bus, 0xFB, 0x00);
        cpu.Step(); cpu.Step();
        bus.Memory[0xFFFF] = 1; bus.Memory[0xFF0F] = 1;
        elapsed = 0;
        var writes = new List<int>();
        bus.OnWrite = address => { if (address is 0xFFFC or 0xFFFD) writes.Add(elapsed); };
        Assert.Equal(20, cpu.Step().Cycles);
        Assert.Equal([12, 16], writes);
        Assert.Equal(20, elapsed);
    }

    [Fact]
    public void DmgPpuWritesUseRegisterSpecificBusPhases()
    {
        static List<(int Cycle, byte Value)> Trace(byte register)
        {
            FlatBus bus = new();
            int elapsed = 0;
            Lr35902Cpu cpu = new(bus, cycles => elapsed += cycles, isDmg: true);
            cpu.Reset();
            Put(bus, 0x3E, 0x12, 0xE0, register); // LD A,$12; LDH ($FF00+n),A
            bus.Memory[0xFF00 + register] = 0xE4;
            List<(int, byte)> writes = [];
            bus.OnWriteValue = (address, value) =>
            {
                if (address == 0xFF00u + register) writes.Add((elapsed, value));
            };
            cpu.Step();
            cpu.Step();
            Assert.Equal(20, elapsed);
            return writes;
        }

        Assert.Equal((16, (byte)0x12), Assert.Single(Trace(0x40)));
        Assert.Equal((16, (byte)0x12), Assert.Single(Trace(0x42)));
        Assert.Equal((17, (byte)0x12), Assert.Single(Trace(0x43)));
        Assert.Collection(Trace(0x47),
            write => Assert.Equal((13, (byte)0xF6), write),
            write => Assert.Equal((14, (byte)0x12), write));
    }

    [Fact]
    public void CgbPaletteWritesRespectRevisionAndSpeed()
    {
        static int WriteCycle(bool revisionC, bool doubleSpeed)
        {
            FlatBus bus = new();
            int elapsed = 0, writeCycle = -1;
            Lr35902Cpu cpu = new(bus, cycles => elapsed += cycles,
                cgbRevisionC: revisionC, doubleSpeed: () => doubleSpeed);
            cpu.Reset();
            Put(bus, 0x3E, 0x12, 0xE0, 0x47);
            bus.OnWrite = address => { if (address == 0xFF47) writeCycle = elapsed; };
            cpu.Step();
            cpu.Step();
            Assert.Equal(20, elapsed);
            return writeCycle;
        }

        Assert.Equal(14, WriteCycle(revisionC: true, doubleSpeed: false));
        Assert.Equal(13, WriteCycle(revisionC: false, doubleSpeed: false));
        Assert.Equal(16, WriteCycle(revisionC: false, doubleSpeed: true));
    }

    [Fact]
    public void ReadsOccurAtTheStartOfTheirMachineCycles()
    {
        FlatBus bus = new();
        int elapsed = 0;
        Lr35902Cpu cpu = new(bus, cycles => elapsed += cycles);
        cpu.Reset();
        Put(bus, 0x3E, 0x55, 0xEA, 0x00, 0xC0);
        List<int> reads = [];
        bus.OnRead = address => { if (address is >= 0x100 and <= 0x104) reads.Add(elapsed); };
        cpu.Step();
        cpu.Step();
        Assert.Equal([0, 4, 8, 12, 16], reads);
        Assert.Equal(24, elapsed);
    }

    [Fact]
    public void CycleCallbackAdvancesDevicesForAllInstructionCycles()
    {
        var bus = new FlatBus();
        var advanced = 0;
        var cpu = new Lr35902Cpu(bus, cycles => advanced += cycles);
        cpu.Reset();
        Put(bus, 0x3E, 0x55, 0xEA, 0x00, 0xC0); // LD A,$55; LD ($C000),A

        Assert.Equal(8, cpu.Step().Cycles);
        Assert.Equal(8, advanced);
        Assert.Equal(16, cpu.Step().Cycles);
        Assert.Equal(24, advanced);
        Assert.Equal(0x55, bus.Memory[0xC000]);
    }

    private static Lr35902Cpu Create(out FlatBus bus)
    {
        bus = new FlatBus();
        var cpu = new Lr35902Cpu(bus);
        cpu.Reset();
        return cpu;
    }

    private static void Put(FlatBus bus, params byte[] bytes) => bytes.CopyTo(bus.Memory, 0x100);

    private sealed class FlatBus : IBus
    {
        public byte[] Memory { get; } = new byte[65536];
        public Action<uint>? OnWrite { get; set; }
        public Action<uint>? OnRead { get; set; }
        public Action<uint, byte>? OnWriteValue { get; set; }
        public byte Read(uint address)
        {
            OnRead?.Invoke(address);
            return Memory[address & 0xFFFF];
        }
        public void Write(uint address, byte value)
        {
            OnWrite?.Invoke(address);
            OnWriteValue?.Invoke(address, value);
            Memory[address & 0xFFFF] = value;
        }
    }
}
