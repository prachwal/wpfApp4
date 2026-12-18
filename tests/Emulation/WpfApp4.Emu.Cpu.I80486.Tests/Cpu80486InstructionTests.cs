using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80486.Tests;

public sealed class Cpu80486InstructionTests
{
    [Fact]
    public void Bswap_ShouldReverseDwordWithoutChangingFlags()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xC8]);
        cpu.SetRegister("EAX", 0x12345678);
        cpu.SetRegister("EFLAGS", 0x8D7);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0x78563412);
        cpu.GetRegister("EFLAGS").Should().Be(0x8D7);
    }

    [Theory]
    [InlineData("EAX", 0xD7)]
    [InlineData("ECX", 0xD7)]
    [InlineData("EDX", 0xD7)]
    [InlineData("EBX", 0xD7)]
    [InlineData("ESP", 0xD7)]
    [InlineData("EBP", 0xD7)]
    [InlineData("ESI", 0xD7)]
    [InlineData("EDI", 0xD7)]
    public void Bswap_ShouldReverseEachGeneralRegister(string register, int flags)
    {
        var index = register switch { "EAX" => 0, "ECX" => 1, "EDX" => 2, "EBX" => 3, "ESP" => 4, "EBP" => 5, "ESI" => 6, _ => 7 };
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, (byte)(0xC8 + index)]);
        cpu.SetRegister(register, 0x12345678);
        cpu.SetRegister("EFLAGS", (uint)flags);

        cpu.Step();

        cpu.GetRegister(register).Should().Be(0x78563412);
        cpu.GetRegister("EFLAGS").Should().Be((uint)flags);
    }

    [Fact]
    public void Bswap_OperandSizePrefix_ShouldStillReverseFullDword()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x0F, 0xC8]);
        cpu.SetRegister("EAX", 0x12345678);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0x78563412);
    }

    [Fact]
    public void Bswap_WithLockPrefix_ShouldRaiseUd()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0xF0, 0x0F, 0xC8]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Fact]
    public void Xadd_Register_ShouldExchangeOldDestinationAndStoreSum()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x0F, 0xC1, 0xC1]); // XADD ECX,EAX
        cpu.SetRegister("EAX", 3);
        cpu.SetRegister("ECX", 4);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(4);
        cpu.GetRegister("ECX").Should().Be(7);
    }

    [Fact]
    public void Xadd_SameRegister_ShouldDoubleValue()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x0F, 0xC1, 0xC0]);
        cpu.SetRegister("EAX", 0x80000000);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0);
        (cpu.GetRegister("EFLAGS") & 0x841).Should().Be(0x841); // OF, ZF, CF
    }

    [Fact]
    public void Xadd_Byte_ShouldUpdateDestinationSourceAndArithmeticFlags()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xC0, 0xE3]); // XADD BL,AH
        cpu.SetRegister("EAX", 0x0109);
        cpu.SetRegister("EBX", 0x20FF);

        cpu.Step();

        cpu.GetRegister("BL").Should().Be(0);
        cpu.GetRegister("AH").Should().Be(0xFF);
        (cpu.GetRegister("EFLAGS") & 0x8D5).Should().Be(0x55); // CF, PF, AF and ZF
    }

    [Fact]
    public void Xadd_Word_ShouldSetSignedOverflowAndPreserveUpperHalves()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xC1, 0xCB]); // XADD BX,CX
        cpu.SetRegister("EBX", 0xAAAA0001);
        cpu.SetRegister("ECX", 0xBBBB7FFF);

        cpu.Step();

        cpu.GetRegister("BX").Should().Be(0x8000);
        cpu.GetRegister("CX").Should().Be(1);
        cpu.GetRegister("EBX").Should().Be(0xAAAA8000);
        cpu.GetRegister("ECX").Should().Be(0xBBBB0001);
        (cpu.GetRegister("EFLAGS") & 0x890).Should().Be(0x890); // OF, SF, AF
    }

    [Fact]
    public void Xadd_Byte_ShouldMatchArithmeticForEveryOperandPair()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xC0, 0xD8]); // XADD AL,BL
        for (int a = 0; a < 256; a++)
        for (int b = 0; b < 256; b++)
        {
            cpu.SetRegister("EIP", 0x100);
            cpu.SetRegister("EAX", (uint)(0x123400 | a));
            cpu.SetRegister("EBX", (uint)(0x567800 | b));
            cpu.Step();
            int sum = (a + b) & 255;
            int flags = (a + b > 255 ? 1 : 0)
                | ((System.Numerics.BitOperations.PopCount((uint)sum) & 1) == 0 ? 4 : 0)
                | ((a & 15) + (b & 15) > 15 ? 16 : 0)
                | (sum == 0 ? 64 : 0) | (sum & 128)
                | (((~(a ^ b) & (a ^ sum)) & 128) != 0 ? 0x800 : 0);
            Assert.Equal((uint)(0x123400 | sum), cpu.GetRegister("EAX"));
            Assert.Equal((uint)(0x567800 | a), cpu.GetRegister("EBX"));
            Assert.Equal((uint)flags, cpu.GetRegister("EFLAGS") & 0x8D5);
        }
    }

    [Fact]
    public void Cmpxchg_Byte_ShouldMatchComparisonForEveryOperandPair()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xB0, 0xCB]); // CMPXCHG BL,CL
        for (int a = 0; a < 256; a++)
        for (int b = 0; b < 256; b++)
        {
            cpu.SetRegister("EIP", 0x100);
            cpu.SetRegister("EAX", (uint)(0x123400 | a));
            cpu.SetRegister("EBX", (uint)(0x567800 | b));
            cpu.SetRegister("ECX", 0x9A);
            cpu.Step();
            int difference = (a - b) & 255;
            int flags = (a < b ? 1 : 0)
                | ((System.Numerics.BitOperations.PopCount((uint)difference) & 1) == 0 ? 4 : 0)
                | (((a ^ b ^ difference) & 16) != 0 ? 16 : 0)
                | (difference == 0 ? 64 : 0) | (difference & 128)
                | ((((a ^ b) & (a ^ difference)) & 128) != 0 ? 0x800 : 0);
            Assert.Equal((uint)(0x123400 | (a == b ? a : b)), cpu.GetRegister("EAX"));
            Assert.Equal((uint)(0x567800 | (a == b ? 0x9A : b)), cpu.GetRegister("EBX"));
            Assert.Equal((uint)flags, cpu.GetRegister("EFLAGS") & 0x8D5);
        }
    }

    [Fact]
    public void Cmpxchg_Mismatch_ShouldIssueMemoryWriteWithOriginalValue()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX, [0xF0, 0x0F, 0xB0, 0x0F]); // LOCK CMPXCHG [BX],CL
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("EAX", 3);
        cpu.SetRegister("ECX", 9);
        bus.Put(0x200, 7u);
        cpu.Step();
        Assert.Equal(1, bus.WritesTo0200);
        Assert.Equal(7u, bus.Get(0x200));
        Assert.Equal(7u, cpu.GetRegister("EAX"));
        Assert.Equal(0u, cpu.GetRegister("EFLAGS") & 0x40);
    }

    [Fact]
    public void Xadd_LockMemory_ShouldUpdateMemoryAndSourceRegister()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX, [0xF0, 0x66, 0x0F, 0xC1, 0x08]); // LOCK XADD [BX+SI],ECX
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("ECX", 5);
        bus.Put(0x200, 7u);

        cpu.Step();

        bus.Get(0x200).Should().Be(12);
        cpu.GetRegister("ECX").Should().Be(7);
        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void Cmpxchg_LockMemory_ShouldReplaceMatchingDestination()
    {
        var (cpu, bus) = Create(Cpu80386Model.I80486DX, [0xF0, 0x66, 0x0F, 0xB1, 0x08]); // LOCK CMPXCHG [BX+SI],ECX
        cpu.SetRegister("BX", 0x200);
        cpu.SetRegister("EAX", 7);
        cpu.SetRegister("ECX", 5);
        bus.Put(0x200, 7u);

        cpu.Step();

        bus.Get(0x200).Should().Be(5);
        cpu.GetRegister("EAX").Should().Be(7);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0x40);
        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void LockXadd_Register_ShouldRaiseUd()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0xF0, 0x66, 0x0F, 0xC1, 0xC1]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Fact]
    public void LockCmpxchg_Register_ShouldRaiseUd()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0xF0, 0x66, 0x0F, 0xB1, 0xC1]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Theory]
    [InlineData(5u, 5u, 9u, 9u, 5u, true)]
    [InlineData(3u, 5u, 9u, 5u, 5u, false)]
    public void Cmpxchg_Register_ShouldExchangeOnlyWhenAccumulatorMatches(uint accumulator, uint destination, uint source,
        uint expectedDestination, uint expectedAccumulator, bool equal)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x0F, 0xB1, 0xCB]); // CMPXCHG EBX,ECX
        cpu.SetRegister("EAX", accumulator);
        cpu.SetRegister("EBX", destination);
        cpu.SetRegister("ECX", source);

        cpu.Step();

        cpu.GetRegister("EBX").Should().Be(expectedDestination);
        cpu.GetRegister("EAX").Should().Be(expectedAccumulator);
        ((cpu.GetRegister("EFLAGS") & 0x40) != 0).Should().Be(equal);
    }

    [Fact]
    public void Cmpxchg_Byte_ShouldUseAhAsSourceAndAlAsAccumulator()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xB0, 0xE3]); // CMPXCHG BL,AH
        cpu.SetRegister("EAX", 0x0509);
        cpu.SetRegister("EBX", 0x20);

        cpu.Step();

        cpu.GetRegister("BL").Should().Be(0x20);
        cpu.GetRegister("AL").Should().Be(0x20);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0);
    }

    [Fact]
    public void Cmpxchg_Word_ShouldWriteSourceWhenAccumulatorMatches()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0xB1, 0xCB]); // CMPXCHG BX,CX
        cpu.SetRegister("EAX", 0x12340005);
        cpu.SetRegister("EBX", 0xAAAA0005);
        cpu.SetRegister("ECX", 0xBBBB9876);

        cpu.Step();

        cpu.GetRegister("EBX").Should().Be(0xAAAA9876);
        cpu.GetRegister("EAX").Should().Be(0x12340005);
        (cpu.GetRegister("EFLAGS") & 0x40).Should().Be(0x40);
    }

    [Fact]
    public void Cmpxchg_DwordMismatch_ShouldSetSubtractionFlagsAndLoadDestination()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x66, 0x0F, 0xB1, 0xCB]); // CMPXCHG EBX,ECX
        cpu.SetRegister("EAX", 0x80000000);
        cpu.SetRegister("EBX", 1);
        cpu.SetRegister("ECX", 5);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(1);
        (cpu.GetRegister("EFLAGS") & 0x8D5).Should().Be(0x814); // OF, PF, AF
    }

    [Theory]
    [InlineData(0xC0)] // XADD byte
    [InlineData(0xC1)] // XADD word
    [InlineData(0xB0)] // CMPXCHG byte
    [InlineData(0xB1)] // CMPXCHG word
    public void XaddAndCmpxchg_ShouldRaiseUdOn386(byte opcode)
    {
        var (cpu, _) = Create(Cpu80386Model.I80386DX, [0x0F, opcode, 0xC1]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    public void CacheMaintenanceInstructions_ShouldExecuteWithoutCacheModel(byte opcode)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, opcode]);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    public void CacheMaintenanceInstructions_ShouldRequireCplZero(byte opcode)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, opcode]);
        SetCpl3(cpu);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    public void CacheMaintenanceInstructions_ShouldFaultInVirtual8086Mode(byte opcode)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, opcode]);
        SetCpl3(cpu);
        cpu.State.RawEflags |= 0x20000;

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    public void CacheMaintenanceInstructions_ShouldRejectLockPrefix(byte opcode)
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0xF0, 0x0F, opcode]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Fact]
    public void Invlpg_UnmappedMemoryOperand_ShouldNotPageFault()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0x01, 0x38]); // INVLPG [BX+SI]
        cpu.SetRegister("BX", 0x7000);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void Invlpg_RegisterOperand_ShouldRaiseUd()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0x01, 0xF8]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Fact]
    public void Invlpg_ShouldRequireCplZero()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0x01, 0x38]);
        SetCpl3(cpu);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
    }

    [Fact]
    public void Invlpg_ShouldFaultInVirtual8086Mode()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0x0F, 0x01, 0x38]);
        SetCpl3(cpu);
        cpu.State.RawEflags |= 0x20000;

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
    }

    [Fact]
    public void Invlpg_ShouldRejectLockPrefix()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX, [0xF0, 0x0F, 0x01, 0x38]);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x09)]
    [InlineData(0x01)] // INVLPG /7
    public void CacheAndTlbInstructions_ShouldRaiseUdOn386(byte opcode)
    {
        var instruction = opcode == 0x01 ? new byte[] { 0x0F, 0x01, 0x38 } : [0x0F, opcode];
        var (cpu, _) = Create(Cpu80386Model.I80386DX, instruction);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    [Fact]
    public void Cpuid_ShouldReturnIntelVendorAnd486Dx2Signature()
    {
        var (cpu, _) = Create(Cpu80386Model.I80486DX2, [0x0F, 0xA2]);
        cpu.SetRegister("EAX", 0);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(1);
        cpu.GetRegister("EBX").Should().Be(0x756E6547);
        cpu.GetRegister("EDX").Should().Be(0x49656E69);
        cpu.GetRegister("ECX").Should().Be(0x6C65746E);
        cpu.SetRegister("EAX", 1);
        cpu.SetRegister("EIP", 0x100);
        cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0x430);
        cpu.GetRegister("EDX").Should().Be(1);
    }

    [Theory]
    [InlineData(Cpu80386Model.I80386DX, 0x0FC8)]
    [InlineData(Cpu80386Model.I80486SX, 0x0FA2)]
    [InlineData(Cpu80386Model.I80486DX, 0x0FA2)]
    public void Unsupported486Instruction_ShouldRaiseUd(Cpu80386Model model, int opcode)
    {
        var code = opcode == 0x0FC8 ? new byte[] { 0x0F, 0xC8 } : new byte[] { 0x0F, 0xA2 };
        var (cpu, _) = Create(model, code);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(6);
    }

    private static (Cpu80386 Cpu, FlatBus Bus) Create(Cpu80386Model model, byte[] program)
    {
        var bus = new FlatBus();
        var cpu = new Cpu80386(bus, new NullPorts(), model);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("ESP", 0x8000);
        bus.Put(0x100, program);
        return (cpu, bus);
    }

    private static void SetCpl3(Cpu80386 cpu)
    {
        cpu.State.CR0 |= 1;
        cpu.State.CS = 0x1B;
        cpu.State.CsCache = new(0x1B, 0, 0xFFFFF, 0xFB, false, true, true);
        cpu.State.ProtectedModeEntryCplZero = false;
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];
        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public int WritesTo0200 { get; private set; }
        public void Write(uint address, byte value)
        {
            if (address == 0x200) WritesTo0200++;
            _memory[address & 0xFFFFF] = value;
        }
        public void Put(uint address, byte[] bytes) { for (var index = 0; index < bytes.Length; index++) _memory[address + (uint)index] = bytes[index]; }
        public void Put(uint address, uint value) { for (var index = 0; index < 4; index++) _memory[address + (uint)index] = (byte)(value >> (index * 8)); }
        public uint Get(uint address) => (uint)(_memory[address] | (_memory[address + 1] << 8) | (_memory[address + 2] << 16) | (_memory[address + 3] << 24));
    }

    private sealed class NullPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}
