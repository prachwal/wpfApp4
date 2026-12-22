using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class FpuInterruptTests
{
    private sealed class Host : IBus, IPortBus, ICoprocessorHost
    {
        public readonly byte[] Memory = new byte[0x100000];
        public ushort AX { get; set; }
        public ushort CodeSegment => 0;
        public ushort InstructionOffset => 0;
        public int LinearAddress(ushort segment, ushort offset) => (segment << 4) + offset;
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private static void InvalidSquareRoot(Fpu8087 fpu, Fpu8087State state)
    {
        state.Stack[0] = -1;
        state.SlotOccupied[0] = true;
        fpu.Execute(0xD9, 0xFA, default);
    }

    [Fact]
    public void MaskedException_SetsFlagWithoutInterruptSummary()
    {
        var host = new Host();
        var state = new Fpu8087State();
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        InvalidSquareRoot(fpu, state);
        Assert.True(state.InvalidError);
        Assert.False(state.ErrorSummary);
        Assert.Equal(0, interrupts);
    }

    [Fact]
    public void Fdisi8087_DefersInterruptUntilFwait_AndFnclexClearsIt()
    {
        var host = new Host();
        var state = new Fpu8087State { InvalidMask = false };
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xDB, 0xE1, default);
        Assert.True(state.InterruptMask);
        InvalidSquareRoot(fpu, state);
        Assert.True(state.ErrorSummary);
        Assert.False(fpu.InterruptRequested);
        Assert.Equal(0, interrupts);
        fpu.OnWait();
        Assert.Equal(1, interrupts);
        fpu.Execute(0xDB, 0xE2, default);
        Assert.False(state.ErrorSummary);
        Assert.False(state.InvalidError);
        Assert.False(state.Busy);
        Assert.True(state.InterruptMask);
    }

    [Fact]
    public void Feni8087_EnablesPendingInterrupt()
    {
        var host = new Host();
        var state = new Fpu8087State { InvalidMask = false };
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xDB, 0xE1, default);
        InvalidSquareRoot(fpu, state);
        fpu.Execute(0xDB, 0xE0, default);
        Assert.False(state.InterruptMask);
        Assert.True(fpu.InterruptRequested);
        Assert.Equal(1, interrupts);
    }

    [Fact]
    public void FeniAndFdisi287_AreNoOps_AndClockUsesAtRatio()
    {
        var host = new Host();
        var state = new Fpu8087State { InvalidMask = false };
        var fpu = new Fpu80287(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xDB, 0xE1, default);
        Assert.False(state.InterruptMask);
        InvalidSquareRoot(fpu, state);
        fpu.Execute(0xDB, 0xE0, default);
        Assert.True(fpu.InterruptRequested);
        Assert.Equal(1, interrupts);
        fpu.Execute(0xD9, 0xE8, default); // FLD1: 18 NPX clocks, 27 CPU clocks
        Assert.Equal(27, fpu.DrainBusyCycles());
    }

    [Theory]
    [InlineData(0xD8, 0xC0, 3, 85)]   // FADD register
    [InlineData(0xD9, 0x06, 3, 43)]   // FLD short-real
    [InlineData(0xD9, 0xF2, 3, 450)]  // FPTAN
    [InlineData(0xD8, 0xC8, 0, 97)]   // FMUL with short operands
    [InlineData(0xD8, 0xC8, 3, 138)]  // FMUL extended
    [InlineData(0xD9, 0xFA, 3, 183)]  // FSQRT
    public void Timing287_UsesIntelTypicalNpxClocks(int esc, int modrm, int precision, int clocks) =>
        Assert.Equal(clocks, Fpu80287Timing.Cycles((byte)esc, (byte)modrm, precision));

    [Theory]
    [InlineData(0xE1, 6.0)]   // FSUBR ST(1),ST(0)
    [InlineData(0xE9, -6.0)]  // FSUB ST(1),ST(0)
    [InlineData(0xF1, 4.0)]   // FDIVR ST(1),ST(0)
    [InlineData(0xF9, 0.25)]  // FDIV ST(1),ST(0)
    public void RegisterDestination_UsesTheEncodedOperandOrder(int modrm, double expected)
    {
        var host = new Host();
        var state = new Fpu8087State();
        state.Stack[0] = 8; state.Stack[1] = 2;
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        new Fpu8087(state, host, host).Execute(0xDC, (byte)modrm, default);
        Assert.Equal(expected, state.Stack[1]);
    }

    [Fact]
    public void Fwait_ReportsAn8087ExceptionEvenWhenIemIsSet()
    {
        var host = new Host();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(host.Memory, 0xFFFF0);
        new byte[] { 0xDB, 0xE1, 0xD9, 0xFA, 0x9B }.CopyTo(host.Memory, 0x500);
        var cpu = new Cpu8086(host, host);
        var state = new Fpu8087State { InvalidMask = false };
        state.Stack[0] = -1;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, cpu);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        cpu.AttachCoprocessor(fpu);
        cpu.Step(); cpu.Step(); cpu.Step();
        Assert.Equal(0, interrupts);
        cpu.Step();
        Assert.Equal(1, interrupts);
    }

    [Fact]
    public void Fldcw_UnmaskingAnExistingFlagRaisesInterrupt()
    {
        var host = new Host();
        var state = new Fpu8087State();
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        InvalidSquareRoot(fpu, state);
        host.Memory[0x100] = 0x7E;
        host.Memory[0x101] = 0x03;
        fpu.Execute(0xD9, 0x2E, new RmOperand(0, 0x100)); // FLDCW
        Assert.True(state.ErrorSummary);
        Assert.Equal(1, interrupts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectiveInfinity_RejectsInvalidOperations_WhileAffineComparisonIsOrdered(bool use287)
    {
        var host = new Host();
        var state = new Fpu8087State();
        Fpu8087 fpu = use287 ? new Fpu80287(state, host, host) : new Fpu8087(state, host, host);
        state.SlotOccupied[0] = state.SlotOccupied[1] = true;
        state.Stack[0] = double.PositiveInfinity;
        state.Stack[1] = 1;
        fpu.Execute(0xD8, 0xD1, default); // FCOM ST(1)
        Assert.True(state.InvalidError);
        Assert.True(state.C3 && state.C2 && state.C0);
        fpu.Execute(0xDB, 0xE2, default);
        fpu.Execute(0xD9, 0xFA, default); // FSQRT +infinity
        Assert.True(state.InvalidError);
        fpu.Execute(0xDB, 0xE2, default);
        state.Stack[0] = state.Stack[1] = double.PositiveInfinity;
        fpu.Execute(0xD8, 0xC1, default); // FADD
        Assert.True(state.InvalidError);
        fpu.Execute(0xDB, 0xE2, default);
        state.InfinityControl = true;
        state.Stack[0] = double.PositiveInfinity;
        state.Stack[1] = 1;
        fpu.Execute(0xD8, 0xD1, default);
        Assert.False(state.InvalidError);
        Assert.False(state.C3 || state.C2 || state.C0);
    }
}
