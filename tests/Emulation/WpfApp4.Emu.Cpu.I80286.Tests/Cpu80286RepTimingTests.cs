using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Cpu80286RepTimingTests
{
    [Theory]
    [InlineData(0xA6, false)]
    [InlineData(0xA7, false)]
    [InlineData(0xAE, true)]
    [InlineData(0xAF, true)]
    public void ConditionalRep_ContinuationDoesNotRefetchPrefix(int opcode, bool repne)
    {
        var (cpu, bus) = Create((byte)opcode);
        if (repne) bus.Memory[0x100] = 0xF2;
        cpu.SetRegister("AX", 0x4242);
        Array.Fill(bus.Memory, (byte)0x42, 0x200, 6);
        Array.Fill(bus.Memory, repne ? (byte)0 : (byte)0x42, 0x300, 6);
        cpu.StepSlice();
        Assert.True(cpu.IsInstructionSliceContinuation);
        var step = cpu.StepSlice();
        Assert.True(cpu.IsInstructionSliceContinuation);
        Assert.DoesNotContain(cpu.LastStepBusTrace, state =>
            state.Contains(":CODE:T1:00100:", StringComparison.Ordinal));
        Assert.Equal(opcode is 0xA6 or 0xA7 ? 9 : 8, step.Cycles);
        cpu.StepSlice();
        Assert.Equal(0, cpu.GetRegister("CX"));
    }

    [Fact]
    public void ConditionalRep_SnapshotAndInterruptPreserveRestartBehavior()
    {
        var (cpu, bus) = Create(0xA6);
        Array.Fill(bus.Memory, (byte)0x42, 0x200, 3);
        Array.Fill(bus.Memory, (byte)0x42, 0x300, 3);
        cpu.SetRegister("SP", 0x800);
        cpu.SetRegister("FLAGS", 0x202);
        bus.Memory[0x80] = 0x00;
        bus.Memory[0x81] = 0x04;
        bus.Memory[0x400] = 0xCF; // IRET
        cpu.StepSlice();
        var snapshot = cpu.Capture();
        var restoredBus = new TestBus();
        bus.Memory.CopyTo(restoredBus.Memory, 0);
        var restored = new Cpu80286(restoredBus, restoredBus, true);
        restored.Restore(snapshot);
        Assert.Equal(cpu.StepSlice().Cycles, restored.StepSlice().Cycles);
        Assert.Equal(cpu.LastStepBusTrace, restored.LastStepBusTrace);
        bus.Memory[0x100] = 0x90;
        cpu.RequestInterrupt(0x20);
        cpu.StepSlice();
        cpu.StepSlice(); // IRET
        cpu.StepSlice(); // Modified prefix is decoded as NOP.
        Assert.Equal(0x101, cpu.GetRegister("IP"));
        Assert.Equal(1, cpu.GetRegister("CX"));
    }

    [Theory]
    [InlineData(0xA4)]
    [InlineData(0xA5)]
    public void RepMovs_ContinuationDoesNotFetchThePrefixAgain(int opcode)
    {
        var (cpu, bus) = Create((byte)opcode);
        cpu.StepSlice();
        Assert.True(cpu.IsInstructionSliceContinuation);
        var continuation = cpu.StepSlice();
        Assert.True(cpu.IsInstructionSliceContinuation);
        // Two aligned transfers, each taking two clocks without waits.
        Assert.Equal(4, continuation.Cycles);
        Assert.DoesNotContain(cpu.LastStepBusTrace, state =>
            state.Contains(":CODE:T1:00100:", StringComparison.Ordinal));
        cpu.StepSlice();
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0, cpu.GetRegister("CX"));
        Assert.Equal(bus.Memory[0x200], bus.Memory[0x300]);
    }

    [Fact]
    public void RepMovs_SnapshotPreservesDecodedSegmentOverrideAndQueue()
    {
        var (cpu, bus) = Create(0xA4, segmentOverride: true);
        cpu.StepSlice();
        var snapshot = cpu.Capture();
        var restoredBus = new TestBus();
        bus.Memory.CopyTo(restoredBus.Memory, 0);
        var restored = new Cpu80286(restoredBus, restoredBus, true);
        restored.Restore(snapshot);

        Assert.Equal(cpu.StepSlice().Cycles, restored.StepSlice().Cycles);
        Assert.Equal(cpu.LastStepBusTrace, restored.LastStepBusTrace);
        Assert.Equal((byte)0x43, restoredBus.Memory[0x701]);
        Assert.Equal(cpu.GetRegister("CX"), restored.GetRegister("CX"));
    }

    [Fact]
    public void RepMovs_InterruptRestartsAtPrefix()
    {
        var (cpu, bus) = Create(0xA4);
        cpu.SetRegister("SP", 0x800);
        cpu.SetRegister("FLAGS", 0x202);
        bus.Memory[0x80] = 0x00;
        bus.Memory[0x81] = 0x04;
        bus.Memory[0x400] = 0xCF; // IRET
        cpu.StepSlice();
        bus.Memory[0x100] = 0x90; // Replace REP before the interrupt returns.
        cpu.RequestInterrupt(0x20);
        cpu.StepSlice();
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0x400, cpu.GetRegister("IP"));
        Assert.Equal((byte)0x00, bus.Memory[0x7FA]);
        Assert.Equal((byte)0x01, bus.Memory[0x7FB]);
        cpu.StepSlice(); // IRET
        cpu.StepSlice(); // The modified prefix is decoded as NOP.
        Assert.Equal(0x101, cpu.GetRegister("IP"));
        Assert.Equal(2, cpu.GetRegister("CX"));
    }

    [Fact]
    public void RepMovs_ModifiedPrefixIsNotDecodedUntilInterrupted()
    {
        var (cpu, bus) = Create(0xA4);
        cpu.StepSlice();
        bus.Memory[0x100] = 0x90;
        cpu.StepSlice();
        Assert.Equal(1, cpu.GetRegister("CX"));
        Assert.True(cpu.IsInstructionSliceContinuation);
    }

    [Fact]
    public void RepMovs_InterruptRestartsAllPrefixes()
    {
        var (cpu, bus) = Create(0xA4, segmentOverride: true);
        cpu.SetRegister("SP", 0x800);
        cpu.SetRegister("FLAGS", 0x202);
        bus.Memory[0x80] = 0x00;
        bus.Memory[0x81] = 0x04;
        bus.Memory[0x400] = 0xCF; // IRET
        cpu.StepSlice();
        cpu.RequestInterrupt(0x20);
        cpu.StepSlice();
        Assert.Equal((byte)0x00, bus.Memory[0x7FA]);
        Assert.Equal((byte)0x01, bus.Memory[0x7FB]);
        cpu.StepSlice(); // IRET
        cpu.StepSlice(); // ES override and REP are both decoded again.
        Assert.Equal((byte)0x43, bus.Memory[0x701]);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void RepMovsw_ProtectionFaultReturnsToInstructionStart(bool destinationFault, int remaining)
    {
        var (cpu, bus) = Create(0xA5);
        cpu.SetRegister(destinationFault ? "DI" : "SI", 0xFFFD);
        cpu.SetRegister("SP", 0x800);
        bus.Memory[0x34] = 0x00; // #GP vector
        bus.Memory[0x35] = 0x04;
        cpu.StepSlice();
        cpu.StepSlice();
        Assert.False(cpu.IsInstructionSliceContinuation);
        Assert.Equal(0x400, cpu.GetRegister("IP"));
        Assert.Equal(remaining, cpu.GetRegister("CX"));
        Assert.Equal((byte)0x00, bus.Memory[0x7FA]);
        Assert.Equal((byte)0x01, bus.Memory[0x7FB]);
    }

    private static (Cpu80286 Cpu, TestBus Bus) Create(byte opcode, bool segmentOverride = false)
    {
        var bus = new TestBus();
        var start = 0x100;
        if (segmentOverride) bus.Memory[start++] = 0x26;
        bus.Memory[start++] = 0xF3;
        bus.Memory[start] = opcode;
        bus.Memory[0x200] = 0x42;
        bus.Memory[0x601] = 0x43;
        var cpu = new Cpu80286(bus, bus, true);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("ES", segmentOverride ? 0x40 : 0);
        cpu.SetRegister("SI", 0x200);
        cpu.SetRegister("DI", 0x300);
        cpu.SetRegister("CX", 3);
        cpu.SetRegister("IP", 0x100);
        return (cpu, bus);
    }

    private sealed class TestBus : IBus, IPortBus
    {
        public byte[] Memory { get; } = new byte[1 << 20];
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
