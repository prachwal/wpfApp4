using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

/// <summary>Czas 8087: koprocesor liczy równolegle, procesor płaci typowy czas instrukcji dopiero przy WAIT / następnym ESC.</summary>
public sealed class Fpu8087TimingTests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private static byte[] Bytes(string hex) => hex.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => Convert.ToByte(h, 16)).ToArray();

    /// <summary>Wykonuje program; zwraca takty ostatniej instrukcji (np. FWAIT).</summary>
    private static int LastInstructionCycles(string program, int instructions)
    {
        var ram = new Ram();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(ram.Memory, 0xFFFF0);
        Bytes(program).CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram);
        cpu.AttachCoprocessor(new Fpu8087(new Fpu8087State(), ram, cpu));
        cpu.Step(); // far jump
        var cycles = 0;
        for (var i = 0; i < instructions; i++) cycles = cpu.Step().Cycles;
        return cycles;
    }

    private static string Repeat(string hex, int count) => string.Join(' ', Enumerable.Repeat(hex, count));

    [Fact]
    public void FwaitAfterFld1_ShouldPayTheWholeInstructionTime()
    {
        // FLD1 (18 clocks); FWAIT = 3 + 18
        Assert.Equal(3 + 18, LastInstructionCycles("D9 E8 9B", 2));
    }

    [Fact]
    public void CpuCodeBetweenEscAndWait_ShouldOverlapWithTheCoprocessor()
    {
        // FLD1 (18); 10 x MOV AX,BX = 20 clocks of CPU work run in parallel -> FWAIT costs only its own 3
        Assert.Equal(3, LastInstructionCycles("D9 E8 " + Repeat("89 D8", 10) + " 9B", 12));
    }

    [Fact]
    public void LongInstruction_ShouldBePartlyHiddenByIndependentCpuWork()
    {
        // FLD1; FLD1; FDIV ST,ST(1) (198); 25 x MOV AX,BX = 50 clocks overlap -> FWAIT = 3 + (198 - 50)
        Assert.Equal(3 + 198 - 50, LastInstructionCycles("D9 E8 D9 E8 D8 F1 " + Repeat("89 D8", 25) + " 9B", 29));
    }

    [Theory]
    [InlineData("D9 E8 D9 E8 DE C1 9B", 4, 3 + 90)]                 // FADDP
    [InlineData("D9 E8 D9 FA 9B", 3, 3 + 183)]                      // FSQRT
    [InlineData("D9 E8 D9 E8 D8 F1 9B", 4, 3 + 198)]                // FDIV ST,ST(1)
    [InlineData("D9 E8 D9 E8 D8 C9 9B", 4, 3 + 97)]                 // FMUL ST,ST(1)
    [InlineData("D9 E8 D9 CA 9B", 3, 3 + 12)]                       // FXCH (D9 C9+i: here D9 CA)
    public void FwaitAfterAnInstruction_ShouldCostItsDatasheetTime(string program, int instructions, int expectedFwaitCycles) =>
        Assert.Equal(expectedFwaitCycles, LastInstructionCycles(program, instructions));

    [Fact]
    public void SecondEsc_ShouldWaitForTheFirstToFinish()
    {
        // two back-to-back FLD1 without FWAIT: the second ESC has to wait out the first (18) on top of its own decode cost
        var first = LastInstructionCycles("D9 E8", 1);
        var second = LastInstructionCycles("D9 E8 D9 E8", 2);
        Assert.True(second >= first + 18, $"second ESC took {second}, first {first}");
    }

    [Fact]
    public void WithoutCoprocessor_FwaitShouldStillCostThreeClocks()
    {
        var ram = new Ram();
        new byte[] { 0xEA, 0x00, 0x05, 0x00, 0x00 }.CopyTo(ram.Memory, 0xFFFF0);
        ram.Memory[0x500] = 0x9B;
        var cpu = new Cpu8086(ram, ram);
        cpu.Step();
        Assert.Equal(3, cpu.Step().Cycles);
    }
}
