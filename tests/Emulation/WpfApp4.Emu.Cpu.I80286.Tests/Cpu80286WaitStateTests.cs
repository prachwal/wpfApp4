using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286WaitStateTests
{
    [Theory]
    [InlineData(0xA1)] // MOV AX,[offset]
    [InlineData(0xA3)] // MOV [offset],AX
    public void OddWordOperand_AddsTwoClocksPerExtraBusTransfer(int opcode)
    {
        static int Run(byte opcode, byte offset)
        {
            var bus = new TestBus();
            byte[] code = [opcode, offset, 0x02];
            code.CopyTo(bus.Memory, 0x100);
            var cpu = new Cpu80286(bus, bus);
            cpu.SetRegister("CS", 0);
            cpu.SetRegister("DS", 0);
            cpu.SetRegister("IP", 0x100);
            cpu.Step();
            return cpu.LastStepCycles;
        }

        Assert.Equal(Run((byte)opcode, 0) + 2, Run((byte)opcode, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WordOperand_ChargesOneWaitForAlignedTransfer(bool wait)
    {
        var bus = new TestBus();
        byte[] code = [0xA1, 0x00, 0x02, 0xF4]; // MOV AX,[0200]
        code.CopyTo(bus.Memory, 0x100);
        bus.Memory[0x200] = 0x34;
        bus.Memory[0x201] = 0x12;
        var cpu = new Cpu80286(bus, bus, true, address => wait && address == 0x200);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("IP", 0x100);
        cpu.Step();
        Assert.Equal(0x1234, cpu.GetRegister("AX"));
        Assert.Equal(wait ? 1 : 0, cpu.LastStepBusTrace.Count(line => line.Contains(":WAIT:Tw:00200:", StringComparison.Ordinal)));
    }

    [Fact]
    public void WordOperand_WaitAddsOneClock()
    {
        static int Run(bool wait)
        {
            var bus = new TestBus();
            byte[] code = [0xA1, 0x00, 0x02, 0xF4];
            code.CopyTo(bus.Memory, 0x100);
            var cpu = new Cpu80286(bus, bus, true, address => wait && address == 0x200);
            cpu.SetRegister("CS", 0);
            cpu.SetRegister("DS", 0);
            cpu.SetRegister("IP", 0x100);
            cpu.Step();
            return cpu.LastStepCycles;
        }

        Assert.Equal(Run(false) + 1, Run(true));
    }

    [Fact]
    public void Prefetch_WaitsBeforeCompletingWordAndSurvivesSnapshot()
    {
        var bus = new TestBus();
        bus.Memory[0x100] = 0x90;
        bus.Memory[0x101] = 0x90;
        var cpu = new Cpu80286(bus, bus, true, static address => address < 0x1000);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("IP", 0x100);
        cpu.LoadPrefetchQueue([]);
        for (var cycle = 0; cycle < 12 && cpu.PrefetchTransferPhase != 5; cycle++) cpu.AdvanceExactIdleCycles(1);
        Assert.Equal(5, cpu.PrefetchTransferPhase);
        Assert.Empty(cpu.CopyPrefetchQueue());
        var snapshot = cpu.Capture();
        cpu.AdvanceExactIdleCycles(1);
        Assert.Equal(0x90, cpu.CopyPrefetchQueue()[0]);
        cpu.Restore(snapshot);
        cpu.AdvanceExactIdleCycles(1);
        Assert.Equal(0x90, cpu.CopyPrefetchQueue()[0]);
    }

    private sealed class TestBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[1 << 24];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
