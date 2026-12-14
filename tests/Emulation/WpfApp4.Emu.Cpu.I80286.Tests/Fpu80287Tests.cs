using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086.Fpu;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

public sealed class Fpu80287Tests
{
    private const int ProgramBase = 0x500;

    private sealed class Ram : IBus, IPortBus
    {
        public readonly byte[] Memory = new byte[0x100000];
        public byte Read(uint address) => Memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => Memory[address & 0xFFFFF] = value;
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }

    private sealed record Rig(Cpu80286 Cpu, Ram Ram, Fpu80287 Fpu, Fpu8087State State);

    private static Rig Create(byte[] program, bool withFpu = true, Action<Ram>? setup = null, byte[]? handler = null)
    {
        var ram = new Ram();
        byte[] reset = [0xEA, 0x00, 0x05, 0x00, 0x00]; // JMP 0000:0500 z wektora resetu F000:FFF0
        reset.CopyTo(ram.Memory, 0xFFFF0);
        program.CopyTo(ram.Memory, ProgramBase);
        if (handler is not null)
        {
            BitConverter.GetBytes((ushort)0x0600).CopyTo(ram.Memory, 0x1C); // wektor INT 7 (#NM): IP
            BitConverter.GetBytes((ushort)0x0000).CopyTo(ram.Memory, 0x1E); // CS
            handler.CopyTo(ram.Memory, 0x600);
        }
        setup?.Invoke(ram);
        var cpu = new Cpu80286(ram, ram);
        var state = new Fpu8087State();
        var fpu = new Fpu80287(state, ram, cpu);
        if (withFpu) cpu.AttachCoprocessor(fpu);
        return new Rig(cpu, ram, fpu, state);
    }

    private static void Run(Cpu80286 cpu)
    {
        for (var step = 0; step < 10_000 && !cpu.Halted; step++) cpu.Step();
        Assert.True(cpu.Halted, "program did not reach HLT");
    }

    private static void Put(Ram ram, int address, double value) => BitConverter.GetBytes(value).CopyTo(ram.Memory, address);
    private static double D(Ram ram, int address) => BitConverter.ToDouble(ram.Memory, address);
    private static ushort W(Ram ram, int address) => BitConverter.ToUInt16(ram.Memory, address);
    private static ushort Bx(Rig rig) => (ushort)rig.Cpu.Registers.First(register => register.Name == "BX").Value;

    // MOV AX,7 ; HLT – obsługa INT 7 (#NM) w testach.
    private static readonly byte[] Int7Handler = [0xB8, 0x07, 0x00, 0xF4];

    [Fact]
    public void Division_ShouldPopQuotientIntoStack()
    {
        // FLD m64 [200]=3; FLD m64 [208]=4; FDIVP ST(1),ST; FSTP m64 [300]  -> 3/4
        var rig = Create([0xDD, 0x06, 0x00, 0x02, 0xDD, 0x06, 0x08, 0x02, 0xDE, 0xF9, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => { Put(ram, 0x200, 3.0); Put(ram, 0x208, 4.0); });
        Run(rig.Cpu);
        Assert.Equal(0.75, D(rig.Ram, 0x300));
    }

    [Theory]
    [InlineData(0xE9, -1.0)] // FSUBP ST(1),ST: 3-4
    [InlineData(0xC9, 12.0)] // FMULP ST(1),ST: 3*4
    [InlineData(0xC1, 7.0)]  // FADDP ST(1),ST: 3+4
    public void PopArithmetic_ShouldMatchReference(byte opcodeModRm, double expected)
    {
        var rig = Create([0xDD, 0x06, 0x00, 0x02, 0xDD, 0x06, 0x08, 0x02, 0xDE, opcodeModRm, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => { Put(ram, 0x200, 3.0); Put(ram, 0x208, 4.0); });
        Run(rig.Cpu);
        Assert.Equal(expected, D(rig.Ram, 0x300));
    }

    [Fact]
    public void Fsqrt_ShouldMatchMathLibrary()
    {
        var rig = Create([0xDD, 0x06, 0x08, 0x02, 0xD9, 0xFA, 0xDD, 0x1E, 0x00, 0x03, 0xF4], setup: ram => Put(ram, 0x208, 4.0));
        Run(rig.Cpu);
        Assert.Equal(2.0, D(rig.Ram, 0x300));
    }

    [Fact]
    public void Fpatan_ShouldComputeAtan2OfSecondOverTop()
    {
        // ST(1)=4, ST(0)=3 -> atan(4/3)
        var rig = Create([0xDD, 0x06, 0x08, 0x02, 0xDD, 0x06, 0x00, 0x02, 0xD9, 0xF3, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => { Put(ram, 0x200, 3.0); Put(ram, 0x208, 4.0); });
        Run(rig.Cpu);
        Assert.Equal(Math.Atan2(4, 3), D(rig.Ram, 0x300));
    }

    [Fact]
    public void Fyl2x_ShouldComputeSecondTimesLog2OfTop()
    {
        // ST(1)=4 * log2(ST(0)=3)
        var rig = Create([0xDD, 0x06, 0x08, 0x02, 0xDD, 0x06, 0x00, 0x02, 0xD9, 0xF1, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => { Put(ram, 0x200, 3.0); Put(ram, 0x208, 4.0); });
        Run(rig.Cpu);
        Assert.Equal(4 * Math.Log2(3), D(rig.Ram, 0x300));
    }

    [Fact]
    public void F2xm1_ShouldComputeTwoToTheXMinusOne()
    {
        var rig = Create([0xDD, 0x06, 0x10, 0x02, 0xD9, 0xF0, 0xDD, 0x1E, 0x00, 0x03, 0xF4], setup: ram => Put(ram, 0x210, 0.5));
        Run(rig.Cpu);
        Assert.Equal(Math.Pow(2, 0.5) - 1, D(rig.Ram, 0x300));
    }

    [Fact]
    public void Fld1AndFldz_ShouldLoadConstants()
    {
        // FLD1; FLDZ; FSTP m64 [300] (0); FSTP m64 [308] (1)
        var rig = Create([0xD9, 0xE8, 0xD9, 0xEE, 0xDD, 0x1E, 0x00, 0x03, 0xDD, 0x1E, 0x08, 0x03, 0xF4]);
        Run(rig.Cpu);
        Assert.Equal(0.0, D(rig.Ram, 0x300));
        Assert.Equal(1.0, D(rig.Ram, 0x308));
    }

    [Fact]
    public void Fcom_ShouldSetConditionCodesReadableByFstswAx()
    {
        // FLD [208]=4; FLD [200]=3; FCOM ST(1) (3 < 4 -> C0); FSTSW AX
        var rig = Create([0xDD, 0x06, 0x08, 0x02, 0xDD, 0x06, 0x00, 0x02, 0xD8, 0xD1, 0xDF, 0xE0, 0xF4],
            setup: ram => { Put(ram, 0x200, 3.0); Put(ram, 0x208, 4.0); });
        Run(rig.Cpu);
        Assert.Equal(0x0100, ((ICoprocessorHost)rig.Cpu).AX & 0x4500); // C3=0, C2=0, C0=1
    }

    [Fact]
    public void Fild32AndFistp64_ShouldConvertIntegers()
    {
        // FILD m32 [220] = -123456; FISTP m64 [230]
        var rig = Create([0xDB, 0x06, 0x20, 0x02, 0xDF, 0x3E, 0x30, 0x02, 0xF4],
            setup: ram => BitConverter.GetBytes(-123456).CopyTo(ram.Memory, 0x220));
        Run(rig.Cpu);
        Assert.Equal(-123456L, BitConverter.ToInt64(rig.Ram.Memory, 0x230));
    }

    [Fact]
    public void Float32AndFloat64_ShouldRoundTripThroughStack()
    {
        // FLD m32 [240]=1.5f; FSTP m32 [244]
        var single = Create([0xD9, 0x06, 0x40, 0x02, 0xD9, 0x1E, 0x44, 0x02, 0xF4],
            setup: ram => BitConverter.GetBytes(1.5f).CopyTo(ram.Memory, 0x240));
        Run(single.Cpu);
        Assert.Equal(1.5f, BitConverter.ToSingle(single.Ram.Memory, 0x244));

        // FLD m64 [208]=-2.25; FSTP m64 [300]
        var dbl = Create([0xDD, 0x06, 0x08, 0x02, 0xDD, 0x1E, 0x00, 0x03, 0xF4], setup: ram => Put(ram, 0x208, -2.25));
        Run(dbl.Cpu);
        Assert.Equal(-2.25, D(dbl.Ram, 0x300));
    }

    [Fact]
    public void Extended80_ShouldRoundTripTenByteImage()
    {
        // 2.5 w formacie rozszerzonym: mantysa 1.01b = 9000000000000000h, wykładnik 4000h (bias 16383)
        byte[] image = [0, 0, 0, 0, 0, 0, 0, 0x90, 0x00, 0x40];
        // FLD m80 [250]; FSTP m80 [260]
        var rig = Create([0xDB, 0x2E, 0x50, 0x02, 0xDB, 0x3E, 0x60, 0x02, 0xF4],
            setup: ram => image.CopyTo(ram.Memory, 0x250));
        Run(rig.Cpu);
        Assert.Equal(image, rig.Ram.Memory[0x260..0x26A]);
    }

    [Fact]
    public void Fninit_ShouldLeaveControlWord037F()
    {
        // FNINIT; FNSTCW [300]
        var rig = Create([0xDB, 0xE3, 0xD9, 0x3E, 0x00, 0x03, 0xF4]);
        Run(rig.Cpu);
        Assert.Equal(0x037F, W(rig.Ram, 0x300));
    }

    [Fact]
    public void Fldcw_ShouldRoundTripControlWord()
    {
        // FLDCW [200]=0F7Eh; FNSTCW [300]
        var rig = Create([0xD9, 0x2E, 0x00, 0x02, 0xD9, 0x3E, 0x00, 0x03, 0xF4],
            setup: ram => BitConverter.GetBytes((ushort)0x0F7E).CopyTo(ram.Memory, 0x200));
        Run(rig.Cpu);
        Assert.Equal(0x0F7E, W(rig.Ram, 0x300));
    }

    [Fact]
    public void Feni_AndFdisi_ShouldBeNoOps()
    {
        // FNINIT; FENI; FDISI; FNSTCW [300]  -> CW bez zmian, brak wyjątku
        var rig = Create([0xDB, 0xE3, 0xDB, 0xE0, 0xDB, 0xE1, 0xD9, 0x3E, 0x00, 0x03, 0xF4]);
        Run(rig.Cpu);
        Assert.Equal(0x037F, W(rig.Ram, 0x300));
        Assert.False(rig.State.InvalidError);
    }

    [Fact]
    public void FnstenvReal_ShouldStoreRealModeImageWithOpcodeAndLinearPointers()
    {
        // DS=0040h (baza 400h); FNINIT; FLDZ; FLD1; FLD m64 [DS:10] = 3.0 (liniowo 410h); FNSTENV [DS:300] (liniowo 700h)
        byte[] head = [0xB8, 0x40, 0x00, 0x8E, 0xD8, 0xDB, 0xE3, 0xD9, 0xEE, 0xD9, 0xE8];
        byte[] program = [.. head, 0xDD, 0x06, 0x10, 0x00, 0xD9, 0x36, 0x00, 0x03, 0xF4];
        var rig = Create(program, setup: ram => Put(ram, 0x410, 3.0));
        Run(rig.Cpu);

        const int env = 0x700;
        Assert.Equal(0x037F, W(rig.Ram, env + 0));                  // CW
        Assert.Equal(0x2800, W(rig.Ram, env + 2));                  // SW: TOP=5 (trzy wciągnięcia)
        Assert.Equal(0x43FF, W(rig.Ram, env + 4));                  // TW: phys7=zero (01), phys6/5=poprawne, reszta pusta
        Assert.Equal(ProgramBase + head.Length, W(rig.Ram, env + 6)); // IP offset ostatniego rozkazu ESC (FLD)
        Assert.Equal(0x0506, W(rig.Ram, env + 8));                  // kod DD /0 (y=5, modrm 06), IP[19:16]=0
        Assert.Equal(0x0410, W(rig.Ram, env + 10));                 // offset operandu – liniowy 410h
        Assert.Equal(0x0000, W(rig.Ram, env + 12));                 // operand [19:16]=0
    }

    [Fact]
    public void FnstenvProtected_AfterFsetpm_ShouldStoreSelectorsAndNoOpcode()
    {
        // DS=0040h; FNINIT; FSETPM; FLD m64 [DS:10]; FNSTENV [DS:300]
        byte[] head = [0xB8, 0x40, 0x00, 0x8E, 0xD8, 0xDB, 0xE3, 0xDB, 0xE4];
        byte[] program = [.. head, 0xDD, 0x06, 0x10, 0x00, 0xD9, 0x36, 0x00, 0x03, 0xF4];
        var rig = Create(program, setup: ram => Put(ram, 0x410, 3.0));
        Run(rig.Cpu);

        const int env = 0x700;
        Assert.Equal(0x037F, W(rig.Ram, env + 0));
        Assert.Equal(0x3800, W(rig.Ram, env + 2));                         // TOP=7
        Assert.Equal(0x3FFF, W(rig.Ram, env + 4));                         // phys7 poprawne, reszta pusta
        Assert.Equal(ProgramBase + head.Length, W(rig.Ram, env + 6));      // offset IP
        Assert.Equal(0x0000, W(rig.Ram, env + 8));                         // selektor CS
        Assert.Equal(0x0010, W(rig.Ram, env + 10));                        // offset operandu (bez przeliczenia na 410h)
        Assert.Equal(0x0040, W(rig.Ram, env + 12));                        // selektor operandu DS
    }

    [Fact]
    public void Snapshot_ShouldRestoreProtectedEnvironmentAndCore()
    {
        var rig = Create([0xDB, 0xE4, 0xD9, 0x36, 0x00, 0x03, 0xF4]); // FSETPM; FNSTENV [300]; HLT
        rig.Cpu.Step(); // reset jump
        rig.Cpu.Step(); // FSETPM
        rig.State.IpSelector = 0x1234; rig.State.IpOffset = 0x5678;
        rig.State.DataSelector = 0x4321; rig.State.DataOffset = 0x8765;
        rig.State.Stack[0] = 3.5; rig.State.SlotOccupied[0] = true;
        var saved = rig.Fpu.Capture80287Snapshot();
        Assert.True(saved.ProtectedEnvironment);

        rig.Fpu.Reset();
        Assert.False(rig.Fpu.Capture80287Snapshot().ProtectedEnvironment);
        rig.Fpu.Restore80287Snapshot(saved);
        Assert.Equal(3.5, rig.State.Stack[0]);
        Assert.True(rig.State.SlotOccupied[0]);
        Run(rig.Cpu);
        Assert.Equal(0x5678, W(rig.Ram, 0x306));
        Assert.Equal(0x1234, W(rig.Ram, 0x308));
        Assert.Equal(0x8765, W(rig.Ram, 0x30A));
        Assert.Equal(0x4321, W(rig.Ram, 0x30C));
    }

    [Fact]
    public void Snapshot_ShouldRejectInvalidCoreBeforeChangingEnvironment()
    {
        var rig = Create([0xDB, 0xE4, 0xF4]);
        Run(rig.Cpu);
        var saved = rig.Fpu.Capture80287Snapshot();
        var invalid = saved with { Core = saved.Core with { BusyCycles = -1 }, ProtectedEnvironment = false };

        Assert.Throws<InvalidDataException>(() => rig.Fpu.Restore80287Snapshot(invalid));
        Assert.True(rig.Fpu.Capture80287Snapshot().ProtectedEnvironment);
    }

    [Fact]
    public void FnsaveFrstor_ShouldRestoreStackContents()
    {
        // FLD1; FLD m64 [200]=3; FNSAVE [400] (94 B, potem FINIT); FRSTOR [400]; FSTP [300]=3; FSTP [308]=1
        var rig = Create([0xD9, 0xE8, 0xDD, 0x06, 0x00, 0x02, 0xDD, 0x36, 0x00, 0x04, 0xDD, 0x26, 0x00, 0x04,
                0xDD, 0x1E, 0x00, 0x03, 0xDD, 0x1E, 0x08, 0x03, 0xF4],
            setup: ram => Put(ram, 0x200, 3.0));
        Run(rig.Cpu);
        Assert.Equal(3.0, D(rig.Ram, 0x300));
        Assert.Equal(1.0, D(rig.Ram, 0x308));
    }

    [Fact]
    public void Unsupported387Opcode_ShouldBeIgnoredLikeOn8087()
    {
        // FSIN (D9 FE) nie istnieje na 287 – rozkaz pomijany, sterowanie idzie dalej
        var rig = Create([0xD9, 0xFE, 0xBB, 0x34, 0x12, 0xF4]);
        Run(rig.Cpu);
        Assert.Equal(0x1234, Bx(rig));
    }

    [Fact]
    public void UnmaskedInvalid_ShouldRaiseErrorEventOnlyWhenUnmasked()
    {
        // FSQRT(-1) z maską (037Fh) – tylko flaga; z IM wyzerowaną (037Eh) – zdarzenie ERROR#
        var masked = Create([0xDD, 0x06, 0x08, 0x02, 0xD9, 0xFA, 0xF4], setup: ram => Put(ram, 0x208, -1.0));
        var maskedRaised = 0;
        masked.Fpu.UnmaskedErrorRaised += () => maskedRaised++;
        Run(masked.Cpu);
        Assert.Equal(0, maskedRaised);
        Assert.True(masked.State.InvalidError);

        var unmasked = Create([0xD9, 0x2E, 0x00, 0x02, 0xDD, 0x06, 0x08, 0x02, 0xD9, 0xFA, 0xF4],
            setup: ram => { BitConverter.GetBytes((ushort)0x037E).CopyTo(ram.Memory, 0x200); Put(ram, 0x208, -1.0); });
        var unmaskedRaised = 0;
        unmasked.Fpu.UnmaskedErrorRaised += () => unmaskedRaised++;
        Run(unmasked.Cpu);
        Assert.Equal(1, unmaskedRaised);
    }

    [Fact]
    public void EscWithEm_ShouldRaiseNoMathFaultInt7AndSaveEscAddress()
    {
        // MOV SP,0800h; MOV AX,4; LMSW AX (EM); FNINIT -> #NM (INT 7); IP na stosie wskazuje FNINIT
        byte[] program = [0xBC, 0x00, 0x08, 0xB8, 0x04, 0x00, 0x0F, 0x01, 0xF0, 0xDB, 0xE3, 0xF4];
        var rig = Create(program, handler: Int7Handler);
        Run(rig.Cpu);

        Assert.Equal(7, ((ICoprocessorHost)rig.Cpu).AX);
        Assert.Equal(ProgramBase + 9, W(rig.Ram, 0x7FA));
    }

    [Fact]
    public void WaitWithMpAndTs_ShouldRaiseInt7()
    {
        // MOV AX,0Ah (MP|TS); LMSW AX; WAIT -> INT 7
        byte[] program = [0xB8, 0x0A, 0x00, 0x0F, 0x01, 0xF0, 0x9B, 0xF4];
        var rig = Create(program, handler: Int7Handler);
        Run(rig.Cpu);
        Assert.Equal(7, ((ICoprocessorHost)rig.Cpu).AX);
    }

    [Fact]
    public void WaitWithEmOnly_ShouldNotFault()
    {
        // MOV AX,4 (EM); LMSW AX; WAIT; MOV BX,1234h -> bez #NM (286: WAIT zgłasza tylko MP&TS)
        byte[] program = [0xB8, 0x04, 0x00, 0x0F, 0x01, 0xF0, 0x9B, 0xBB, 0x34, 0x12, 0xF4];
        var rig = Create(program);
        Run(rig.Cpu);
        Assert.Equal(0x1234, Bx(rig));
    }

    [Fact]
    public void Fprem_ShouldClearC2AndReportQuotientBits()
    {
        // FLD m64 [208]=0.5 ; FLD m64 [200]=1.3 ; FXAM (C2=1) ; FPREM ; FNSTSW [310] ; FSTP m64 [300] ; HLT
        // 1,3 / 0,5: iloraz obcięty = 2 (Q2 Q1 Q0 = 010 -> C0=0, C3=1, C1=0), C2=0, reszta 0,3. Pętla sin/cos z Borland C czeka na C2=0.
        var rig = Create([0xDD, 0x06, 0x08, 0x02, 0xDD, 0x06, 0x00, 0x02, 0xD9, 0xE5, 0xD9, 0xF8, 0xDD, 0x3E, 0x10, 0x03, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => { Put(ram, 0x200, 1.3); Put(ram, 0x208, 0.5); });
        Run(rig.Cpu);
        var status = W(rig.Ram, 0x310);
        Assert.Equal(0.3, D(rig.Ram, 0x300), 12);
        Assert.Equal(0, status & 0x0400); // C2
        Assert.Equal(0x4000, status & 0x4000); // C3 = Q1
        Assert.Equal(0, status & 0x0100); // C0 = Q2
        Assert.Equal(0, status & 0x0200); // C1 = Q0
    }

    [Fact]
    public void SegmentOverridePrefix_ShouldApplyToExtendedLoad_AfterWait()
    {
        // MOV AX,1000h ; MOV DS,AX ; WAIT ; CS: FLD TBYTE [0520] ; FSTP m64 ES:... niżej: FSTP m64 [0300] (DS=1000h, zapis do 1000:0300)
        // Stała π/4 leży w segmencie kodu (CS=0): Borland C ładuje ją tak w sin/cos (9B 2E DB 2E disp16); DS wskazuje inny segment.
        byte[] pi4 = [0x35, 0xC2, 0x68, 0x21, 0xA2, 0xDA, 0x0F, 0xC9, 0xFE, 0x3F];
        var rig = Create([0xB8, 0x00, 0x10, 0x8E, 0xD8, 0x9B, 0x2E, 0xDB, 0x2E, 0x20, 0x05, 0xDD, 0x1E, 0x00, 0x03, 0xF4],
            setup: ram => pi4.CopyTo(ram.Memory, 0x520));
        Run(rig.Cpu);
        Assert.Equal(Math.PI / 4, D(rig.Ram, 0x10300), 12);
    }
}
