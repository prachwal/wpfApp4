using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.I8080.Tests;

public sealed class Cpu8080Tests
{
    [Fact]
    public void ProgramCounter_ShouldWrap_WhenOpcodeFetchStartsAtFFFF()
    {
        var (cpu, bus) = Create([0x00]);
        bus.Write(0xFFFF, 0x00);
        cpu.SetRegister("PC", 0xFFFF);

        cpu.Step();

        Assert.Equal(0, cpu.GetRegister("PC"));
    }

    [Fact]
    public void MovMviLxi_ShouldLoadRegisters()
    {
        var (cpu,_)=Create([0x01,0x34,0x12,0x06,0xA5,0x78]);
        cpu.Step(); cpu.Step(); cpu.Step();
        Assert.Equal(0xA5, cpu.GetRegister("B")); Assert.Equal(0x34, cpu.GetRegister("C"));
        Assert.Equal(0xA5, cpu.GetRegister("A"));
    }

    [Fact]
    public void AddAdc_ShouldSetAuxiliaryCarry()
    {
        var (cpu,_)=Create([0xC6,0x0F,0xCE,0x01]);
        cpu.SetRegister("A",0); cpu.Step(); cpu.SetRegister("A",0x0F); cpu.Step();
        Assert.Equal(0x10, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("AC"));
    }

    [Fact]
    public void Daa_ShouldAdjustBcd()
    {
        var (cpu,_)=Create([0x27]); cpu.SetRegister("A",0x9B); cpu.Step();
        Assert.Equal(0x01, cpu.GetRegister("A")); Assert.Equal(1, cpu.GetRegister("CY"));
    }

    [Fact]
    public void PushPopPsw_ShouldRoundTripFlags()
    {
        var (cpu,_)=Create([0xF5,0xF1]); cpu.SetRegister("SP",0x200); cpu.SetRegister("A",0xA5); cpu.SetRegister("F",0xD7);
        cpu.Step(); cpu.SetRegister("A",0); cpu.SetRegister("F",0); cpu.Step();
        Assert.Equal(0xA5, cpu.GetRegister("A")); Assert.Equal(0xD7, cpu.GetRegister("F"));
    }

    [Fact]
    public void CallRet_ShouldUseStack()
    {
        var (cpu,_)=Create([0xCD,0x05,0x00,0x00,0x00,0xC9]); cpu.SetRegister("SP",0x200);
        cpu.Step(); Assert.Equal(5, cpu.GetRegister("PC")); cpu.Step(); Assert.Equal(3, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Ei_ShouldDelayInterruptUntilFollowingInstruction()
    {
        var (cpu,_)=Create([0xFB,0x00,0x00]); cpu.SetRegister("SP",0x200); cpu.RaiseInterrupt(0xCF);
        Assert.Equal(4, cpu.Step().Cycles); Assert.Equal(1, cpu.GetRegister("PC"));
        Assert.Equal(4, cpu.Step().Cycles); Assert.Equal(2, cpu.GetRegister("PC"));
        Assert.Equal(11, cpu.Step().Cycles); Assert.Equal(8, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Hlt_ShouldHaltUntilInterrupt()
    {
        var (cpu,_)=Create([0xFB,0x76]); cpu.SetRegister("SP",0x200); cpu.Step(); Assert.True(cpu.Step().Halted);
        cpu.RaiseInterrupt(0xC7); Assert.False(cpu.Halted); Assert.False(cpu.Step().Halted); Assert.Equal(0, cpu.GetRegister("PC"));
    }

    [Fact]
    public void InOut_ShouldUsePortBus()
    {
        var ports=new RecordingPorts();
        var (cpu,_)=Create([0xDB,0x12,0xD3,0x34],ports); cpu.SetRegister("A",0xA5);
        cpu.Step(); Assert.Equal(0x42, cpu.GetRegister("A")); cpu.Step();
        Assert.Equal([(ushort)0x1212], ports.Reads); Assert.Equal([((ushort)0x3434, (byte)0x42)], ports.Writes);
    }

    [Theory]
    [InlineData(0x00,4)] [InlineData(0x01,10)] [InlineData(0x06,7)] [InlineData(0x36,10)]
    [InlineData(0x40,5)] [InlineData(0x46,7)] [InlineData(0x80,4)] [InlineData(0x86,7)]
    [InlineData(0xC3,10)] [InlineData(0xC5,11)] [InlineData(0xC9,10)] [InlineData(0xCD,17)]
    [InlineData(0xD3,10)] [InlineData(0xDB,10)] [InlineData(0xE3,18)] [InlineData(0xE9,5)]
    [InlineData(0xF5,11)] [InlineData(0xF9,5)] [InlineData(0x76,7)] [InlineData(0x27,4)]
    public void Cycles_ShouldMatchDocumentedTable(byte opcode,int expected)
    {
        var (cpu,_)=Create([opcode,0x00,0x00]); cpu.SetRegister("SP",0x200);
        Assert.Equal(expected, cpu.Step().Cycles);
    }

    [Fact]
    public void EveryOpcode_ShouldConsumeTableCycles_AndTakenConditionalCallRetAddSix()
    {
        for (var opcode = 0; opcode < 256; opcode++)
        {
            if (opcode == 0x76) continue; // HLT sprawdza osobny test
            // Flagi wyzerowane: warunki NZ/NC/PO/P są prawdziwe, Z/C/PE/M fałszywe.
            var (cpu, bus) = Create([(byte)opcode, 0x00, 0x30]);
            cpu.SetRegister("SP", 0x200); cpu.SetRegister("F", 0);
            bus.Write(0x200, 0x00); bus.Write(0x201, 0x40);

            var cycles = cpu.Step().Cycles;

            var conditionTrue = opcode is 0xC4 or 0xD4 or 0xE4 or 0xF4 or 0xC0 or 0xD0 or 0xE0 or 0xF0;
            Assert.Equal(Cpu8080.BaseCycles((byte)opcode) + (conditionTrue ? 6 : 0), cycles);
        }
    }

    [Theory]
    [InlineData(0xCB, 0x3000)] // JMP
    public void UndocumentedAlias_ShouldJump(byte opcode, int target)
    {
        var (cpu, _) = Create([opcode, 0x00, 0x30]);
        cpu.Step();
        Assert.Equal(target, cpu.GetRegister("PC"));
    }

    [Theory]
    [InlineData(0xDD)]
    [InlineData(0xED)]
    [InlineData(0xFD)]
    public void UndocumentedCallAlias_ShouldPushReturnAddress(byte opcode)
    {
        var (cpu, bus) = Create([opcode, 0x00, 0x30]); cpu.SetRegister("SP", 0x200);
        Assert.Equal(17, cpu.Step().Cycles);
        Assert.Equal(0x3000, cpu.GetRegister("PC"));
        Assert.Equal(0x03, bus.Read(0x1FE)); Assert.Equal(0x00, bus.Read(0x1FF));
    }

    [Fact]
    public void UndocumentedRetAlias_ShouldPopProgramCounter()
    {
        var (cpu, bus) = Create([0xD9]); cpu.SetRegister("SP", 0x200);
        bus.Write(0x200, 0x34); bus.Write(0x201, 0x12);
        Assert.Equal(10, cpu.Step().Cycles);
        Assert.Equal(0x1234, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldTakeOperandsFromDataBus_NotFromMemoryAtPc()
    {
        // CALL 5000h wstrzyknięty z magistrali danych; pamięć pod PC zawiera inne bajty i PC się nie przesuwa.
        var (cpu, bus) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        bus.Write(0x0002, 0x11); bus.Write(0x0003, 0x22);
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);

        var result = cpu.Step();

        Assert.Equal(17, result.Cycles);
        Assert.Equal(0x5000, cpu.GetRegister("PC"));
        Assert.Equal(0x02, bus.Read(0x1FE)); Assert.Equal(0x00, bus.Read(0x1FF)); // adres powrotu = PC sprzed przerwania
    }

    [Fact]
    public void Interrupt_ShouldReadMissingOperandBytesAsFF()
    {
        var (cpu, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.Step(); cpu.Step();
        cpu.RaiseInterrupt(0xC3, 0x34); // JMP z jednym bajtem; starszy bajt = pull-up

        cpu.Step();

        Assert.Equal(0xFF34, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Interrupt_ShouldSurviveSnapshotRoundTrip_WithOperands()
    {
        var (cpu, _) = Create([0xFB, 0x00, 0x00]); cpu.SetRegister("SP", 0x200);
        cpu.RaiseInterrupt(0xCD, 0x00, 0x50);
        var snapshot = cpu.Capture();
        var (restored, _) = Create([0xFB, 0x00, 0x00]); restored.SetRegister("SP", 0x200);

        restored.Restore(snapshot);
        restored.Step(); restored.Step();
        restored.Step();

        Assert.Equal(0x5000, restored.GetRegister("PC"));
    }

    [Fact]
    public void Halted_ShouldConsumeIdleCycles_SoMachineCanKeepRunning()
    {
        var (cpu, _) = Create([0x76]);
        Assert.Equal(7, cpu.Step().Cycles);
        var idle = cpu.Step();
        Assert.True(idle.Cycles > 0);
        Assert.True(idle.Halted);
        Assert.Equal(1, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Registers_ShouldReflectCurrentState_WhenReadAfterStep()
    {
        var (cpu, _) = Create([0x3C, 0x3C]); // INR A twice

        cpu.Step();
        Assert.Equal(1, cpu.Registers[0].Value);

        cpu.Step();

        Assert.Equal(2, cpu.Registers[0].Value);
    }

    private static (Cpu8080 Cpu,CompiledMemoryMap Bus) Create(byte[] program,IPortBus? ports=null)
    {
        var bus=new MemoryMapBuilder().Ram(0,0x10000).Build();
        for(var i=0;i<program.Length;i++)bus.Write((uint)i,program[i]);
        return (new Cpu8080(bus,ports??new RecordingPorts()),bus);
    }

    private sealed class RecordingPorts : IPortBus
    {
        public List<ushort> Reads { get; } = [];

        public List<(ushort, byte)> Writes { get; } = [];

        public byte In(ushort port)
        {
            Reads.Add(port);
            return 0x42;
        }

        public void Out(ushort port, byte value) => Writes.Add((port, value));
    }
}
