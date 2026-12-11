using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8080;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>Rejestry, transfery, ALU i stos nowego rdzenia; oczekiwane wartości jak w Cpu8080Tests, plus test różnicowy z Cpu8080.</summary>
public sealed class Intel8080AluTests
{
    [Fact]
    public void MovMviLxi_ShouldLoadRegisters()
    {
        var (cpu, _) = Create([0x01, 0x34, 0x12, 0x06, 0xA5, 0x78]);
        cpu.Step(); cpu.Step(); cpu.Step();
        Assert.Equal(0xA5, cpu.GetRegister("B")); Assert.Equal(0x34, cpu.GetRegister("C"));
        Assert.Equal(0xA5, cpu.GetRegister("A"));
        Assert.Equal(6, cpu.GetRegister("PC"));
    }

    [Fact]
    public void AddAdc_ShouldSetAuxiliaryCarry()
    {
        var (cpu, _) = Create([0xC6, 0x0F, 0xCE, 0x01]);
        cpu.SetRegister("A", 0); cpu.Step(); cpu.SetRegister("A", 0x0F); cpu.Step();
        Assert.Equal(0x10, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("AC"));
    }

    [Fact]
    public void Daa_ShouldAdjustBcd()
    {
        var (cpu, _) = Create([0x27]); cpu.SetRegister("A", 0x9B); cpu.Step();
        Assert.Equal(0x01, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
    }

    [Fact]
    public void PushPopPsw_ShouldRoundTripFlags()
    {
        var (cpu, _) = Create([0xF5, 0xF1]); cpu.SetRegister("SP", 0x200); cpu.SetRegister("A", 0xA5); cpu.SetRegister("F", 0xD7);
        cpu.Step(); cpu.SetRegister("A", 0); cpu.SetRegister("F", 0); cpu.Step();
        Assert.Equal(0xA5, cpu.GetRegister("A")); Assert.Equal(0xD7, cpu.GetRegister("F"));
    }

    [Theory]
    [InlineData(0x01, 10)] [InlineData(0x06, 7)] [InlineData(0x36, 10)] [InlineData(0x40, 5)]
    [InlineData(0x46, 7)] [InlineData(0x70, 7)] [InlineData(0x80, 4)] [InlineData(0x86, 7)]
    [InlineData(0xC6, 7)] [InlineData(0xC5, 11)] [InlineData(0xC1, 10)] [InlineData(0xE3, 18)]
    [InlineData(0xE9, 5)] [InlineData(0xF5, 11)] [InlineData(0xF9, 5)] [InlineData(0x27, 4)]
    [InlineData(0x22, 16)] [InlineData(0x2A, 16)] [InlineData(0x32, 13)] [InlineData(0x3A, 13)]
    [InlineData(0x03, 5)] [InlineData(0x09, 10)] [InlineData(0x34, 10)] [InlineData(0x04, 5)]
    public void Cycles_ShouldMatchDocumentedTable(byte opcode, int expected)
    {
        var (cpu, _) = Create([opcode, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        Assert.Equal(expected, cpu.Step().Cycles);
    }

    [Fact]
    public void EveryRegisteredOpcode_ShouldConsumeTheSameCyclesAsCpu8080()
    {
        for (var opcode = 0; opcode < 256; opcode++)
        {
            if (!InScope((byte)opcode)) continue;
            var (cpu, _) = Create([(byte)opcode, 0x00, 0x30]); cpu.SetRegister("SP", 0x200);
            Assert.Equal(Cpu8080.BaseCycles((byte)opcode), cpu.Step().Cycles);
        }
    }

    [Fact]
    public void OpcodeCycleTable_ShouldEqualCpu8080Table()
    {
        var table = new Intel8080Config().OpcodeCycles;
        for (var opcode = 0; opcode < 256; opcode++)
            Assert.Equal(Cpu8080.BaseCycles((byte)opcode), table[opcode]);
    }

    [Fact]
    public void SubCmp_ShouldSetFlagsLikeCpu8080()
    {
        var (cpu, _) = Create([0xD6, 0x01, 0xFE, 0x0F]);
        cpu.SetRegister("A", 0x00); cpu.Step(); // 0 - 1
        Assert.Equal(0xFF, cpu.GetRegister("A"));
        Assert.Equal(1, cpu.GetRegister("CY")); Assert.Equal(1, cpu.GetRegister("S")); Assert.Equal(0, cpu.GetRegister("Z"));
        Assert.Equal(1, cpu.GetRegister("P")); Assert.Equal(0, cpu.GetRegister("AC"));
        cpu.SetRegister("A", 0x0F); cpu.Step(); // CMP nie zmienia A
        Assert.Equal(0x0F, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("Z")); Assert.Equal(1, cpu.GetRegister("AC"));
        Assert.Equal(0, cpu.GetRegister("CY"));
    }

    [Fact]
    public void Sbb_ShouldSubtractCarry()
    {
        var (cpu, _) = Create([0xDE, 0x01]);
        cpu.SetRegister("A", 0x05); cpu.SetRegister("CY", 1); cpu.Step();
        Assert.Equal(0x03, cpu.GetRegister("A")); Assert.Equal(0, cpu.GetRegister("CY"));
    }

    [Fact]
    public void LogicalOps_ShouldClearCarry_AndAnaSetsAuxiliaryCarryFromBit3()
    {
        var (cpu, _) = Create([0xE6, 0x08, 0xEE, 0xFF, 0xF6, 0x00]);
        cpu.SetRegister("A", 0x0C); cpu.SetRegister("CY", 1); cpu.Step(); // ANI 08
        Assert.Equal(0x08, cpu.GetRegister("A")); Assert.Equal(0, cpu.GetRegister("CY")); Assert.Equal(1, cpu.GetRegister("AC"));
        cpu.Step(); // XRI FF
        Assert.Equal(0xF7, cpu.GetRegister("A")); Assert.Equal(0, cpu.GetRegister("AC"));
        cpu.Step(); // ORI 00
        Assert.Equal(0xF7, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("S"));
    }

    [Fact]
    public void InrDcr_ShouldPreserveCarry_AndSetAuxiliaryCarry()
    {
        var (cpu, _) = Create([0x3C, 0x3D]);
        cpu.SetRegister("A", 0x0F); cpu.SetRegister("CY", 1); cpu.Step(); // INR A
        Assert.Equal(0x10, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("AC")); Assert.Equal(1, cpu.GetRegister("CY"));
        cpu.Step(); // DCR A: 0x10 -> 0x0F, dolna tetrada 15 => brak AC (8080: AC = (wynik & 15) != 15)
        Assert.Equal(0x0F, cpu.GetRegister("A")); Assert.Equal(0, cpu.GetRegister("AC")); Assert.Equal(1, cpu.GetRegister("CY"));
    }

    [Fact]
    public void Dad_ShouldOnlyChangeCarry()
    {
        var (cpu, _) = Create([0x09]);
        cpu.SetRegister("H", 0xFF); cpu.SetRegister("L", 0xFF); cpu.SetRegister("B", 0); cpu.SetRegister("C", 1);
        cpu.SetRegister("F", 0xC4); // S Z P
        cpu.Step();
        Assert.Equal(0, cpu.GetRegister("H")); Assert.Equal(0, cpu.GetRegister("L"));
        Assert.Equal(1, cpu.GetRegister("CY")); Assert.Equal(1, cpu.GetRegister("Z")); Assert.Equal(1, cpu.GetRegister("S"));
    }

    [Fact]
    public void InxDcx_ShouldWrapAndNotTouchFlags()
    {
        var (cpu, _) = Create([0x03, 0x1B, 0x33]);
        cpu.SetRegister("B", 0xFF); cpu.SetRegister("C", 0xFF); cpu.SetRegister("F", 0x00);
        cpu.SetRegister("D", 0); cpu.SetRegister("E", 0); cpu.SetRegister("SP", 0xFFFF);
        cpu.Step(); cpu.Step(); cpu.Step();
        Assert.Equal(0, cpu.GetRegister("B")); Assert.Equal(0, cpu.GetRegister("C"));
        Assert.Equal(0xFF, cpu.GetRegister("D")); Assert.Equal(0xFF, cpu.GetRegister("E"));
        Assert.Equal(0, cpu.GetRegister("SP"));
        Assert.Equal(0x02, cpu.GetRegister("F"));
    }

    [Fact]
    public void Rotates_ShouldOnlyChangeCarryAndA()
    {
        var (cpu, _) = Create([0x07, 0x0F, 0x17, 0x1F]);
        cpu.SetRegister("A", 0x81); cpu.Step(); // RLC
        Assert.Equal(0x03, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
        cpu.Step(); // RRC
        Assert.Equal(0x81, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
        cpu.Step(); // RAL: 0x81 z CY=1 -> 0x03, CY=1
        Assert.Equal(0x03, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
        cpu.Step(); // RAR: 0x03 z CY=1 -> 0x81, CY=1
        Assert.Equal(0x81, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
    }

    [Fact]
    public void CmaStcCmc_ShouldBehave()
    {
        var (cpu, _) = Create([0x2F, 0x37, 0x3F]);
        cpu.SetRegister("A", 0x55); cpu.SetRegister("F", 0); cpu.Step();
        Assert.Equal(0xAA, cpu.GetRegister("A")); Assert.Equal(0x02, cpu.GetRegister("F"));
        cpu.Step(); Assert.Equal(1, cpu.GetRegister("CY"));
        cpu.Step(); Assert.Equal(0, cpu.GetRegister("CY"));
    }

    [Fact]
    public void MemoryTransfers_ShouldUseHlBcDeAndDirectAddresses()
    {
        var (cpu, bus) = Create([0x36, 0x77, 0x7E, 0x32, 0x00, 0x30, 0x3A, 0x00, 0x30, 0x02, 0x1A, 0x22, 0x10, 0x30, 0x2A, 0x10, 0x30]);
        cpu.SetRegister("H", 0x20); cpu.SetRegister("L", 0x00);
        cpu.SetRegister("B", 0x31); cpu.SetRegister("C", 0x00); cpu.SetRegister("D", 0x31); cpu.SetRegister("E", 0x00);
        cpu.Step(); Assert.Equal(0x77, bus.Memory[0x2000]);        // MVI M
        cpu.Step(); Assert.Equal(0x77, cpu.GetRegister("A"));     // MOV A,M
        cpu.Step(); Assert.Equal(0x77, bus.Memory[0x3000]);        // STA
        cpu.SetRegister("A", 0); cpu.Step(); Assert.Equal(0x77, cpu.GetRegister("A")); // LDA
        cpu.Step(); Assert.Equal(0x77, bus.Memory[0x3100]);        // STAX B
        cpu.SetRegister("A", 0); cpu.Step(); Assert.Equal(0x77, cpu.GetRegister("A")); // LDAX D
        cpu.Step(); Assert.Equal(0x00, bus.Memory[0x3010]); Assert.Equal(0x20, bus.Memory[0x3011]); // SHLD
        cpu.SetRegister("H", 0); cpu.SetRegister("L", 0); cpu.Step();
        Assert.Equal(0x20, cpu.GetRegister("H")); Assert.Equal(0x00, cpu.GetRegister("L")); // LHLD
    }

    [Fact]
    public void XchgXthlSphlPchl_ShouldMovePairs()
    {
        var (cpu, bus) = Create([0xEB, 0xE3, 0xF9, 0xE9]);
        cpu.SetRegister("D", 0x11); cpu.SetRegister("E", 0x22); cpu.SetRegister("H", 0x33); cpu.SetRegister("L", 0x44);
        cpu.SetRegister("SP", 0x200); bus.Memory[0x200] = 0xAA; bus.Memory[0x201] = 0xBB;
        cpu.Step(); // XCHG
        Assert.Equal(0x11, cpu.GetRegister("H")); Assert.Equal(0x22, cpu.GetRegister("L"));
        Assert.Equal(0x33, cpu.GetRegister("D")); Assert.Equal(0x44, cpu.GetRegister("E"));
        cpu.Step(); // XTHL
        Assert.Equal(0xBB, cpu.GetRegister("H")); Assert.Equal(0xAA, cpu.GetRegister("L"));
        Assert.Equal(0x22, bus.Memory[0x200]); Assert.Equal(0x11, bus.Memory[0x201]);
        cpu.Step(); // SPHL
        Assert.Equal(0xBBAA, cpu.GetRegister("SP"));
        cpu.Step(); // PCHL
        Assert.Equal(0xBBAA, cpu.GetRegister("PC"));
    }

    [Fact]
    public void PushPop_ShouldUseBigEndianStackLayout()
    {
        var (cpu, bus) = Create([0xC5, 0xD1]);
        cpu.SetRegister("SP", 0x200); cpu.SetRegister("B", 0x12); cpu.SetRegister("C", 0x34);
        cpu.Step();
        Assert.Equal(0x1FE, cpu.GetRegister("SP")); Assert.Equal(0x34, bus.Memory[0x1FE]); Assert.Equal(0x12, bus.Memory[0x1FF]);
        cpu.Step();
        Assert.Equal(0x200, cpu.GetRegister("SP")); Assert.Equal(0x12, cpu.GetRegister("D")); Assert.Equal(0x34, cpu.GetRegister("E"));
    }

    [Fact]
    public void PopPsw_ShouldNormalizeFlags()
    {
        var (cpu, bus) = Create([0xF1]);
        cpu.SetRegister("SP", 0x200); bus.Memory[0x200] = 0xFF; bus.Memory[0x201] = 0x12;
        cpu.Step();
        Assert.Equal(0xD7, cpu.GetRegister("F")); Assert.Equal(0x12, cpu.GetRegister("A"));
    }

    [Fact]
    public void ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF()
    {
        var (cpu, bus) = Create([0x3C]);
        bus.Memory[0xFFFF] = 0x3C;
        cpu.SetRegister("PC", 0xFFFF);
        cpu.Step();
        Assert.Equal(0, cpu.GetRegister("PC"));
    }

    [Fact]
    public void NameAndRegisters_ShouldMatchCpu8080()
    {
        var (cpu, _) = Create([0x3C, 0x3C]);
        var reference = new Cpu8080(new Ram(), new NoPorts());
        Assert.Equal(reference.Name, cpu.Name);
        Assert.Equal(reference.Registers.Select(r => (r.Name, r.Bits, r.Value)), cpu.Registers.Select(r => (r.Name, r.Bits, r.Value)));
        cpu.Step();
        Assert.Equal(1, cpu.Registers[0].Value);
        cpu.Step();
        Assert.Equal(2, cpu.Registers[0].Value);
        Assert.Equal(2, cpu.Registers[8].Value); // PC
    }

    [Fact]
    public void SetRegister_ShouldNormalizeFlagsAndRejectUnknownNames()
    {
        var (cpu, _) = Create([]);
        cpu.SetRegister("F", 0xFF);
        Assert.Equal(0xD7, cpu.GetRegister("F"));
        cpu.SetRegister("Z", 0);
        Assert.Equal(0x97, cpu.GetRegister("F"));
        Assert.Throws<ArgumentException>(() => cpu.GetRegister("Q"));
        Assert.Throws<ArgumentException>(() => cpu.SetRegister("Q", 1));
    }

    [Fact]
    public void Reset_ShouldClearRegistersAndFlags()
    {
        var (cpu, _) = Create([0x3C]);
        cpu.SetRegister("SP", 0x1234); cpu.Step();
        cpu.Reset();
        Assert.Equal(0, cpu.GetRegister("A")); Assert.Equal(0, cpu.GetRegister("SP"));
        Assert.Equal(0, cpu.GetRegister("PC")); Assert.Equal(0x02, cpu.GetRegister("F"));
        Assert.Equal(0, cpu.TotalCycles);
    }

    [Fact]
    public void CaptureRestore_ShouldRoundTripRegisters()
    {
        var (cpu, _) = Create([0x3C, 0x3C]);
        cpu.SetRegister("B", 0x12); cpu.SetRegister("SP", 0xBEEF); cpu.SetRegister("F", 0xD7);
        cpu.Step();
        var snapshot = cpu.Capture();

        var (other, _) = Create([]);
        other.Restore(snapshot);

        foreach (var name in new[] { "A", "B", "C", "D", "E", "H", "L", "SP", "PC", "F" })
            Assert.Equal(cpu.GetRegister(name), other.GetRegister(name));
        Assert.Equal(cpu.TotalCycles, other.TotalCycles);
    }

    [Fact]
    public void Step_ShouldNotAllocate()
    {
        // Mieszanka: MOV, ALU, INR, PUSH/POP, DAA, rotacje, LDA/STA, DAD.
        byte[] loop = [0x78, 0x80, 0x3C, 0x05, 0xC5, 0xC1, 0x27, 0x07, 0x32, 0x00, 0x30, 0x3A, 0x00, 0x30, 0x09, 0xEB, 0x4F, 0xA9, 0xB8, 0xE3];
        var (cpu, bus) = Create(loop);
        cpu.SetRegister("SP", 0x8000);
        for (var i = 0; i < 100_000; i++) { if (cpu.GetRegister("PC") >= loop.Length) cpu.SetRegister("PC", 0); cpu.Step(); }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200_000; i++)
        {
            if (cpu.ProgramCounter >= (uint)loop.Length) cpu.SetRegister("PC", 0);
            cpu.Step();
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(cpu.TotalCycles > 0);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void RandomPrograms_ShouldMatchCpu8080_StepByStep()
    {
        var random = new Random(8080);
        for (var run = 0; run < 20; run++)
        {
            var busA = new Ram(); var busB = new Ram();
            random.NextBytes(busA.Memory); busA.Memory.CopyTo(busB.Memory, 0);
            var cpu = new Intel8080Cpu(busA, new NoPorts());
            var reference = new Cpu8080(busB, new NoPorts());
            foreach (var name in new[] { "A", "B", "C", "D", "E", "H", "L", "SP", "F" })
            {
                var value = random.Next(0x10000);
                cpu.SetRegister(name, value); reference.SetRegister(name, value);
            }

            for (var step = 0; step < 20_000; step++)
            {
                // Opkody poza zakresem zadania (skoki, I/O, przerwania) pomijamy przeskokiem PC w obu rdzeniach.
                while (!InScope(busA.Memory[(int)cpu.ProgramCounter]))
                {
                    var pc = random.Next(0x10000);
                    cpu.SetRegister("PC", pc); reference.SetRegister("PC", pc);
                }

                var expected = reference.Step();
                var actual = cpu.Step();

                Assert.Equal(expected.Cycles, actual.Cycles);
                foreach (var name in new[] { "A", "B", "C", "D", "E", "H", "L", "SP", "PC", "F" })
                    Assert.True(reference.GetRegister(name) == cpu.GetRegister(name), $"run {run} step {step}: {name} {cpu.GetRegister(name):X} != {reference.GetRegister(name):X}");
            }

            Assert.Equal(busB.Memory, busA.Memory);
            Assert.Equal(reference.TotalCycles, cpu.TotalCycles);
        }
    }

    // Opkody sterowania, I/O i przerwań pomijamy w tych testach (zmieniają PC); pokrywają je Intel8080ControlTests i Intel8080DifferentialTests.
    private static readonly HashSet<byte> OutOfScope = BuildOutOfScope();

    private static HashSet<byte> BuildOutOfScope()
    {
        var set = new HashSet<byte> { 0x00, 0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38, 0x76, 0xC3, 0xCB, 0xCD, 0xDD, 0xED, 0xFD, 0xC9, 0xD9, 0xD3, 0xDB, 0xF3, 0xFB };
        for (var op = 0xC0; op <= 0xFF; op++)
        {
            var low = op & 7;
            if (low is 0 or 2 or 4 or 7) set.Add((byte)op); // RET/JMP/CALL warunkowe, RST
        }

        return set;
    }

    private static bool InScope(byte opcode) => !OutOfScope.Contains(opcode);

    private static (Intel8080Cpu Cpu, Ram Bus) Create(byte[] program)
    {
        var bus = new Ram();
        program.CopyTo(bus.Memory, 0);
        return (new Intel8080Cpu(bus, new NoPorts()), bus);
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];

        public byte Read(uint address) => Memory[address & 0xFFFF];

        public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
    }

    private sealed class NoPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value)
        {
        }
    }
}
