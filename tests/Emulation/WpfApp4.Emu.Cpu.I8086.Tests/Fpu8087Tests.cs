using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed class Fpu8087Tests
{
    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private static (Cpu8086 Cpu, Ram Ram) Create(byte[] program, bool withFpu = true)
    {
        var ram = new Ram();
        byte[] reset = [0xEA, 0x00, 0x05, 0x00, 0x00]; // JMP 0000:0500 from the reset vector F000:FFF0
        reset.CopyTo(ram.Memory, 0xFFFF0);
        program.CopyTo(ram.Memory, 0x500);
        var cpu = new Cpu8086(ram, ram);
        if (withFpu) cpu.AttachCoprocessor(new Fpu8087(new Fpu8087State(), ram, cpu));
        return (cpu, ram);
    }

    private static void Run(Cpu8086 cpu)
    {
        for (var step = 0; step < 10_000 && !cpu.Halted; step++) cpu.Step();
        Assert.True(cpu.Halted, "program did not reach HLT");
    }

    private static double ReadDouble(Ram ram, int address) => BitConverter.ToDouble(ram.Memory, address);

    [Fact]
    public void FloatingPoint_ShouldAddTwoAndStoreAsDouble()
    {
        // FLD1; FLD1; FADDP ST(1),ST; FSTP QWORD [0100h]; HLT
        var (cpu, ram) = Create([0xD9, 0xE8, 0xD9, 0xE8, 0xDE, 0xC1, 0xDD, 0x1E, 0x00, 0x01, 0xF4]);
        Run(cpu);
        Assert.Equal(2.0, ReadDouble(ram, 0x100));
    }

    [Fact]
    public void FloatingPoint_ShouldLoadComputeSquareRootAndStore()
    {
        // FLD QWORD [0200h]; FSQRT; FSTP QWORD [0208h]; HLT
        var (cpu, ram) = Create([0xDD, 0x06, 0x00, 0x02, 0xD9, 0xFA, 0xDD, 0x1E, 0x08, 0x02, 0xF4]);
        BitConverter.GetBytes(9.0).CopyTo(ram.Memory, 0x200);
        Run(cpu);
        Assert.Equal(3.0, ReadDouble(ram, 0x208));
    }

    [Fact]
    public void FloatingPoint_ShouldConvertIntegersBothWays()
    {
        // FILD WORD [0210h]; FIMUL WORD [0212h]; FISTP WORD [0214h]; HLT   (7 * -6)
        var (cpu, ram) = Create([0xDF, 0x06, 0x10, 0x02, 0xDE, 0x0E, 0x12, 0x02, 0xDF, 0x1E, 0x14, 0x02, 0xF4]);
        BitConverter.GetBytes((short)7).CopyTo(ram.Memory, 0x210);
        BitConverter.GetBytes((short)-6).CopyTo(ram.Memory, 0x212);
        Run(cpu);
        Assert.Equal(-42, BitConverter.ToInt16(ram.Memory, 0x214));
    }

    [Fact]
    public void FninitAndFnstswAx_ShouldReturnClearStatusWord_AsBiosDetectionDoes()
    {
        // MOV AX,0FFFFh; FNINIT; FNSTSW AX; HLT  -> a present 8087 leaves AX = 0 (no exception flags, TOP = 0)
        var (cpu, _) = Create([0xB8, 0xFF, 0xFF, 0xDB, 0xE3, 0xDF, 0xE0, 0xF4]);
        Run(cpu);
        Assert.Equal(0, ((ICoprocessorHost)cpu).AX);
    }

    [Fact]
    public void WithoutCoprocessor_EscShouldNotChangeAxAndStillConsumeItsOperand()
    {
        // MOV AX,0FFFFh; FNINIT; FNSTSW AX; MOV BX,1234h; HLT -> no 8087: AX unchanged, decoding stays in sync
        var (cpu, _) = Create([0xB8, 0xFF, 0xFF, 0xDB, 0xE3, 0xDF, 0xE0, 0xBB, 0x34, 0x12, 0xF4], withFpu: false);
        Run(cpu);
        Assert.Equal(0xFFFF, ((ICoprocessorHost)cpu).AX);
        Assert.Equal(0x1234, cpu.Registers.First(register => register.Name == "BX").Value);
    }

    // Projektywna nieskończoność (CW=037Fh, IC=0): +inf i -inf porównują się jako równe (C3=1). Tak zachowuje się 8087 (Landmark wykrywa 387 po tej różnicy).
    [Fact]
    public void Compare_ProjectiveMode_OppositeInfinitiesAreEqual()
    {
        // FINIT; FLD1; FLDZ; FDIVR ST,ST(1) (= +inf); FLD ST(0); FCHS (= -inf); FCOM ST(1); FSTSW AX; HLT
        var (cpu, _) = Create([0x9B, 0xDB, 0xE3, 0xD9, 0xE8, 0xD9, 0xEE, 0xD8, 0xF9, 0xD9, 0xC0, 0xD9, 0xE0, 0xD8, 0xD1, 0xDF, 0xE0, 0xF4]);
        Run(cpu);
        Assert.Equal(0x4000, ((ICoprocessorHost)cpu).AX & 0x4500); // C3=1, C2=0, C0=0
    }

    // Afiniczna nieskończoność (IC=1, CW=137Fh): -inf < +inf, czyli C0=1 (tak robi 387).
    [Fact]
    public void Compare_AffineMode_NegativeInfinityIsLess()
    {
        // FLDCW [0200h] (137Fh); FLD1; FLDZ; FDIVR ST,ST(1) (= +inf); FLD ST(0); FCHS (= -inf); FCOM ST(1); FSTSW AX; HLT
        var (cpu, ram) = Create([0xD9, 0x2E, 0x00, 0x02, 0xD9, 0xE8, 0xD9, 0xEE, 0xD8, 0xF9, 0xD9, 0xC0, 0xD9, 0xE0, 0xD8, 0xD1, 0xDF, 0xE0, 0xF4]);
        ram.Memory[0x200] = 0x7F;
        ram.Memory[0x201] = 0x13;
        Run(cpu);
        Assert.Equal(0x0100, ((ICoprocessorHost)cpu).AX & 0x4500); // C3=0, C2=0, C0=1
    }
}