using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386DecoderTests
{
    // Expected addressing tables: Intel 80386 PRM 17.2, tables 17-2/3/4.
    // https://pdos.csail.mit.edu/6.828/2016/readings/i386/s17_02.htm
    // Defaults: PRM 17.1. Bounds and #GP(0): PRM 14.7 / 9.8.13.
    private static readonly uint[] GeneralValues = [0x1001, 0x2002, 0x3003, 0x4004, 0x5005, 0x6006, 0x7007, 0x8008];

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RealModePrefixes_ShouldSelectOperandAndAddressSizesIndependently(bool operand32, bool address32)
    {
        var program = new List<byte>();
        if (operand32) program.Add(0x66);
        if (address32) program.Add(0x67);
        program.Add(0x8B);
        program.Add(0xC0);
        var (cpu, _) = Create(program.ToArray());

        var decoder = cpu.BeginDecode();
        decoder.OperandSize32.Should().Be(operand32);
        decoder.AddressSize32.Should().Be(address32);
        decoder.Opcode.Should().Be(0x8B);
        decoder.DecodeModRm().IsRegister.Should().BeTrue();
        decoder.BytesRead.Should().Be(program.Count);
        cpu.GetRegister("EIP").Should().Be(0x100);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Defaults_ShouldUseCsDOnlyForProtectedNonV86Code(bool protectedMode, bool vm, bool default32)
    {
        foreach (var prefix in new[] { false, true })
        {
            var (cpu, _) = Create(prefix ? [0x66, 0x67, 0x90] : [0x90]);
            cpu.State.CsCache = cpu.State.CsCache with { Default32Bit = true };
            cpu.State.CR0 = protectedMode ? 1u : 0u;
            cpu.State.EFLAGS = vm ? 0x20002u : 2u;
            var decoder = cpu.BeginDecode();
            decoder.OperandSize32.Should().Be(prefix != default32);
            decoder.AddressSize32.Should().Be(prefix != default32);
        }
    }

    [Theory]
    [InlineData(0x26, 0)]
    [InlineData(0x2E, 1)]
    [InlineData(0x36, 2)]
    [InlineData(0x3E, 3)]
    [InlineData(0x64, 4)]
    [InlineData(0x65, 5)]
    public void SegmentPrefix_ShouldOverrideBpDefault(byte prefix, int segment)
    {
        var (cpu, _) = Create(prefix, 0x8B, 0x46, 0x00);
        var decoder = cpu.BeginDecode();
        var operand = decoder.DecodeModRm();
        operand.Segment.Should().Be((Cpu80386SegmentRegister)segment);
        operand.Offset.Should().Be(0x6006u);
    }

    [Fact]
    public void RepeatedPrefixes_ShouldNotToggleSizesAndShouldDecodeTwoByteOpcode()
    {
        var (cpu, _) = Create(0x66, 0x66, 0x67, 0x67, 0x64, 0x65, 0xF0, 0xF2, 0xF3, 0x0F, 0xB6, 0xC0);
        var decoder = cpu.BeginDecode();
        decoder.OperandSize32.Should().BeTrue();
        decoder.AddressSize32.Should().BeTrue();
        decoder.SegmentOverride.Should().Be(Cpu80386SegmentRegister.GS);
        decoder.LockPrefix.Should().BeTrue();
        decoder.RepeatPrefix.Should().Be(Cpu80386RepeatPrefix.Repe);
        decoder.Opcode.Should().Be(0x0FB6);
        decoder.DecodeModRm().Segment.Should().Be(Cpu80386SegmentRegister.None);
        decoder.BytesRead.Should().Be(12);
        // Prefix legality for this opcode is checked by later instruction execution, not this scanner.
    }

    [Fact]
    public void NewInstruction_ShouldResetAllPrefixState()
    {
        var (cpu, _) = Create(0x66, 0x67, 0x64, 0xF2, 0xF0, 0x8B, 0xC0, 0x8B, 0xC0);
        var first = cpu.BeginDecode();
        first.DecodeModRm();
        cpu.SetRegister("EIP", first.NextEip); // The future executor commits EIP; the decoder itself does not.
        var next = cpu.BeginDecode();
        next.OperandSize32.Should().BeFalse();
        next.AddressSize32.Should().BeFalse();
        next.SegmentOverride.Should().Be(Cpu80386SegmentRegister.None);
        next.RepeatPrefix.Should().Be(Cpu80386RepeatPrefix.None);
        next.LockPrefix.Should().BeFalse();
        next.DecodeModRm().RegisterIndex.Should().Be(0);
        next.BytesRead.Should().Be(2);
    }

    [Fact]
    public void ModRm16_ShouldMatchAllMemoryRowsAndDisplacements()
    {
        uint[] noDisplacement = [0x1030, 0x1040, 0x2030, 0x2040, 0x30, 0x40, 0xCAFE, 0x1000];
        uint[] minusTwo = [0x102E, 0x103E, 0x202E, 0x203E, 0x2E, 0x3E, 0x1FFE, 0x0FFE];
        uint[] minusSixteen = [0x1020, 0x1030, 0x2020, 0x2030, 0x20, 0x30, 0x1FF0, 0x0FF0];
        uint[][] offsets = [noDisplacement, minusTwo, minusSixteen];
        for (var mod = 0; mod < 3; mod++)
            for (var rm = 0; rm < 8; rm++)
            {
                var program = new List<byte> { 0x8B, (byte)((mod << 6) | 0x28 | rm) };
                if (mod == 0 && rm == 6) program.AddRange([0xFE, 0xCA]);
                if (mod == 1) program.Add(0xFE);
                if (mod == 2) program.AddRange([0xF0, 0xFF]);
                var (cpu, _) = Create(program.ToArray());
                cpu.SetRegister("EBX", 0xABCD1000);
                cpu.SetRegister("EBP", 0xABCD2000);
                cpu.SetRegister("ESI", 0xABCD0030);
                cpu.SetRegister("EDI", 0xABCD0040);
                var decoder = cpu.BeginDecode();
                var operand = decoder.DecodeModRm();
                operand.IsRegister.Should().BeFalse();
                operand.Reg.Should().Be(5);
                operand.Offset.Should().Be(offsets[mod][rm], $"mod={mod}, rm={rm}");
                var stack = rm is 2 or 3 || (rm == 6 && mod != 0);
                operand.Segment.Should().Be(stack ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS);
                decoder.BytesRead.Should().Be(program.Count);
            }
    }

    [Fact]
    public void ModRm32_ShouldMatchAllNonSibMemoryRowsAndDisplacements()
    {
        uint[][] offsets =
        [
            [0x1001, 0x2002, 0x3003, 0x4004, 0, 0xDEADBEEF, 0x7007, 0x8008],
            [0x0F81, 0x1F82, 0x2F83, 0x3F84, 0, 0x5F86, 0x6F87, 0x7F88],
            [0x0FF1, 0x1FF2, 0x2FF3, 0x3FF4, 0, 0x5FF6, 0x6FF7, 0x7FF8]
        ];
        for (var mod = 0; mod < 3; mod++)
            for (var rm = 0; rm < 8; rm++)
            {
                if (rm == 4) continue; // SIB rows are covered by the separate complete SIB table test.
                var program = new List<byte> { 0x67, 0x8B, (byte)((mod << 6) | 0x28 | rm) };
                if (mod == 0 && rm == 5) program.AddRange([0xEF, 0xBE, 0xAD, 0xDE]);
                if (mod == 1) program.Add(0x80);
                if (mod == 2) program.AddRange([0xF0, 0xFF, 0xFF, 0xFF]);
                var (cpu, _) = Create(program.ToArray());
                var decoder = cpu.BeginDecode();
                var operand = decoder.DecodeModRm();
                operand.Offset.Should().Be(offsets[mod][rm], $"mod={mod}, rm={rm}");
                operand.Segment.Should().Be(rm == 5 && mod != 0 ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS);
                operand.Reg.Should().Be(5);
                decoder.BytesRead.Should().Be(program.Count);
            }
    }

    [Fact]
    public void Sib_ShouldMatchAllScaleIndexBaseAndModCombinations()
    {
        // PRM table 17-4: index code 4 is absent; base code 5 is disp32-only for mod=00.
        uint[] indices = [0x1001, 0x2002, 0x3003, 0x4004, 0, 0x6006, 0x7007, 0x8008];
        uint[] modZeroBases = [0x1001, 0x2002, 0x3003, 0x4004, 0x5005, 0x12345678, 0x7007, 0x8008];
        for (var mod = 0; mod < 3; mod++)
            for (var scale = 0; scale < 4; scale++)
                for (var index = 0; index < 8; index++)
                    for (var baseCode = 0; baseCode < 8; baseCode++)
                    {
                        var program = new List<byte> { 0x67, 0x8B, (byte)((mod << 6) | 0x1C), (byte)((scale << 6) | (index << 3) | baseCode) };
                        if (mod == 0 && baseCode == 5) program.AddRange([0x78, 0x56, 0x34, 0x12]);
                        if (mod == 1) program.Add(0xFF);
                        if (mod == 2) program.AddRange([0xF0, 0xFF, 0xFF, 0xFF]);
                        var (cpu, _) = Create(program.ToArray());
                        var decoder = cpu.BeginDecode();
                        var operand = decoder.DecodeModRm();
                        var displacement = mod == 0 ? 0u : mod == 1 ? uint.MaxValue : 0xFFFFFFF0;
                        var baseValue = mod == 0 ? modZeroBases[baseCode] : GeneralValues[baseCode];
                        var expected = unchecked(baseValue + indices[index] * (1u << scale) + displacement);
                        operand.Offset.Should().Be(expected, $"mod={mod}, SIB={program[3]:X2}");
                        var stack = baseCode == 4 || (baseCode == 5 && mod != 0);
                        operand.Segment.Should().Be(stack ? Cpu80386SegmentRegister.SS : Cpu80386SegmentRegister.DS);
                        operand.Reg.Should().Be(3);
                        decoder.BytesRead.Should().Be(program.Count);
                    }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RegisterModRm_ShouldPreserveAllRegisterFieldsWithoutConsumingSib(bool address32)
    {
        for (var reg = 0; reg < 8; reg++)
            for (var rm = 0; rm < 8; rm++)
            {
                var modrm = (byte)(0xC0 | (reg << 3) | rm);
                var (cpu, _) = Create(address32 ? [0x67, 0x8B, modrm] : [0x8B, modrm]);
                var decoder = cpu.BeginDecode();
                var operand = decoder.DecodeModRm();
                operand.IsRegister.Should().BeTrue();
                operand.RegisterIndex.Should().Be(rm);
                operand.Reg.Should().Be(reg);
                operand.Segment.Should().Be(Cpu80386SegmentRegister.None);
                decoder.BytesRead.Should().Be(address32 ? 3 : 2);
            }
    }

    [Fact]
    public void EffectiveAddress_ShouldWrapAtSelectedWidthWithoutApplyingA20()
    {
        var (cpu16, _) = Create(0x8B, 0x40, 0xFE);
        cpu16.SetRegister("BX", 0xFFF0);
        cpu16.SetRegister("SI", 0x30);
        var decoder16 = cpu16.BeginDecode();
        decoder16.DecodeModRm().Offset.Should().Be(0x1Eu);

        var (cpu32, _) = Create(0x67, 0x8B, 0x44, 0x8D, 0xFC);
        cpu32.SetRegister("EBP", 0xFFFFFFF0);
        cpu32.SetRegister("ECX", 8);
        var decoder32 = cpu32.BeginDecode();
        decoder32.DecodeModRm().Offset.Should().Be(0x0Cu);
    }

    [Theory]
    [InlineData(false, 0x5678u, 3)]
    [InlineData(true, 0x12345678u, 6)]
    public void Immediate_ShouldUseOperandSizeAndLittleEndian(bool operand32, uint expected, int length)
    {
        var (cpu, _) = Create(operand32 ? [0x66, 0xB8, 0x78, 0x56, 0x34, 0x12] : [0xB8, 0x78, 0x56]);
        var decoder = cpu.BeginDecode();
        decoder.ReadImmediate().Should().Be(expected);
        decoder.BytesRead.Should().Be(length);
    }

    [Theory]
    [InlineData(false, 0x5678u, 3)]
    [InlineData(true, 0x12345678u, 6)]
    public void Moffs_ShouldUseAddressSizeIndependentlyOfOperandSize(bool address32, uint expected, int length)
    {
        var (cpu, _) = Create(address32 ? [0x67, 0xA1, 0x78, 0x56, 0x34, 0x12] : [0xA1, 0x78, 0x56]);
        var decoder = cpu.BeginDecode();
        decoder.ReadAddress().Should().Be(expected);
        decoder.OperandSize32.Should().BeFalse();
        decoder.BytesRead.Should().Be(length);
    }

    [Fact]
    public void FifteenBytes_ShouldIncludePrefixesOpcodeAndImmediate()
    {
        var program = Enumerable.Repeat((byte)0x66, 10).Concat(new byte[] { 0xB8, 1, 2, 3, 4 }).ToArray();
        var (cpu, _) = Create(program);
        var decoder = cpu.BeginDecode();
        decoder.ReadImmediate().Should().Be(0x04030201u);
        decoder.BytesRead.Should().Be(15);
    }

    [Fact]
    public void OverlongInstruction_ShouldFaultBeforeReadingSixteenthByte()
    {
        var (cpu, bus) = Create(Enumerable.Repeat((byte)0x66, 15).Append((byte)0x90).ToArray());
        var fault = Assert.Throws<Cpu80386DecodeFaultException>(() => cpu.BeginDecode());
        fault.Vector.Should().Be(13);
        fault.ErrorCode.Should().Be(0);
        bus.Reads.Count.Should().Be(15);
        cpu.GetRegister("EIP").Should().Be(0x100);
    }

    [Fact]
    public void LengthBudget_ShouldAlsoCoverModRmDisplacementAndImmediate()
    {
        var bytes = Enumerable.Repeat((byte)0x66, 10).Concat(new byte[] { 0xC7, 0x86, 0, 0, 1, 2, 3, 4 }).ToArray();
        var (cpu, bus) = Create(bytes);
        var decoder = cpu.BeginDecode();
        decoder.DecodeModRm();
        var fault = Assert.Throws<Cpu80386DecodeFaultException>(() => decoder.ReadImmediate());
        fault.Vector.Should().Be(13);
        bus.Reads.Count.Should().Be(15);
    }

    [Fact]
    public void CodeLimit_ShouldFaultInsteadOfWrappingToOffsetZero()
    {
        var (cpu, bus) = Create();
        cpu.SetRegister("EIP", 0xFFFF);
        bus.Write(0xFFFF, 0x0F);
        bus.Write(0, 0xB6);
        var fault = Assert.Throws<Cpu80386DecodeFaultException>(() => cpu.BeginDecode());
        fault.Vector.Should().Be(13);
        fault.ErrorCode.Should().Be(0);
        bus.Reads.Should().Equal(0xFFFFu);
        cpu.GetRegister("EIP").Should().Be(0xFFFF);
    }

    [Fact]
    public void Fetch_ShouldUseResetCacheAndFull32BitPhysicalAddress()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, Mock.Of<IPortBus>());
        bus.Write(0xFFFFFFF0, 0x90);
        var decoder = cpu.BeginDecode();
        decoder.Opcode.Should().Be(0x90);
        decoder.NextEip.Should().Be(0xFFF1u);
        bus.Reads.Should().Equal(0xFFFFFFF0u);
        cpu.ProgramCounter.Should().Be(0xFFFFFFF0u);
        cpu.Step().Cycles.Should().Be(3);
        cpu.GetRegister("EIP").Should().Be(0xFFF1);
    }

    private static (Cpu80386 Cpu, TestBus Bus) Create(params byte[] program)
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, Mock.Of<IPortBus>());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        string[] names = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];
        for (var i = 0; i < names.Length; i++) cpu.SetRegister(names[i], GeneralValues[i]);
        for (var i = 0; i < program.Length; i++) bus.Write(0x100u + (uint)i, program[i]);
        return (cpu, bus);
    }

    private sealed class TestBus : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public List<uint> Reads { get; } = [];
        public byte Read(uint address)
        {
            Reads.Add(address);
            return _memory.GetValueOrDefault(address);
        }
        public void Write(uint address, byte value) => _memory[address] = value;
    }
}
