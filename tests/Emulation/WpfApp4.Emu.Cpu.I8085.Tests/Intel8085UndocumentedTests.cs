using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8085.Tests;

/// <summary>
/// Nieudokumentowane opkody 8085 (DSUB, ARHL, RDEL, LDHI, LDSI, SHLX, LHLX, JNK, JK, RSTV) oraz flagi V (bit 1)
/// i K (bit 5). Źródła: MAME i8085.cpp (kodowanie, stany T), „Undocumented 8085 Instructions" (badania realnego
/// układu, electronicerror.blogspot.com 2007); wartości oczekiwane w testach policzone z tych opisów.
/// </summary>
public sealed class Intel8085UndocumentedTests
{
    private const int Sp = 0x200;

    // Bity nieudokumentowanych flag 8085: V na bicie 1 (w miejscu stałej jedynki 8080), K (X5) na bicie 5.
    private const byte Overflow = 0x02, KFlag = 0x20;
    private const byte Zero = 0x40, Parity = 0x04, Carry = 0x01, Sign = 0x80, AuxiliaryCarry = 0x10;

    [Fact]
    public void Dsub_SubtractsBcFromHl()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x1234);
        SetPair(cpu, "BC", 0x1111);
        Assert.Equal(10, StepCode(cpu, bus, 0x08));
        Assert.Equal(0x0123, GetPair(cpu, "HL"));
        Assert.Equal(0, GetFlags(cpu) & (Carry | Overflow)); // bez pożyczki i bez nadmiaru
        Assert.Equal(0, GetFlags(cpu) & (Sign | Zero | Parity | AuxiliaryCarry));
    }

    [Fact]
    public void Dsub_BorrowAndParity()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x0100);
        SetPair(cpu, "BC", 0x0001);
        StepCode(cpu, bus, 0x08);
        Assert.Equal(0x00FF, GetPair(cpu, "HL"));
        var f = GetFlags(cpu);
        Assert.Equal(Parity, f & (Carry | Parity)); // pożyczka zatrzymana w bajcie niskim: CY=0; 0xFF parzysty
        Assert.Equal(0, f & Sign);
    }

    [Fact]
    public void Dsub_SetsOverflowOnSignedUnderflow()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x8000);
        SetPair(cpu, "BC", 0x0001);
        StepCode(cpu, bus, 0x08);
        Assert.Equal(0x7FFF, GetPair(cpu, "HL"));
        var f = GetFlags(cpu);
        Assert.Equal(Overflow | AuxiliaryCarry, f & (Overflow | AuxiliaryCarry)); // 0x8000-1 przekracza zakres U2 i pożycza z bitu 3
        Assert.Equal(0, f & (Sign | Carry));
    }

    [Fact]
    public void Dsub_ZeroWhenWholeResultIsZero()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x0080);
        SetPair(cpu, "BC", 0x0080);
        StepCode(cpu, bus, 0x08);
        Assert.Equal(0, GetPair(cpu, "HL"));
        Assert.Equal(Zero, GetFlags(cpu) & Zero);
    }

    [Fact]
    public void Arhl_ShiftsRightKeepingSign()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x8001);
        SetFlags(cpu, AuxiliaryCarry); // inne flagi bez zmian
        Assert.Equal(7, StepCode(cpu, bus, 0x10));
        Assert.Equal(0xC000, GetPair(cpu, "HL")); // bit 15 zachowany (znak)
        Assert.Equal(AuxiliaryCarry | Carry, GetFlags(cpu) & (AuxiliaryCarry | Carry)); // CY = stary bit 0
    }

    [Fact]
    public void Rdel_RotatesLeftThroughCarry()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "DE", 0xC000);
        SetFlags(cpu, 0); // CY=0 (bity V/K też wyzerowane)
        Assert.Equal(10, StepCode(cpu, bus, 0x18));
        Assert.Equal(0x8000, GetPair(cpu, "DE"));
        Assert.Equal(Carry, GetFlags(cpu) & Carry); // CY = stary bit 15
        Assert.Equal(0, GetFlags(cpu) & Overflow); // nowy bit 15 zgodny z nowym CY
    }

    [Fact]
    public void Rdel_SetsOverflowWhenSignChangesAgainstCarry()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "DE", 0x4000);
        SetFlags(cpu, Carry); // stary CY = 1
        StepCode(cpu, bus, 0x18);
        Assert.Equal(0x8001, GetPair(cpu, "DE"));
        Assert.Equal(Overflow, GetFlags(cpu) & (Overflow | Carry)); // CY=0 (stary bit 15), V: bit 15 != CY
    }

    [Fact]
    public void Ldhi_LoadsDeWithHlPlusImmediate()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "HL", 0x1000);
        SetFlags(cpu, Carry); // flagi bez zmian (za MAME)
        Assert.Equal(10, StepCode(cpu, bus, 0x28, 0x23));
        Assert.Equal(0x1023, GetPair(cpu, "DE"));
        Assert.Equal(0x1000, GetPair(cpu, "HL"));
        Assert.Equal(Carry, GetFlags(cpu) & Carry);
    }

    [Fact]
    public void Ldsi_LoadsDeWithSpPlusImmediate()
    {
        var (cpu, bus) = Create();
        Assert.Equal(10, StepCode(cpu, bus, 0x38, 0x05));
        Assert.Equal(Sp + 0x05, GetPair(cpu, "DE"));
    }

    [Fact]
    public void Shlx_WritesHlThroughDe()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "DE", 0x1234);
        SetPair(cpu, "HL", 0xABCD);
        Assert.Equal(10, StepCode(cpu, bus, 0xD9));
        Assert.Equal(0xCD, bus.Memory[0x1234]);
        Assert.Equal(0xAB, bus.Memory[0x1235]);
    }

    [Fact]
    public void Lhlx_ReadsHlThroughDe()
    {
        var (cpu, bus) = Create();
        SetPair(cpu, "DE", 0x1234);
        bus.Memory[0x1234] = 0x34;
        bus.Memory[0x1235] = 0x12;
        Assert.Equal(10, StepCode(cpu, bus, 0xED));
        Assert.Equal(0x1234, GetPair(cpu, "HL"));
    }

    [Fact]
    public void Rstv_IsSixStatesWithoutOverflow()
    {
        var (cpu, bus) = Create();
        SetFlags(cpu, 0); // V=0
        Assert.Equal(6, StepCode(cpu, bus, 0xCB, 0x00, 0x30));
        Assert.Equal(0x0101, cpu.GetRegister("PC")); // następna instrukcja
        Assert.Equal(Sp, cpu.GetRegister("SP"));
    }

    [Fact]
    public void Rstv_RestartsAt0040WhenOverflowSet()
    {
        var (cpu, bus) = Create();
        SetFlags(cpu, Overflow);
        Assert.Equal(12, StepCode(cpu, bus, 0xCB));
        Assert.Equal(0x0040, cpu.GetRegister("PC"));
        Assert.Equal(Sp - 2, cpu.GetRegister("SP"));
        Assert.Equal(0x01, bus.Memory[Sp - 2]); // powrót na 0x0101
        Assert.Equal(0x01, bus.Memory[Sp - 1]);
    }

    [Fact]
    public void Jnk_JumpsOnlyWhenKClear()
    {
        var (cpu, bus) = Create();
        SetFlags(cpu, 0); // K=0
        Assert.Equal(10, StepCode(cpu, bus, 0xDD, 0x00, 0x30));
        Assert.Equal(0x3000, cpu.GetRegister("PC"));

        SetFlags(cpu, KFlag);
        Assert.Equal(7, StepCode(cpu, bus, 0xDD, 0x00, 0x30)); // adres i tak jest pobierany
        Assert.Equal(0x0103, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Jk_JumpsOnlyWhenKSet()
    {
        var (cpu, bus) = Create();
        SetFlags(cpu, KFlag);
        Assert.Equal(10, StepCode(cpu, bus, 0xFD, 0x00, 0x30));
        Assert.Equal(0x3000, cpu.GetRegister("PC"));

        SetFlags(cpu, 0);
        Assert.Equal(7, StepCode(cpu, bus, 0xFD, 0x00, 0x30)); // adres i tak jest pobierany
        Assert.Equal(0x0103, cpu.GetRegister("PC"));
    }

    [Fact]
    public void Snapshot_KeepsUndocumentedFlagBits()
    {
        var (cpu, bus) = Create();
        SetFlags(cpu, Overflow | KFlag | Carry);
        var restored = new Intel8085Cpu(bus, new NullPorts());
        restored.Restore(cpu.Capture());
        Assert.Equal(Overflow | KFlag | Carry, GetFlags(restored) & (Overflow | KFlag | Carry));
    }

    [Fact]
    public void DocumentedInstructions_KeepEightyEightyFlagLayout()
    {
        // Po nieudokumentowanej instrukcji zwykła instrukcja wraca do układu flag 8080: bit 1 = 1, bit 5 = 0.
        var (cpu, bus) = Create();
        SetFlags(cpu, Overflow | KFlag);
        RunCode(cpu, bus, 0x3E, 0x80, 0xB7); // MVI A,80h; ORA A (S=1)
        var f = GetFlags(cpu);
        Assert.Equal(Overflow, f & Overflow); // bit 1 z powrotem stała jedynka
        Assert.Equal(0, f & KFlag);
        Assert.Equal(Sign, f & Sign);
    }

    private static byte GetFlags(Intel8085Cpu cpu) => (byte)cpu.GetRegister("F");

    // Bezpośredni zapis bajtu flag (pole internal): SetRegister("F") normalizuje do układu 8080,
    // a nieudokumentowane instrukcje definiują własny układ (V na bicie 1, K na bicie 5).
    private static void SetFlags(Intel8085Cpu cpu, byte flags) => cpu.Flags = flags;

    private static int GetPair(Intel8085Cpu cpu, string pair) => pair switch
    {
        "BC" => ((int)cpu.GetRegister("B") << 8) | (int)cpu.GetRegister("C"),
        "DE" => ((int)cpu.GetRegister("D") << 8) | (int)cpu.GetRegister("E"),
        "HL" => ((int)cpu.GetRegister("H") << 8) | (int)cpu.GetRegister("L"),
        "SP" => (int)cpu.GetRegister("SP"),
        _ => throw new ArgumentException(pair),
    };

    private static void SetPair(Intel8085Cpu cpu, string pair, int value)
    {
        cpu.SetRegister(pair switch { "BC" => "B", "DE" => "D", "HL" => "H", _ => throw new ArgumentException(pair) }, (value >> 8) & 0xFF);
        cpu.SetRegister(pair switch { "BC" => "C", "DE" => "E", "HL" => "L", _ => throw new ArgumentException(pair) }, value & 0xFF);
    }

    private static (Intel8085Cpu Cpu, Ram Bus) Create()
    {
        var bus = new Ram();
        var cpu = new Intel8085Cpu(bus, new NullPorts());
        cpu.SetRegister("SP", Sp);
        return (cpu, bus);
    }

    private static int StepCode(Intel8085Cpu cpu, Ram bus, params byte[] code)
    {
        Array.Clear(bus.Memory, 0x100, 16);
        code.CopyTo(bus.Memory, 0x100);
        cpu.SetRegister("PC", 0x100);
        return cpu.Step().Cycles;
    }

    private static void RunCode(Intel8085Cpu cpu, Ram bus, params byte[] code)
    {
        Array.Clear(bus.Memory, 0x100, 16);
        code.CopyTo(bus.Memory, 0x100);
        cpu.SetRegister("PC", 0x100);
        while (cpu.GetRegister("PC") != 0x100 + code.Length) cpu.Step();
    }

    private sealed class Ram : IBus
    {
        public byte[] Memory { get; } = new byte[0x10000];

        public byte Read(uint address) => Memory[address & 0xFFFF];

        public void Write(uint address, byte value) => Memory[address & 0xFFFF] = value;
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;

        public void Out(ushort port, byte value)
        {
        }
    }
}
