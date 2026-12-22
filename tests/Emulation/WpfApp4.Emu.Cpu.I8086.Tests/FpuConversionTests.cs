using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class FpuConversionTests
{
    private sealed class Host : IBus, ICoprocessorHost
    {
        public readonly byte[] Memory = new byte[256];
        public ushort AX { get; set; }
        public ushort CodeSegment => 0;
        public ushort InstructionOffset => 0;
        public int LinearAddress(ushort segment, ushort offset) => (segment << 4) + offset;
        public byte Read(uint address) => Memory[address];
        public void Write(uint address, byte value) => Memory[address] = value;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FldDenormal_PushesAndSignalsAccordingToMask(bool masked)
    {
        var host = new Host();
        host.Memory[0] = 1; // smallest binary32 subnormal
        var state = new Fpu8087State { DenormalMask = masked };
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xD9, 0x06, new RmOperand(0, 0));
        Assert.True(state.DenormalError);
        Assert.True(state.SlotOccupied[state.Top]);
        Assert.Equal((double)float.Epsilon, state.Stack[state.Top]);
        Assert.Equal(!masked, state.ErrorSummary);
        Assert.Equal(masked ? 0 : 1, interrupts);
        fpu.Execute(0xDB, 0xE2, default);
        Assert.False(state.DenormalError);
        Assert.False(state.ErrorSummary);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void FstpShortReal_ReportsRangeAndDoesNotStoreOrPopWhenUnmasked(bool masked, bool overflow)
    {
        var host = new Host();
        var state = new Fpu8087State { OverflowMask = masked, UnderflowMask = masked };
        state.Stack[0] = overflow ? 1e100 : Math.ScaleB(1.0, -140);
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xD9, 0x1E, new RmOperand(0, 0));
        Assert.Equal(overflow, state.OverflowError);
        Assert.Equal(!overflow, state.UnderflowError);
        Assert.Equal(!masked, state.ErrorSummary);
        Assert.Equal(masked ? 0 : 1, interrupts);
        Assert.Equal(!masked, state.SlotOccupied[0]);
        if (masked)
        {
            Assert.Equal(overflow, state.PrecisionError);
            Assert.Equal(overflow ? float.PositiveInfinity : MathF.ScaleB(1.0f, -140),
                BitConverter.ToSingle(host.Memory, 0));
        }
        else Assert.Equal(0, BitConverter.ToInt32(host.Memory, 0));
    }

    [Theory]
    [InlineData(0, 2.0)]
    [InlineData(1, 2.0)]
    [InlineData(2, 3.0)]
    [InlineData(3, 2.0)]
    public void Frndint_UsesControlWordAndSignalsPrecision(int mode, double expected)
    {
        var host = new Host();
        var state = new Fpu8087State { RoundingControl = mode, PrecisionMask = false };
        state.Stack[0] = 2.5;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        var interrupts = 0;
        fpu.UnmaskedErrorRaised += () => interrupts++;
        fpu.Execute(0xD9, 0xFC, default);
        Assert.Equal(expected, state.Stack[0]);
        Assert.True(state.PrecisionError);
        Assert.True(state.ErrorSummary);
        Assert.Equal(1, interrupts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FstShortReal_ReportsInexactConversionAccordingToMask(bool masked)
    {
        var host = new Host();
        var state = new Fpu8087State { PrecisionMask = masked, RoundingControl = 2 };
        state.Stack[0] = 1.0 + Math.ScaleB(1.0, -25);
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        fpu.Execute(0xD9, 0x16, new RmOperand(0, 0));
        Assert.Equal(MathF.BitIncrement(1.0f), BitConverter.ToSingle(host.Memory, 0));
        Assert.True(state.PrecisionError);
        Assert.Equal(!masked, state.ErrorSummary);
    }

    [Fact]
    public void FaddLongReal_UnmaskedDenormalLeavesDestinationUnchanged()
    {
        var host = new Host();
        host.Memory[0] = 1;
        var state = new Fpu8087State { DenormalMask = false };
        state.Stack[0] = 1;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        fpu.Execute(0xDC, 0x06, new RmOperand(0, 0));
        Assert.Equal(1, state.Stack[0]);
        Assert.True(state.DenormalError);
        Assert.True(state.ErrorSummary);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FistpOutOfRange_StoresIndefiniteOnlyWhenMasked(bool masked)
    {
        var host = new Host();
        var state = new Fpu8087State { InvalidMask = masked };
        state.Stack[0] = 32768;
        state.SlotOccupied[0] = true;
        var fpu = new Fpu8087(state, host, host);
        fpu.Execute(0xDF, 0x1E, new RmOperand(0, 0));
        Assert.True(state.InvalidError);
        Assert.Equal(!masked, state.ErrorSummary);
        Assert.Equal(!masked, state.SlotOccupied[0]);
        Assert.Equal(masked ? short.MinValue : (short)0, BitConverter.ToInt16(host.Memory, 0));
    }
}
