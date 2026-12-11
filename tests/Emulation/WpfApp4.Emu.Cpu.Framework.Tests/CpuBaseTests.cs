using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;

namespace WpfApp4.Emu.Cpu.Framework.Tests;

public sealed class CpuBaseTests
{
    private const byte Nop = 0x00, IncA = 0x3C, Hlt = 0x76;

    private static (TestCpu Cpu, TestBus Bus) Create()
    {
        var bus = new TestBus();
        return (new TestCpu(bus), bus);
    }

    [Fact]
    public void Step_Executes_Nop_And_Advances_Pc_And_Cycles()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = Nop;

        var result = cpu.Step();

        Assert.Equal(1u, cpu.ProgramCounter);
        Assert.Equal(4, cpu.TotalCycles);
        Assert.Equal(4, result.Cycles);
        Assert.False(result.Halted);
    }

    [Fact]
    public void Fetch_Wraps_At_FFFF()
    {
        var (cpu, bus) = Create();
        bus.Memory[0xFFFF] = Nop;
        cpu.SetRegister("PC", 0xFFFF);

        cpu.Step();

        Assert.Equal(0u, cpu.ProgramCounter);
    }

    [Fact]
    public void Hlt_Sets_Halted_And_Step_Still_Consumes_Cycles()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = Hlt;

        var first = cpu.Step();
        var second = cpu.Step();

        Assert.True(cpu.Halted);
        Assert.True(first.Halted);
        Assert.True(second.Halted);
        Assert.True(second.Cycles > 0);
        Assert.Equal(first.Cycles + second.Cycles, cpu.TotalCycles);
        Assert.Equal(1u, cpu.ProgramCounter);
    }

    [Fact]
    public void Reset_Clears_State_And_Calls_OnReset()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = IncA;
        bus.Memory[1] = Hlt;
        cpu.Step();
        cpu.Step();
        cpu.SetIrq(true);
        Assert.Equal(1, cpu.A);

        cpu.Reset();

        Assert.Equal(0u, cpu.ProgramCounter);
        Assert.Equal(0, cpu.TotalCycles);
        Assert.False(cpu.Halted);
        Assert.Equal(0, cpu.A);
        Assert.Equal(1, cpu.ResetCalls);
        Assert.False(cpu.IrqAsserted);
    }

    [Fact]
    public void Capture_Restore_Roundtrips_Base_And_Extra_State()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = IncA;
        bus.Memory[1] = IncA;
        bus.Memory[2] = IncA;
        bus.Memory[3] = Hlt;
        for (var i = 0; i < 4; i++) cpu.Step();
        cpu.SetIrq(true);
        var snapshot = cpu.Capture();

        var (other, _) = Create();
        other.Restore(snapshot);

        Assert.Equal(3, other.A);
        Assert.Equal(cpu.ProgramCounter, other.ProgramCounter);
        Assert.Equal(cpu.TotalCycles, other.TotalCycles);
        Assert.True(other.Halted);
        Assert.True(other.IrqAsserted);
        Assert.Equal(snapshot.CpuName, other.Name);
    }

    [Fact]
    public void Restore_Rejects_Snapshot_Of_Other_Cpu_Name()
    {
        var (cpu, _) = Create();

        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot("Other CPU", 1, [])));
    }

    /// <summary>Typ z błędnie zadeklarowanym wariantem: TSelf wskazuje TestCpu, a to nie jest TestCpu.</summary>
    private sealed class WrongSelfCpu : CpuBase<TestCpu, TestConfig>
    {
        public WrongSelfCpu() : base(new TestConfig(), new TestBus()) { }

        public override IReadOnlyList<RegisterValue> Registers => [];

        public override long GetRegister(string name) => 0;

        public override void SetRegister(string name, long value)
        {
        }

        protected override unsafe void Configure(OpcodeTable<TestCpu> table)
        {
        }
    }

    private sealed class NullExtraCpu(IBus bus) : TestCpu(bus)
    {
        protected override byte[] CaptureExtra() => null!;

        protected override void RestoreExtra(byte[] data) => Assert.Empty(data);
    }

    private sealed class SmallCpu(IBus bus) : TestCpu(bus, new TestConfig(0x40))
    {
        protected override unsafe void Configure(OpcodeTable<TestCpu> table) => table.Set(0x00, &Nop, 4);

        private static int Nop(TestCpu cpu) => 0;
    }

    [Fact]
    public void Constructor_Rejects_Type_That_Is_Not_TSelf()
    {
        Assert.Throws<InvalidOperationException>(() => new WrongSelfCpu());
    }

    [Fact]
    public void Capture_Treats_Null_Extra_As_Empty()
    {
        var cpu = new NullExtraCpu(new TestBus());

        var snapshot = cpu.Capture();
        cpu.Restore(snapshot);

        Assert.Equal(17, snapshot.State.Length);
    }

    [Fact]
    public void Restore_Rejects_Snapshot_Of_Other_Format_Version()
    {
        var (cpu, _) = Create();
        var good = cpu.Capture();

        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion + 1, good.State)));
    }

    [Fact]
    public void Restore_Rejects_Truncated_Or_Inconsistent_State()
    {
        var (cpu, _) = Create();
        var good = cpu.Capture();

        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, good.State[..5])));
        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, good.State[..^1])));
        Assert.Throws<ArgumentException>(() => cpu.Restore(new CpuSnapshot(good.CpuName, good.FormatVersion, [.. good.State, 0])));
    }

    [Fact]
    public void Capture_Restore_Roundtrips_NmiPending()
    {
        var (cpu, _) = Create();
        cpu.RaiseNmi();
        var snapshot = cpu.Capture();

        var (other, _) = Create();
        Assert.False(other.NmiPending);
        other.Restore(snapshot);

        Assert.True(other.NmiPending);
    }

    [Fact]
    public void TryServiceInterrupt_IsNotCalled_WhileNoInterruptLineIsRaised()
    {
        var (cpu, _) = Create();

        cpu.Step();
        cpu.Step();

        Assert.Equal(0, cpu.InterruptChecks);
    }

    [Fact]
    public void TryServiceInterrupt_Handled_ReplacesTheInstructionAndCountsItsCycles()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = IncA;
        cpu.ServiceInterrupts = true;
        cpu.SetIrq(true);

        var result = cpu.Step();

        Assert.Equal(7, result.Cycles);
        Assert.False(result.Halted);
        Assert.Equal(7, cpu.TotalCycles);
        Assert.Equal(0x100u, cpu.ProgramCounter);
        Assert.Equal(0, cpu.A); // opkod spod PC nie został wykonany
        Assert.False(cpu.IrqAsserted);
    }

    [Fact]
    public void TryServiceInterrupt_Handled_WakesHaltedCpu()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = Hlt;
        cpu.Step();
        Assert.True(cpu.Halted);
        cpu.ServiceInterrupts = true;
        cpu.SetIrq(true);

        var result = cpu.Step();

        Assert.Equal(7, result.Cycles);
        Assert.False(cpu.Halted);
    }

    [Fact]
    public void TryServiceInterrupt_NotHandled_FallsThroughToNormalStep()
    {
        var (cpu, bus) = Create();
        bus.Memory[0] = IncA;
        cpu.SetIrq(true);

        var result = cpu.Step();

        Assert.Equal(1, cpu.InterruptChecks);
        Assert.Equal(4, result.Cycles);
        Assert.Equal(1, cpu.A);
        Assert.Equal(1u, cpu.ProgramCounter);
    }

    [Fact]
    public void TryServiceInterrupt_IsAlsoAskedForPendingNmi()
    {
        var (cpu, _) = Create();
        cpu.RaiseNmi();

        cpu.Step();

        Assert.Equal(1, cpu.InterruptChecks);
    }

    [Fact]
    public void Opcode_At_Or_Above_OpcodeCount_Goes_To_OnUnknownOpcode()
    {
        var bus = new TestBus();
        bus.Memory[0] = 0x76; // opkod poza OpcodeCount = 0x40 nie ma wpisu
        var cpu = new SmallCpu(bus);

        var result = cpu.Step();

        Assert.Equal(4, result.Cycles);
        Assert.False(cpu.Halted);
        Assert.Equal(1u, cpu.ProgramCounter);
    }
}
