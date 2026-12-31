using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386InstructionTests
{
    // Intel 80386 PRM opcode pages ADD/ADC/SUB/SBB/CMP/TEST/MOV/MUL/IMUL/DIV/IDIV,
    // SAL/SAR/SHL/SHR, RCL/RCR/ROL/ROR and IN/OUT; exception frames: chapters 9 and 14.
    // https://pdos.csail.mit.edu/6.828/2016/readings/i386/DIV.htm
    // https://pdos.csail.mit.edu/6.828/2016/readings/i386/IDIV.htm
    // Goldens below check defined flags only; undefined flags are not an oracle for silicon quirks.
    private const uint ArithmeticFlags = 0x8D5;

    [Fact]
    public void CliAndSti_InVirtual8086WithIopl3_ShouldChangeInterruptFlag()
    {
        var (cpu, bus) = Create([0xFA, 0xFB]);
        cpu.State.CS = 0x1234;
        cpu.State.CsCache = new(0x1234, 0x12340, 0xFFFF, 0x9B, false, false, true);
        cpu.State.EFLAGS = 0x23202; // VM=1, IOPL=3, IF=1
        bus.Write(0x12440, 0xFA); bus.Write(0x12441, 0xFB);

        cpu.Step();
        (cpu.State.EFLAGS & 0x200).Should().Be(0);
        cpu.Step();
        (cpu.State.EFLAGS & 0x200).Should().Be(0x200);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
    }

    [Fact]
    public void PushfAndPopf_InVirtual8086WithIopl3_ShouldUseGuestStack()
    {
        var (cpu, bus) = Create([0x9C, 0x9D]);
        cpu.State.CS = 0x1234; cpu.State.CsCache = new(0x1234, 0x12340, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x2000; cpu.State.SsCache = new(0x2000, 0x20000, 0xFFFF, 0x93, false, false, true);
        cpu.State.ESP = 0x8000; cpu.State.EFLAGS = 0x23202;
        bus.Write(0x12440, 0x9C); bus.Write(0x12441, 0x9D);

        cpu.Step();
        cpu.State.SP.Should().Be(0x7FFE);
        bus.Read(0x27FFE).Should().Be(0x02);
        cpu.Step();

        cpu.State.SP.Should().Be(0x8000);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
        (cpu.State.EFLAGS & 0x200).Should().Be(0x200);
    }

    [Fact]
    public void FarJumpInVirtual8086_ShouldLoadRealModeSegmentWithoutDescriptorLookup()
    {
        var (cpu, _) = Create([0xEA, 0x82, 0x01, 0x59, 0x8F]);
        cpu.State.CR0 |= 1;
        cpu.State.EFLAGS |= 0x20000;

        cpu.Step();

        cpu.State.CS.Should().Be(0x8F59);
        cpu.State.CsCache.Base.Should().Be(0x8F590);
        cpu.State.EIP.Should().Be(0x182);
        cpu.ProgramCounter.Should().Be(0x8F712);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
        cpu.Shutdown.Should().BeFalse();
    }

    [Fact]
    public void FarCallAndFarReturnInVirtual8086_ShouldUseRealModeStackFrame()
    {
        var (cpu, bus) = Create([0x9A, 0x34, 0x12, 0x78, 0x56]);
        cpu.State.CR0 |= 1;
        cpu.State.EFLAGS |= 0x20000;
        cpu.Step();

        cpu.State.CS.Should().Be(0x5678);
        cpu.State.EIP.Should().Be(0x1234);
        cpu.State.SP.Should().Be(0x7FFC);
        bus.Value(0x7FFC, 16).Should().Be(0x105);
        bus.Value(0x7FFE, 16).Should().Be(0);

        bus.Write(0x56780 + 0x1234, 0xCB);
        cpu.Step();

        cpu.State.CS.Should().Be(0);
        cpu.State.EIP.Should().Be(0x105);
        cpu.State.SP.Should().Be(0x8000);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
    }

    [Fact]
    public void FarCallM16M32InProtectedMode_ShouldPushDwordSelectorAndReturnWithRetfd()
    {
        var (cpu, bus) = Create([0x66, 0xFF, 0x1E, 0x00, 0x03]); // CALL FAR m16:32 [0300h]
        cpu.State.CR0 |= 1;
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x1F;
        WriteDescriptor(bus, 0x1008, 0, 0xFFFF, 0x9B, 0);
        WriteDescriptor(bus, 0x1010, 0, 0xFFFFF, 0x9B, 0xC);
        WriteDescriptor(bus, 0x1018, 0, 0xFFFF, 0x93, 0);
        cpu.State.CS = 8;
        cpu.State.CsCache = new(8, 0, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x18;
        cpu.State.SsCache = new(0x18, 0, 0xFFFF, 0x93, false, false, true);
        cpu.State.SP = 0x8000;
        bus.Put(0x300, 0x200, 32);
        bus.Put(0x304, 0x10, 16);
        bus.Write(0x200, 0xCB); // RETFD

        cpu.Step();

        cpu.State.CS.Should().Be(0x10);
        cpu.State.EIP.Should().Be(0x200);
        cpu.State.SP.Should().Be(0x7FF8);
        bus.Value(0x7FF8, 32).Should().Be(0x105);
        bus.Value(0x7FFC, 32).Should().Be(8);

        cpu.Step();

        cpu.State.CS.Should().Be(8);
        cpu.State.EIP.Should().Be(0x105);
        cpu.State.SP.Should().Be(0x8000);
        cpu.LastFaultVector.Should().BeNull();
    }

    [Fact]
    public void Virtual8086_ShouldAllowWritesThroughCsOverride()
    {
        var (cpu, bus) = Create([]);
        byte[] code = [0x2E, 0xA3, 0x09, 0x02]; // mov word ptr cs:[0209h], ax
        for (var i = 0; i < code.Length; i++) bus.Write(0x4660u + (uint)i, code[i]);
        cpu.State.CS = 0x456; cpu.State.CsCache = new(0x456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.CR0 |= 1; cpu.State.EFLAGS |= 0x20000;
        cpu.SetRegister("AX", 0xBEEF);

        cpu.Step();

        bus.Read(0x4769).Should().Be(0xEF);
        bus.Read(0x476A).Should().Be(0xBE);
        cpu.State.EIP.Should().Be(0x104);
        cpu.Shutdown.Should().BeFalse();
    }

    [Theory]
    [InlineData(0x07, 0)]
    [InlineData(0x17, 2)]
    [InlineData(0x1F, 3)]
    public void PopSegmentInProtectedMode_ShouldLoadDescriptorCache(byte opcode, int segment)
    {
        var (cpu, bus) = Create([opcode]);
        cpu.State.CR0 |= 1;
        cpu.State.GdtrBase = 0x1000; cpu.State.GdtrLimit = 0x17;
        cpu.State.CS = 8; cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, true, true);
        WriteDescriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC);
        bus.Write(0x8000, 0x10); bus.Write(0x8001, 0);

        cpu.Step();

        var cache = segment switch
        {
            0 => cpu.State.EsCache,
            2 => cpu.State.SsCache,
            _ => cpu.State.DsCache
        };
        cache.Selector.Should().Be(0x10);
        cache.Base.Should().Be(0);
        cache.Limit.Should().Be(uint.MaxValue);
        cache.Default32Bit.Should().BeTrue();
        cpu.State.SP.Should().Be(0x8004);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    public void Mov_ShouldCoverImmediateRegisterMemoryMoffsAndBothAddressSizes(int width)
    {
        foreach (var address32 in new[] { false, true })
            foreach (var form in new[] { 0, 1, 2, 3, 4, 5, 6 })
            {
                var code = Prefix(width, address32);
                var value = 0x89ABCDEFu & Mask(width);
                switch (form)
                {
                    case 0: code.Add((byte)(width == 8 ? 0xB1 : 0xB9)); AddValue(code, value, width); break;
                    case 1: code.Add((byte)(width == 8 ? 0x88 : 0x89)); AddMemory(code, 1, address32); break;
                    case 2: code.Add((byte)(width == 8 ? 0x8A : 0x8B)); AddMemory(code, 1, address32); break;
                    case 3: code.Add((byte)(width == 8 ? 0xC6 : 0xC7)); AddMemory(code, 0, address32); AddValue(code, value, width); break;
                    case 4: code.Add((byte)(width == 8 ? 0xA0 : 0xA1)); AddValue(code, 0x2000, address32 ? 32 : 16); break;
                    case 5: code.Add((byte)(width == 8 ? 0xA2 : 0xA3)); AddValue(code, 0x2000, address32 ? 32 : 16); break;
                    case 6: code.Add((byte)(width == 8 ? 0x88 : 0x89)); code.Add(0xCB); break; // r/m=BX, reg=CX
                }
                var (cpu, bus) = Create(code);
                cpu.SetRegister("EAX", form == 4 ? 0x76543210 : 0x89ABCDEF);
                cpu.SetRegister("ECX", form is 0 or 2 ? 0x76543210 : 0x89ABCDEF);
                cpu.SetRegister("EBX", 0x76543210);
                cpu.SetRegister("EFLAGS", 0xCD7);
                bus.Put(0x2000, value, width);
                cpu.Step();
                if (form is 0 or 2) cpu.GetRegister("ECX").Should().Be(Merge(0x76543210, value, width));
                if (form == 4) cpu.GetRegister("EAX").Should().Be(Merge(0x76543210, value, width));
                if (form is 1 or 3 or 5) bus.Value(0x2000, width).Should().Be(value);
                if (form == 6) cpu.GetRegister("EBX").Should().Be(Merge(0x76543210, value, width));
                cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                cpu.GetRegister("EIP").Should().Be(0x100 + code.Count);
            }
    }

    [Fact]
    public void MovHighByteAndSegments_ShouldUse386RegisterEncodingsAndRealCaches()
    {
        var (cpu, _) = Create([0xB4, 0x12, 0x8E, 0xE0, 0x8C, 0xE3]); // MOV AH,12; MOV FS,AX; MOV BX,FS
        cpu.SetRegister("EAX", 0xABCD3456);
        cpu.SetRegister("EBX", 0xFFFF0000);
        cpu.SetRegister("ESP", 0x12348000);
        cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0xABCD1256);
        cpu.GetRegister("ESP").Should().Be(0x12348000);
        cpu.Step();
        cpu.State.FsCache.Base.Should().Be(0x12560u);
        cpu.Step();
        cpu.GetRegister("EBX").Should().Be(0xFFFF1256);
    }

    [Fact]
    public void Mov32Sib_ShouldUseOverrideCacheAndFullPhysicalAddress()
    {
        var (cpu, bus) = Create([0x64, 0x66, 0x67, 0x8B, 0x44, 0x8B, 0xFC]); // EAX=FS:[EBX+ECX*4-4]
        cpu.SetRegister("EBX", 0x1000000);
        cpu.SetRegister("ECX", 2);
        cpu.State.FsCache = cpu.State.FsCache with { Base = 0x2000000, Limit = uint.MaxValue };
        bus.Put(0x3000004, 0xFEDCBA98, 32);
        cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0xFEDCBA98);
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    public void Alu_ShouldCoverEveryBaseDirectionAccumulatorAndImmediateGroup(int operation)
    {
        uint[] expected = [0x69, 0x5F, 0x6A, 0x4A, 0x0A, 0x4B, 0x55, 0x5A];
        foreach (var width in new[] { 8, 16, 32 })
            for (var form = 0; form < (width == 8 ? 6 : 7); form++)
            {
                var code = Prefix(width);
                var unit = width == 8 ? 0 : 1;
                var registerTarget = form is 1 or 3;
                if (form < 4)
                {
                    code.Add((byte)(operation * 8 + unit + (registerTarget ? 2 : 0)));
                    if (form < 2) code.Add(0xCB);
                    else AddMemory(code, 1, false);
                }
                else if (form == 4)
                {
                    code.Add((byte)(operation * 8 + 4 + unit));
                    AddValue(code, 0x0F, width);
                }
                else
                {
                    code.Add((byte)(form == 6 ? 0x83 : width == 8 ? 0x80 : 0x81));
                    code.Add((byte)(0xC3 | (operation << 3)));
                    AddValue(code, 0x0F, form == 6 ? 8 : width);
                }
                var (cpu, bus) = Create(code);
                cpu.SetRegister("EAX", 0x5A);
                cpu.SetRegister("EBX", registerTarget ? 0x0F : 0x5A);
                cpu.SetRegister("ECX", registerTarget ? 0x5A : 0x0F);
                bus.Put(0x2000, registerTarget ? 0x0Fu : 0x5Au, width);
                cpu.SetRegister("EFLAGS", 3); // ADC/SBB carry-in.
                cpu.Step();
                var actual = form == 2 ? bus.Value(0x2000, width)
                    : (uint)cpu.GetRegister(form == 4 ? "EAX" : registerTarget ? "ECX" : "EBX") & Mask(width);
                actual.Should().Be(expected[operation], $"op={operation}, width={width}, form={form}");
            }
    }

    [Theory]
    [InlineData(32, 0, 0xFFFFFFFFu, 1u, false, 0u, 0x55u)]
    [InlineData(32, 0, 0x7FFFFFFFu, 1u, false, 0x80000000u, 0x894u)]
    [InlineData(16, 0, 0x7FFFu, 1u, false, 0x8000u, 0x894u)]
    [InlineData(8, 0, 0x7Fu, 1u, false, 0x80u, 0x890u)]
    [InlineData(32, 5, 0u, 1u, false, 0xFFFFFFFFu, 0x95u)]
    [InlineData(32, 5, 0x80000000u, 1u, false, 0x7FFFFFFFu, 0x814u)]
    [InlineData(32, 2, 0xFFFFFFFFu, 0u, true, 0u, 0x55u)]
    [InlineData(32, 3, 0u, 0xFFFFFFFFu, true, 0u, 0x55u)]
    [InlineData(32, 3, 0x80000000u, 1u, true, 0x7FFFFFFEu, 0x810u)]
    [InlineData(32, 0, 0xFF00u, 1u, false, 0xFF01u, 0u)]
    public void Arithmetic_ShouldMatchDefinedCarryOverflowAuxiliarySignZeroParityFlags(int width, int operation, uint left, uint right, bool carry, uint expected, uint flags)
    {
        var code = Prefix(width);
        code.Add((byte)(operation * 8 + (width == 8 ? 4 : 5)));
        AddValue(code, right, width);
        var (cpu, _) = Create(code);
        cpu.SetRegister("EAX", left);
        cpu.SetRegister("EFLAGS", 2 | (carry ? 1u : 0));
        cpu.Step();
        ((uint)cpu.GetRegister("EAX") & Mask(width)).Should().Be(expected);
        ((uint)cpu.GetRegister("EFLAGS") & ArithmeticFlags).Should().Be(flags);
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void Test_ShouldCoverRegisterMemoryAccumulatorAndGroupFormsWithoutWriting(int width)
    {
        for (var form = 0; form < 3; form++)
        {
            var code = Prefix(width);
            if (form == 0) { code.Add((byte)(width == 8 ? 0x84 : 0x85)); AddMemory(code, 1, false); }
            if (form == 1) { code.Add((byte)(width == 8 ? 0xA8 : 0xA9)); AddValue(code, 0x0F, width); }
            if (form == 2) { code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); AddMemory(code, 0, false); AddValue(code, 0x0F, width); }
            var (cpu, bus) = Create(code);
            cpu.SetRegister("EAX", 0xF0);
            cpu.SetRegister("ECX", 0x0F);
            bus.Put(0x2000, 0xF0, width);
            cpu.SetRegister("EFLAGS", 0x803);
            cpu.Step();
            cpu.GetRegister("EAX").Should().Be(0xF0);
            bus.Value(0x2000, width).Should().Be(0xF0);
            ((uint)cpu.GetRegister("EFLAGS") & 0x8C5).Should().Be(0x44); // zero, even parity; CF/OF/SF clear.
        }
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void IncDecNegNot_ShouldRespectWidthAndPreserveRequiredFlags(int width)
    {
        foreach (var memory in new[] { false, true })
            foreach (var operation in new[] { 0, 1, 2, 3 })
            {
                var code = Prefix(width);
                code.Add((byte)(operation < 2 ? width == 8 ? 0xFE : 0xFF : width == 8 ? 0xF6 : 0xF7));
                if (memory) AddMemory(code, operation, false);
                else code.Add((byte)(0xC3 | (operation << 3)));
                var value = operation == 1 ? 0u : Mask(width);
                var expected = operation == 0 || operation == 2 ? 0u : operation == 1 ? Mask(width) : 1u;
                var (cpu, bus) = Create(code);
                cpu.SetRegister("EBX", value);
                bus.Put(0x2000, value, width);
                cpu.SetRegister("EFLAGS", 0xCD7);
                cpu.Step();
                var actual = memory ? bus.Value(0x2000, width) : (uint)cpu.GetRegister("EBX") & Mask(width);
                actual.Should().Be(expected);
                if (operation is 0 or 1) ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(1);
                if (operation == 2) cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                if (operation == 3) ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(1);
            }
        if (width != 8)
        {
            var code = Prefix(width); code.Add(0x43); if (width == 32) code.Add(0x66); code.Add(0x4B);
            var (cpu, _) = Create(code);
            cpu.SetRegister("EBX", 0x7FFFFFFF & Mask(width));
            cpu.Step(); cpu.Step();
            ((uint)cpu.GetRegister("EBX") & Mask(width)).Should().Be(0x7FFFFFFF & Mask(width));
        }
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void MulImul_ShouldProduceBothHalvesAndOnlyDefinedOverflowFlags(int width)
    {
        foreach (var isSigned in new[] { false, true })
        {
            var code = Prefix(width); code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); code.Add((byte)(isSigned ? 0xEB : 0xE3));
            var (cpu, _) = Create(code);
            cpu.SetRegister("EAX", isSigned ? Mask(width) - 1 : Mask(width));
            cpu.SetRegister("EDX", 0xABCD0000);
            cpu.SetRegister("EBX", isSigned ? 3 : 2);
            cpu.SetRegister("EFLAGS", 0xCD7);
            cpu.Step();
            var low = (uint)cpu.GetRegister("EAX") & Mask(width);
            low.Should().Be(isSigned ? Mask(width) - 5 : Mask(width) - 1);
            var high = width == 8 ? ((uint)cpu.GetRegister("AH")) : (uint)cpu.GetRegister("EDX") & Mask(width);
            high.Should().Be(isSigned ? Mask(width) : 1u);
            ((uint)cpu.GetRegister("EFLAGS") & 0x801).Should().Be(isSigned ? 0u : 0x801u);
        }
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void DivIdiv_ShouldReturnQuotientAndDividendSignedRemainder(int width)
    {
        foreach (var isSigned in new[] { false, true })
        {
            var code = Prefix(width); code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); code.Add((byte)(isSigned ? 0xFB : 0xF3));
            var (cpu, _) = Create(code);
            cpu.SetRegister("EAX", isSigned ? 0xFFFFFFF9 : 0);
            cpu.SetRegister("EDX", isSigned ? uint.MaxValue : 1u);
            if (width == 8) cpu.SetRegister("AX", isSigned ? 0xFFF9 : 0x0100);
            cpu.SetRegister("EBX", 3);
            cpu.Step();
            var quotient = isSigned ? Mask(width) - 1 : Mask(width) / 3;
            ((uint)cpu.GetRegister("EAX") & Mask(width)).Should().Be(quotient);
            var remainder = width == 8 ? (uint)cpu.GetRegister("AH") : (uint)cpu.GetRegister("EDX") & Mask(width);
            remainder.Should().Be(isSigned ? Mask(width) : 1u);
        }
    }

    [Theory]
    [InlineData(8, false, false)] [InlineData(16, false, false)] [InlineData(32, false, false)]
    [InlineData(8, true, false)] [InlineData(16, true, false)] [InlineData(32, true, false)]
    [InlineData(8, false, true)] [InlineData(16, false, true)] [InlineData(32, false, true)]
    [InlineData(8, true, true)] [InlineData(16, true, true)] [InlineData(32, true, true)]
    public void DivideFault_ShouldEnterIvtZeroWithFaultingIpAndUnchangedDividend(int width, bool isSigned, bool overflow)
    {
        var code = Prefix(width); code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); code.Add((byte)(isSigned ? 0xFB : 0xF3));
        var (cpu, bus) = Create(code);
        cpu.SetRegister("EAX", overflow && isSigned ? 1u << (width - 1) : 0x12340000u);
        cpu.SetRegister("EDX", overflow && !isSigned ? 1u : 0u);
        if (width == 8) cpu.SetRegister("AX", overflow ? isSigned ? 0x80 : 0x100 : 0x1200);
        cpu.SetRegister("EBX", overflow ? 1 : 0);
        cpu.SetRegister("EFLAGS", 0xFD7);
        var eax = cpu.GetRegister("EAX"); var edx = cpu.GetRegister("EDX");
        cpu.Step();
        AssertFault(cpu, bus, 0, 0xFD7);
        cpu.GetRegister("EAX").Should().Be(eax);
        cpu.GetRegister("EDX").Should().Be(edx);
        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
    }

    [Fact]
    public void Idiv64MinimumByMinusOne_ShouldRaiseDeRatherThanHostOverflow()
    {
        var (cpu, bus) = Create([0x66, 0xF7, 0xFB]);
        cpu.SetRegister("EAX", 0); cpu.SetRegister("EDX", 0x80000000); cpu.SetRegister("EBX", uint.MaxValue);
        cpu.Step();
        AssertFault(cpu, bus, 0, 2);
        cpu.GetRegister("EDX").Should().Be(0x80000000);
        cpu.GetRegister("EAX").Should().Be(0);
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void ShiftsRotates_ShouldCoverEveryOperationAndCountEncoding(int width)
    {
        uint[] expected = [3, 0, 3, 0, 2, 0, 0];
        int[] operations = [0, 1, 2, 3, 4, 5, 7];
        for (var index = 0; index < operations.Length; index++)
            foreach (var source in new[] { 0, 1, 2 })
                foreach (var memory in new[] { false, true })
                {
                    var code = Prefix(width);
                    code.Add((byte)((source == 0 ? 0xD0 : source == 1 ? 0xD2 : 0xC0) + (width == 8 ? 0 : 1)));
                    if (memory) AddMemory(code, operations[index], false);
                    else code.Add((byte)(0xC3 | (operations[index] << 3)));
                    if (source == 2) code.Add(1);
                    var (cpu, bus) = Create(code);
                    var sign = 1u << (width - 1);
                    var right = operations[index] is 1 or 3 or 5 or 7;
                    var value = right ? 1u : sign | 1;
                    cpu.SetRegister("EBX", value); cpu.SetRegister("CL", 1); cpu.SetRegister("EFLAGS", 3);
                    bus.Put(0x2000, value, width);
                    cpu.Step();
                    var actual = memory ? bus.Value(0x2000, width) : (uint)cpu.GetRegister("EBX") & Mask(width);
                    var result = expected[index];
                    if (operations[index] is 1 or 3) result = sign;
                    actual.Should().Be(result, $"width={width}, operation={operations[index]}, countSource={source}");
                    ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(1);
                }
    }

    [Fact]
    public void ZeroMaskedShiftCount_ShouldPreserveFlagsAndAvoidMemoryWrite()
    {
        var (cpu, bus) = Create([0x66, 0xC1, 0x26, 0x00, 0x20, 0x20]);
        bus.Put(0x2000, 0x87654321, 32);
        cpu.SetRegister("EFLAGS", 0xCD7); bus.Writes.Clear();
        cpu.Step();
        bus.Value(0x2000, 32).Should().Be(0x87654321);
        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
        bus.Writes.Should().BeEmpty();
    }

    [Fact]
    public void MemorySpanFault_ShouldNotPartiallyWriteOrWrapAndShouldDistinguishSs()
    {
        foreach (var stack in new[] { false, true })
        {
            var (cpu, bus) = Create(stack ? [0x66, 0x89, 0x46, 0xFF] : [0x66, 0xA3, 0xFF, 0xFF]);
            cpu.SetRegister("BP", 0); cpu.SetRegister("EAX", 0x12345678);
            bus.Put(0xFFFF, 0xAA, 8); bus.Put(0x10000, 0xBB, 8);
            cpu.Step();
            AssertFault(cpu, bus, stack ? 12 : 13, 2);
            bus.Value(0xFFFF, 8).Should().Be(0xAA);
            bus.Value(0x10000, 8).Should().Be(0xBB);
        }
    }

    [Fact]
    public void FaultDelivery_ShouldPreflightStackBeforeChangingStateOrWritingFrame()
    {
        var (cpu, bus) = Create([0x66, 0xF7, 0xF3]);
        cpu.SetRegister("SP", 1); cpu.SetRegister("EBX", 0);
        bus.Writes.Clear();
        var fault = Assert.Throws<Cpu80386FaultException>(() => cpu.Step());
        fault.Vector.Should().Be(12);
        bus.Writes.Should().BeEmpty();
        cpu.GetRegister("EIP").Should().Be(0x100);
        cpu.GetRegister("SP").Should().Be(1);
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void Io_ShouldCoverImmediateAndDxFormsWithoutTouchingFlags(int width)
    {
        foreach (var immediate in new[] { false, true })
            foreach (var input in new[] { false, true })
            {
                var code = Prefix(width);
                code.Add((byte)((immediate ? 0xE4 : 0xEC) + (width == 8 ? 0 : 1) + (input ? 0 : 2)));
                if (immediate) code.Add(0x20);
                var ports = new TestPorts();
                var (cpu, _) = Create(code, ports);
                cpu.SetRegister("EAX", input ? 0x76543210 : 0x89ABCDEF);
                cpu.SetRegister("DX", 0x1234); cpu.SetRegister("EFLAGS", 0xCD7);
                var port = immediate ? (ushort)0x20 : (ushort)0x1234;
                ports.Put(port, 0x89ABCDEF);
                cpu.Step();
                if (input) cpu.GetRegister("EAX").Should().Be(Merge(0x76543210, 0x89ABCDEF, width));
                else ports.OutputValue(port, width).Should().Be(0x89ABCDEFu & Mask(width));
                cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                (input ? ports.Reads.Count : ports.Writes.Count).Should().Be(width / 8);
            }
    }

    [Fact]
    public void WideIo_ShouldUseNativeWordPortContractWhenAvailable()
    {
        var ports = new Mock<IWordPortBus>(MockBehavior.Strict);
        ports.Setup(p => p.InWord(0x20)).Returns(0xCDEF);
        ports.Setup(p => p.InWord(0x22)).Returns(0x89AB);
        ports.Setup(p => p.OutWord(0x20, 0xCDEF));
        ports.Setup(p => p.OutWord(0x22, 0x89AB));
        var (cpu, _) = Create([0x66, 0xE5, 0x20, 0x66, 0xE7, 0x20], ports.Object);
        cpu.Step(); cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0x89ABCDEF);
        ports.VerifyAll(); ports.VerifyNoOtherCalls();
    }

    [Fact]
    public void RepInsw_ShouldCopyWordsFromPortIntoEsDi()
    {
        var ports = new Mock<IWordPortBus>(MockBehavior.Strict);
        ports.SetupSequence(portBus => portBus.InWord(0x1F0)).Returns(0x31FA).Returns(0x8ED0);
        var (cpu, bus) = Create([0xF3, 0x6D], ports.Object);
        cpu.SetRegister("ES", 0); cpu.SetRegister("DI", 0x7C00);
        cpu.SetRegister("CX", 2); cpu.SetRegister("DX", 0x1F0);

        while (cpu.GetRegister("CX") != 0) cpu.Step();

        bus.Value(0x7C00, 16).Should().Be(0x31FA);
        bus.Value(0x7C02, 16).Should().Be(0x8ED0);
        cpu.GetRegister("DI").Should().Be(0x7C04);
        ports.Verify(portBus => portBus.InWord(0x1F0), Times.Exactly(2));
        ports.VerifyNoOtherCalls();
    }

    [Fact]
    public void InvalidLockPrefix_ShouldDeliverUdWithoutPretendingSuccess()
    {
        foreach (var bytes in new byte[][] { [0xF0, 0x01, 0xD8] })
        {
            var (cpu, _) = Create(bytes);
            cpu.Step();
            cpu.LastFaultVector.Should().Be(6);
            cpu.GetRegister("EIP").Should().Be(0x400 + 6 * 16);
        }
    }

    [Fact]
    public void Unknown386Opcode_ShouldDeliverUdAtFaultingInstruction()
    {
        var (cpu, bus) = Create([0x0F, 0xA2]);
        cpu.SetRegister("EFLAGS", 0xCD7); cpu.Step();
        AssertFault(cpu, bus, 6, 0xCD7);
    }

    [Theory]
    [InlineData(0x0F20, 0, 3, "CR0", 0x00000004u)]
    [InlineData(0x0F20, 2, 3, "CR2", 0x12345678u)]
    [InlineData(0x0F20, 3, 3, "CR3", 0x000AB000u)]
    [InlineData(0x0F22, 2, 1, "CR2", 0x12345678u)]
    [InlineData(0x0F21, 6, 1, "DR6", 0xFFFF0FF0u)]
    [InlineData(0x0F21, 7, 2, "DR7", 0x00000400u)]
    [InlineData(0x0F23, 3, 1, "DR3", 0x000AB000u)]
    [InlineData(0x0F24, 6, 0, "TR6", 0x11223344u)]
    [InlineData(0x0F26, 7, 0, "TR7", 0xAABBCCDDu)]
    public void MoveSpecialRegisters_ShouldUse32BitOperandsInRealMode(int opcode, int special, int general, string name, uint initial)
    {
        var code = new List<byte> { (byte)(opcode >> 8), (byte)opcode, (byte)(0xC0 | (special << 3) | general) };
        var (cpu, _) = Create(code);
        cpu.SetRegister(name, initial); cpu.SetRegister("EAX", 0x55667788); cpu.SetRegister("ECX", 0xAABBCCDD);
        cpu.SetRegister("EDX", 0x66778899); cpu.SetRegister("EBX", 0x778899AA);
        cpu.Step();
        if (opcode is 0x0F20 or 0x0F21 or 0x0F24)
            cpu.GetRegister(general switch { 0 => "EAX", 1 => "ECX", 2 => "EDX", _ => "EBX" }).Should().Be(initial);
        else
        {
            uint expected = general switch { 0 => 0x55667788u, 1 => 0xAABBCCDDu, 2 => 0x66778899u, _ => 0x778899AAu };
            cpu.GetRegister(name).Should().Be(expected);
        }
        cpu.GetRegister("EIP").Should().Be(0x103);
    }

    [Fact]
    public void WriteCr0_ShouldKeepOnly386ControlBitsAndPreserveResetDependentEt()
    {
        var (cpu, _) = Create([0x0F, 0x22, 0xC0]); // MOV CR0,EAX
        cpu.SetRegister("EAX", 0xFFFFFFFF); cpu.Step();
        cpu.GetRegister("CR0").Should().Be(0x8000000Fu);
    }

    [Fact]
    public void Lmsw_ShouldLoadOnlyLowWordControlBits()
    {
        var (cpu, _) = Create([0x66, 0x0F, 0x01, 0xF0]); // LMSW AX, operand-size prefix does not widen m16.
        cpu.SetRegister("EAX", 0x1234000E);
        cpu.Step();
        cpu.GetRegister("CR0").Should().Be(0x0Eu);
        cpu.GetRegister("EIP").Should().Be(0x104);
    }

    [Fact]
    public void Lmsw_ShouldNotClearProtectedModeEnable()
    {
        var (cpu, _) = Create([0x0F, 0x01, 0xF0]);
        cpu.SetRegister("CR0", 1);
        cpu.SetRegister("EAX", 0xA);
        cpu.Step();
        cpu.GetRegister("CR0").Should().Be(0x0Bu);
    }

    [Fact]
    public void Lmsw_ShouldRaiseGeneralProtectionOutsideRingZero()
    {
        var (cpu, bus) = Create([0x0F, 0x01, 0xF0]);
        cpu.SetRegister("CR0", 1);
        cpu.SetRegister("CS", 3);
        cpu.SetRegister("EIP", 0xD0);
        ConfigureFaultGate(cpu, bus, 13);
        cpu.Step();
        cpu.GetRegister("CS").Should().Be(0x1B);
        cpu.GetRegister("EIP").Should().Be(0x200);
        cpu.GetRegister("SP").Should().Be(0x7FF0);
        bus.Value(0x7FF0, 32).Should().Be(0);
        cpu.GetRegister("CR0").Should().Be(1u);
    }

    [Fact]
    public void WriteCr0Pe_ShouldCommitCurrentInstructionAndContinueWithCachedRealModeCode()
    {
        var (cpu, _) = Create([0x0F, 0x22, 0xC0, 0xF4]);
        cpu.SetRegister("EAX", 1); cpu.Step();
        cpu.GetRegister("CR0").Should().Be(1); cpu.GetRegister("EIP").Should().Be(0x103);
        cpu.State.CsCache.Base.Should().Be(0);
        cpu.Step();
        cpu.Halted.Should().BeTrue();
    }

    [Theory]
    [InlineData(0x0F22, 0xC8)] // MOV CR1,EAX
    [InlineData(0x0F21, 0xE0)] // MOV EAX,DR4
    [InlineData(0x0F26, 0xC0)] // MOV TR0,EAX
    [InlineData(0x0F20, 0x00)] // special-register MOV must use mod=11
    public void ReservedSystemRegisterEncoding_ShouldRaiseUd(int opcode, byte modrm)
    {
        var (cpu, bus) = Create([(byte)(opcode >> 8), (byte)opcode, modrm]);
        cpu.Step(); AssertFault(cpu, bus, 6, 2);
    }

    [Fact]
    public void Simplified386Cycles_ShouldBePositiveAndDeterministic()
    {
        var (cpu, _) = Create([0x90, 0x0F, 0x20, 0xC0, 0x9B, 0xF4]);
        cpu.Step().Cycles.Should().Be(3);
        cpu.Step().Cycles.Should().Be(6);
        cpu.Step().Cycles.Should().Be(3);
        cpu.Step().Cycles.Should().Be(2);
        cpu.TotalCycles.Should().Be(14);
    }

    [Fact]
    public void NearCallReturnAndConditionalBranch_ShouldUseOperandWidthAndStackPointerLowWord()
    {
        var (cpu, bus) = Create([0x66, 0xE8, 0x02, 0, 0, 0, 0xEB, 0, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12, 0x66, 0xC3]);
        cpu.SetRegister("ESP", 0xABCD8000);
        cpu.Step();
        cpu.GetRegister("EIP").Should().Be(0x108);
        cpu.GetRegister("ESP").Should().Be(0xABCD7FFC);
        bus.Value(0x7FFC, 32).Should().Be(0x106);
        cpu.Step(); cpu.Step();
        cpu.GetRegister("EAX").Should().Be(0x12345678);
        cpu.GetRegister("EIP").Should().Be(0x106);
        cpu.GetRegister("ESP").Should().Be(0xABCD8000);

        var (branch, _) = Create([0x74, 0x02, 0xB8, 0x34, 0x12]);
        branch.SetRegister("EFLAGS", 0x42); branch.Step();
        branch.GetRegister("EIP").Should().Be(0x104);
    }

    [Fact]
    public void PushadPopad_ShouldPreserveStackSnapshotAnd386ExPoppedEspHighWord()
    {
        var (cpu, bus) = Create([0x66, 0x60, 0x66, 0x61]);
        cpu.SetRegister("EAX", 1); cpu.SetRegister("ECX", 2); cpu.SetRegister("EDX", 3); cpu.SetRegister("EBX", 4);
        cpu.SetRegister("EBP", 5); cpu.SetRegister("ESI", 6); cpu.SetRegister("EDI", 7); cpu.SetRegister("ESP", 0xABCD8000);
        cpu.Step(); cpu.GetRegister("ESP").Should().Be(0xABCD7FE0);
        bus.Value(0x7FEC, 32).Should().Be(0xABCD8000);
        cpu.SetRegister("ESP", 0x12347FE0); cpu.Step();
        cpu.GetRegister("EAX").Should().Be(1); cpu.GetRegister("ECX").Should().Be(2);
        cpu.GetRegister("EDX").Should().Be(3); cpu.GetRegister("EBX").Should().Be(4);
        cpu.GetRegister("EBP").Should().Be(5); cpu.GetRegister("ESI").Should().Be(6); cpu.GetRegister("EDI").Should().Be(7);
        cpu.GetRegister("ESP").Should().Be(0xABCD8000);
    }

    [Fact]
    public void PopRmWithEspBase_InProtectedMode32BitStack_ShouldUseFullEspAfterPop()
    {
        var (cpu, bus) = Create([0x8F, 0x44, 0x24, 0x04]); // POP dword [ESP+4]
        cpu.State.CR0 |= 1;
        cpu.State.CS = 8; cpu.State.CsCache = new(8, 0, 0xFFFFF, 0x9B, true, false, true);
        cpu.State.SS = 0x10; cpu.State.SsCache = new(0x10, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.DS = 0x18; cpu.State.DsCache = new(0x18, 0, uint.MaxValue, 0x93, true, false, true);
        cpu.State.ESP = 0xF8004DD4;
        bus.Put(0xF8004DD4, 0x12345678, 32);
        bus.Put(0x00004DD4, 0xDEADBEEF, 32);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.State.ESP.Should().Be(0xF8004DD8);
        bus.Value(0xF8004DDC, 32).Should().Be(0x12345678);
        bus.Value(0x00004DDC, 32).Should().Be(0);
    }

    [Fact]
    public void RepMovsd_ShouldSliceBetweenElementsAndResumeFromPrefixAfterIrq()
    {
        var (cpu, bus) = Create([0xF3, 0x67, 0x66, 0xA5]);
        cpu.SetRegister("ESI", 0x1000); cpu.SetRegister("EDI", 0x2000); cpu.SetRegister("ECX", 2); cpu.SetRegister("EFLAGS", 0x202);
        bus.Put(0x1000, 0x12345678, 32); bus.Put(0x1004, 0x9ABCDEF0, 32);
        cpu.StepSlice().Halted.Should().BeFalse();
        cpu.IsInstructionSliceContinuation.Should().BeTrue(); cpu.GetRegister("ECX").Should().Be(1);
        cpu.GetRegister("EIP").Should().Be(0x100); bus.Value(0x2000, 32).Should().Be(0x12345678);
        cpu.InterruptVector = 0x20; cpu.SetIrq(true); bus.Put(0x80, 0x300, 16); bus.Put(0x82, 0x4000, 16);
        cpu.StepSlice(); cpu.GetRegister("EIP").Should().Be(0x300); cpu.GetRegister("CS").Should().Be(0x4000);
        cpu.SetIrq(false); bus.Write(0x40300, 0xCF); // IRET handler at 4000:0300
        cpu.SetRegister("SS", 0); // same flat test stack
        cpu.StepSlice(); cpu.GetRegister("EIP").Should().Be(0x100);
        cpu.StepSlice(); cpu.IsInstructionSliceContinuation.Should().BeFalse();
        cpu.GetRegister("ECX").Should().Be(0); bus.Value(0x2004, 32).Should().Be(0x9ABCDEF0);
    }

    [Fact]
    public void StiShadowAndTrapFlag_ShouldDeliverAtInstructionBoundaries()
    {
        var (cpu, bus) = Create([0xFB, 0xB8, 0x34, 0x12, 0xB8, 0x78, 0x56]);
        cpu.InterruptVector = 0x20; cpu.SetIrq(true); bus.Put(0x80, 0x300, 16); bus.Put(0x82, 0x4000, 16);
        cpu.Step(); cpu.GetRegister("EIP").Should().Be(0x101);
        cpu.Step(); cpu.GetRegister("AX").Should().Be(0x1234); cpu.GetRegister("EIP").Should().Be(0x104);
        cpu.Step(); cpu.GetRegister("EIP").Should().Be(0x300);
        cpu.SetIrq(false);

        var (trap, trapBus) = Create([0xB8, 0x34, 0x12]);
        trap.SetRegister("EFLAGS", 0x102); trapBus.Put(4, 0x500, 16); trapBus.Put(6, 0x6000, 16);
        trap.Step(); trap.GetRegister("CS").Should().Be(0x6000); trap.GetRegister("EIP").Should().Be(0x500);
        trapBus.Value(0x7FFA, 16).Should().Be(0x103); trap.GetRegister("AX").Should().Be(0x1234);
    }

    [Fact]
    public void EnterLeaveXlatAndPushfd_ShouldUseSelectedWidthsAndAddressSize()
    {
        var (cpu, bus) = Create([0x66, 0xC8, 0x10, 0, 0, 0x66, 0xC9, 0x66, 0x9C, 0x66, 0x9D, 0x67, 0xD7]);
        cpu.SetRegister("EBP", 0x12345678); cpu.SetRegister("ESP", 0xABCD8000);
        cpu.Step(); cpu.GetRegister("EBP").Should().Be(0x7FFC); cpu.GetRegister("ESP").Should().Be(0xABCD7FEC);
        bus.Value(0x7FFC, 32).Should().Be(0x12345678);
        cpu.Step(); cpu.GetRegister("EBP").Should().Be(0x12345678); cpu.GetRegister("ESP").Should().Be(0xABCD8000);
        cpu.SetRegister("EFLAGS", 0xCD7); cpu.Step(); cpu.GetRegister("ESP").Should().Be(0xABCD7FFC);
        cpu.SetRegister("EFLAGS", 2); cpu.Step(); cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
        cpu.SetRegister("EBX", 0x2010); cpu.SetRegister("AL", 3); bus.Write(0x2013, 0xA5); cpu.Step();
        cpu.GetRegister("AL").Should().Be(0xA5);
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void UnaryOverflow_ShouldUseSelectedSignBitAndKeepIncDecCarry(int width)
    {
        foreach (var operation in new[] { 0, 1, 3 })
        {
            var code = Prefix(width);
            code.Add((byte)(operation == 3 ? width == 8 ? 0xF6 : 0xF7 : width == 8 ? 0xFE : 0xFF));
            code.Add((byte)(0xC3 | (operation << 3)));
            var (cpu, _) = Create(code);
            var sign = 1u << (width - 1);
            cpu.SetRegister("EBX", operation == 0 ? sign - 1 : sign);
            cpu.SetRegister("EFLAGS", 3);
            cpu.Step();
            ((uint)cpu.GetRegister("EBX") & Mask(width)).Should().Be(operation == 1 ? sign - 1 : sign);
            ((uint)cpu.GetRegister("EFLAGS") & 0x801).Should().Be(0x801);
        }
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void MultiplyDivideMemory_ShouldMatchRegisterForms(int width)
    {
        foreach (var operation in new[] { 4, 5, 6, 7 })
        {
            var code = Prefix(width); code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); AddMemory(code, operation, false);
            var (cpu, bus) = Create(code);
            uint initial = operation switch { 4 => 4, 5 => 0xFFFFFFFC, 6 => 12, _ => 0xFFFFFFF4 };
            cpu.SetRegister("EAX", initial);
            cpu.SetRegister("EDX", operation is 5 or 7 ? uint.MaxValue : 0u);
            if (width == 8 && operation == 7) cpu.SetRegister("AX", 0xFFF4);
            bus.Put(0x2000, 3, width);
            cpu.Step();
            var expected = operation switch { 4 => 12u, 5 => 0xFFFFFFF4u, 6 => 4u, _ => 0xFFFFFFFCu };
            ((uint)cpu.GetRegister("EAX") & Mask(width)).Should().Be(expected & Mask(width));
        }
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(32)]
    public void SignedMultiplyMinimumByMinusOne_ShouldSetOverflow(int width)
    {
        var code = Prefix(width); code.Add((byte)(width == 8 ? 0xF6 : 0xF7)); code.Add(0xEB);
        var (cpu, _) = Create(code);
        cpu.SetRegister("EAX", 1u << (width - 1)); cpu.SetRegister("EBX", Mask(width));
        cpu.Step();
        ((uint)cpu.GetRegister("EAX") & Mask(width)).Should().Be(1u << (width - 1));
        ((uint)cpu.GetRegister("EFLAGS") & 0x801).Should().Be(0x801);
    }

    [Theory]
    [InlineData(0, 0x80000000u, false, 1u, 0x801u)]
    [InlineData(1, 1u, false, 0x80000000u, 0x801u)]
    [InlineData(2, 0x40000000u, false, 0x80000000u, 0x800u)]
    [InlineData(3, 1u, false, 0u, 1u)]
    [InlineData(4, 0x40000000u, false, 0x80000000u, 0x800u)]
    [InlineData(5, 0x80000000u, false, 0x40000000u, 0x800u)]
    [InlineData(7, 0x80000000u, false, 0xC0000000u, 0u)]
    public void SingleBitShiftsRotates_ShouldSetDefinedOverflowAndCarry(int operation, uint initial, bool carry, uint expected, uint flags)
    {
        var (cpu, _) = Create([0x66, 0xD1, (byte)(0xC3 | (operation << 3))]);
        cpu.SetRegister("EBX", initial); cpu.SetRegister("EFLAGS", 0x44 | 2u | (carry ? 1u : 0));
        cpu.Step();
        cpu.GetRegister("EBX").Should().Be(expected);
        ((uint)cpu.GetRegister("EFLAGS") & 0x801).Should().Be(flags);
        if (operation < 4) ((uint)cpu.GetRegister("EFLAGS") & 0xC4).Should().Be(0x44);
    }

    [Theory]
    [InlineData(8, 0, 8, 0x81u, 0x81u, 1u)]
    [InlineData(8, 1, 8, 0x80u, 0x80u, 1u)]
    [InlineData(16, 0, 16, 0x8001u, 0x8001u, 1u)]
    [InlineData(16, 2, 17, 0x8001u, 0x8001u, 0u)]
    [InlineData(32, 0, 32, 0x80000001u, 0x80000001u, 0u)]
    [InlineData(32, 0, 33, 0x80000001u, 3u, 1u)]
    [InlineData(32, 4, 31, 1u, 0x80000000u, 0u)]
    public void ShiftCounts_ShouldApply386MaskAndFullRotationSemantics(int width, int operation, byte count, uint initial, uint expected, uint carry)
    {
        var code = Prefix(width); code.Add((byte)(width == 8 ? 0xC0 : 0xC1)); code.Add((byte)(0xC3 | (operation << 3))); code.Add(count);
        var (cpu, _) = Create(code);
        cpu.SetRegister("EBX", initial); cpu.SetRegister("EFLAGS", 2);
        cpu.Step();
        ((uint)cpu.GetRegister("EBX") & Mask(width)).Should().Be(expected);
        ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(carry);
    }

    [Theory]
    [InlineData(0, "ES")] [InlineData(2, "SS")] [InlineData(3, "DS")] [InlineData(4, "FS")] [InlineData(5, "GS")]
    public void SegmentMoves_ShouldLoadAllWritableRealModeSegmentsWithoutChangingFlags(int segment, string name)
    {
        var (cpu, _) = Create([0x8E, (byte)(0xC0 | (segment << 3)), 0x8C, (byte)(0xC3 | (segment << 3))]);
        cpu.SetRegister("AX", 0x1234); cpu.SetRegister("EBX", 0xABCDFFFF); cpu.SetRegister("EFLAGS", 0xCD7);
        cpu.Step(); cpu.Step();
        cpu.GetRegister(name).Should().Be(0x1234);
        cpu.GetRegister("EBX").Should().Be(0xABCD1234);
        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
    }
    [Fact]
    public void DivideFault_ShouldUseRelocatedIdtrAndStackCacheWithSixByteFrame()
    {
        var (cpu, bus) = Create([0x66, 0xF7, 0xF3]);
        cpu.State.IdtrBase = 0x3000;
        cpu.SetRegister("SS", 0xABC0); cpu.SetRegister("ESP", 0x12348000);
        bus.Put(0x3000, 0x789A, 16); bus.Put(0x3002, 0x3456, 16);
        cpu.SetRegister("EAX", 0x12345678); cpu.SetRegister("EBX", 0); cpu.SetRegister("EFLAGS", 0xFD7);
        cpu.Step();
        cpu.GetRegister("CS").Should().Be(0x3456);
        cpu.GetRegister("EIP").Should().Be(0x789A);
        cpu.GetRegister("ESP").Should().Be(0x12347FFA);
        cpu.State.CsCache.Base.Should().Be(0x34560u);
        bus.Value(0xB3BFA, 16).Should().Be(0x100);
        bus.Value(0xB3BFC, 16).Should().Be(0);
        bus.Value(0xB3BFE, 16).Should().Be(0xFD7);
        cpu.GetRegister("EAX").Should().Be(0x12345678);
    }

    [Fact]
    public void SuccessfulOrdinaryInstruction_ShouldClearRfWithoutChangingArithmeticFlags()
    {
        var (cpu, _) = Create([0xB8, 0x34, 0x12]);
        cpu.SetRegister("EFLAGS", 0x10CD7);
        cpu.Step();
        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
    }

    [Fact]
    public void RepeatedRegisterArithmetic_ShouldAllocateNoManagedObjectsAfterWarmup()
    {
        var (cpu, _) = Create([0x66, 0x05, 1, 0, 0, 0]);
        for (var i = 0; i < 100; i++) { cpu.State.EIP = 0x100; cpu.Step(); }
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) { cpu.State.EIP = 0x100; cpu.Step(); }
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        allocated.Should().Be(0);
    }
    private static uint Mask(int width) => width == 32 ? uint.MaxValue : (1u << width) - 1;
    private static uint Merge(uint original, uint value, int width) => (original & ~Mask(width)) | (value & Mask(width));
    [Fact]
    public void Clts_ShouldClearOnlyTheTaskSwitchedBit()
    {
        var (cpu, _) = Create([0x0F, 0x06]);
        cpu.SetRegister("CR0", 0x0E); // ET (bit 4) nie jest zapisywalny

        cpu.Step();

        cpu.GetRegister("CR0").Should().Be(0x06);
    }

    [Fact]
    public void ProtectedModeEntryAndExit_ShouldTransferThroughDescriptorAndReloadRealCache()
    {
        var (cpu, bus) = Create([
            0x66, 0xB8, 0x01, 0x00, 0x00, 0x00,       // mov eax,PE
            0x0F, 0x22, 0xC0,                         // mov cr0,eax
            0xEA, 0x00, 0x00, 0x08, 0x00             // jmp 0008:0000
        ]);
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x0F;
        bus.Put(0x1008, 0x2000FFFF, 32);
        bus.Put(0x100C, 0x00CF9A00, 32);             // present ring-0 32-bit code, page granular
        byte[] protectedCode = [
            0xB8, 0xEF, 0xBE, 0xAD, 0xDE,             // 32-bit mov eax,DEADBEEFh
            0xB8, 0x00, 0x00, 0x00, 0x00,             // mov eax,0
            0x0F, 0x22, 0xC0,                         // mov cr0,eax: clear PE
            0xEA, 0x80, 0x01, 0x00, 0x00              // jmp 0000:0180 in real mode
        ];
        for (var i = 0; i < protectedCode.Length; i++) bus.Write(0x2000u + (uint)i, protectedCode[i]);
        bus.Write(0x180, 0xB8); bus.Write(0x181, 0x00); bus.Write(0x182, 0x00);
        bus.Write(0x183, 0x8E); bus.Write(0x184, 0xD8); bus.Write(0x185, 0xF4);
        cpu.State.DS = 0x1234;
        cpu.State.DsCache = new(0x1234, 0xABCDE000, 0x12345, 0x93, false, false, true);

        cpu.Step(); cpu.Step();
        cpu.State.DsCache.Base.Should().Be(0xABCDE000);
        cpu.Step();
        cpu.State.DsCache.Base.Should().Be(0xABCDE000);
        for (var i = 0; i < 4; i++) cpu.Step();
        cpu.State.DsCache.Base.Should().Be(0xABCDE000);
        cpu.Step();
        cpu.State.DsCache.Base.Should().Be(0xABCDE000);
        cpu.Step(); cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0);
        cpu.GetRegister("CR0").Should().Be(0);
        cpu.GetRegister("CS").Should().Be(0);
        cpu.State.CsCache.Base.Should().Be(0);
        // 386: ładowanie segmentu w trybie rzeczywistym zmienia selektor i bazę, limit zostaje z ostatniego deskryptora ("unreal mode", HIMEM.SYS).
        cpu.State.CsCache.Limit.Should().Be(0xFFFFFFFF);
        cpu.State.DS.Should().Be(0);
        cpu.State.DsCache.Base.Should().Be(0);
        cpu.State.DsCache.Limit.Should().Be(0x12345);
        bus.Read(0x100D).Should().Be(0x9B);
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeEntry_ShouldStartAtCplZeroBeforeReloadingCs()
    {
        byte[] program = [
            0x66, 0xB8, 0x01, 0x00, 0x00, 0x00, // mov eax,1
            0x0F, 0x22, 0xC0,                   // mov cr0,eax
            0xEB, 0x00,                         // flush the prefetch queue
            0xBA, 0x08, 0x00,                   // mov dx,8 (ring-0 data selector)
            0x8E, 0xDA,                         // mov ds,dx
            0xF4                                // hlt
        ];
        var (cpu, bus) = Create(program);
        cpu.SetRegister("CS", 0x029D); // real-mode selector has RPL bits set, which are not the CPL.
        for (var i = 0; i < program.Length; i++) bus.Write(0x2AD0u + (uint)i, program[i]);
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x0F;
        bus.Put(0x1008, 0x0000FFFF, 32);
        bus.Put(0x100C, 0x00009200, 32); // present, writable ring-0 data segment.

        for (var i = 0; i < 6; i++) cpu.Step();

        cpu.Shutdown.Should().BeFalse();
        cpu.GetRegister("CR0").Should().Be(1);
        cpu.GetRegister("CS").Should().Be(0x029D);
        cpu.GetRegister("DS").Should().Be(8);
        cpu.State.DsCache.AccessRights.Should().Be(0x93); // accessed bit set after loading the descriptor.
        cpu.State.ProtectedModeEntryCplZero.Should().BeTrue();
        cpu.Halted.Should().BeTrue();
    }

    [Fact]
    public void ProtectedModeFarTransfer_ShouldLoad16BitCodeDefault()
    {
        var (cpu, bus) = Create([
            0x66, 0xB8, 0x01, 0x00, 0x00, 0x00,
            0x0F, 0x22, 0xC0,
            0xEA, 0x00, 0x00, 0x08, 0x00
        ]);
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x0F;
        bus.Put(0x1008, 0x3000FFFF, 32);
        bus.Put(0x100C, 0x008F9A00, 32);             // present ring-0 16-bit code, page granular
        bus.Write(0x3000, 0xB8); bus.Write(0x3001, 0x34); bus.Write(0x3002, 0x12); bus.Write(0x3003, 0xF4);

        cpu.Step(); cpu.Step(); cpu.Step();

        cpu.State.CsCache.Default32Bit.Should().BeFalse();
        cpu.GetRegister("EIP").Should().Be(0);
        cpu.Step(); cpu.Step();
        cpu.GetRegister("AX").Should().Be(0x1234);
        cpu.Halted.Should().BeTrue();
    }

    [Theory]
    [InlineData(0x92, 13)] // data segment is not a valid far code target
    [InlineData(0x1A, 11)] // code target is not present
    [InlineData(0xFA, 13)] // nonconforming DPL 3 code cannot be entered from CPL 0
    public void ProtectedModeFarTransfer_ShouldRejectInvalidCodeDescriptors(int access, int vector)
    {
        var (cpu, bus) = Create([
            0x66, 0xB8, 0x01, 0x00, 0x00, 0x00,
            0x0F, 0x22, 0xC0,
            0xEA, 0x00, 0x00, 0x08, 0x00
        ]);
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x0F;
        bus.Put(0x1008, 0x2000FFFF, 32);
        bus.Put(0x100C, (uint)(0x00CF0000 | (access << 8)), 32);
        cpu.Step(); cpu.Step();
        ConfigureFaultGate(cpu, bus, (byte)vector);
        cpu.Step();
        cpu.GetRegister("CS").Should().Be(0x18);
        cpu.GetRegister("EIP").Should().Be(0x200);
    }

    [Fact]
    public void ProtectedModeControlRegisterAccess_ShouldFaultOutsideRingZero()
    {
        var (cpu, bus) = Create([0x0F, 0x20, 0xC0]); // mov eax,cr0
        cpu.State.CR0 = 1;
        cpu.State.CS = 3;
        cpu.State.CsCache = cpu.State.CsCache with { Selector = 3 };
        ConfigureFaultGate(cpu, bus, 13);

        cpu.Step();
        cpu.GetRegister("EIP").Should().Be(0x200);
    }

    [Theory]
    [InlineData(0xCC, 3)]
    [InlineData(0xCD, 0x21)]
    public void SoftwareInterrupt_ShouldPushReturnFrameAndEnterVector(int opcode, int vector)
    {
        var code = opcode == 0xCC ? new byte[] { 0xCC } : new byte[] { 0xCD, (byte)vector };
        var (cpu, bus) = Create(code);
        cpu.SetRegister("EFLAGS", 0xAD7);
        bus.Put((uint)vector * 4, 0x1234, 16);
        bus.Put((uint)vector * 4 + 2, 0x2000, 16);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(0x2000);
        cpu.GetRegister("EIP").Should().Be(0x1234);
        cpu.GetRegister("SP").Should().Be(0x7FFA);
        bus.Value(0x7FFA, 16).Should().Be((uint)(opcode == 0xCC ? 0x101 : 0x102));
        bus.Value(0x7FFC, 16).Should().Be(0);
        bus.Value(0x7FFE, 16).Should().Be(0xAD7);
        (cpu.GetRegister("EFLAGS") & 0x300).Should().Be(0);
    }

    [Theory]
    [InlineData(0x000)]
    [InlineData(0x800)]
    public void Into_ShouldInterruptOnlyWhenOverflowIsSet(int flags)
    {
        var (cpu, bus) = Create([0xCE]);
        cpu.SetRegister("EFLAGS", flags | 2);
        bus.Put(4 * 4, 0x1234, 16);
        bus.Put(4 * 4 + 2, 0x2000, 16);

        cpu.Step();

        cpu.GetRegister("CS").Should().Be(flags == 0 ? 0 : 0x2000);
        cpu.GetRegister("EIP").Should().Be(flags == 0 ? 0x101 : 0x1234);
        cpu.GetRegister("SP").Should().Be(flags == 0 ? 0x8000 : 0x7FFA);
    }

    [Fact]
    public void MachineRun_ShouldBatchRepStringOps_WhileStepSlicePreservesSingleElement()
    {
        // Arrange — single-element Step / StepSlice on REP MOVSD (ECX = 4)
        byte[] movsdProgram = [0xF3, 0x66, 0x67, 0xA5, 0xF4]; // REP MOVSD (32-bit addr/op) + HLT
        var (sliceCpu, sliceBus) = Create(movsdProgram);
        sliceCpu.SetRegister("ECX", 4);
        sliceCpu.SetRegister("ESI", 0x2000);
        sliceCpu.SetRegister("EDI", 0x3000);
        for (uint i = 0; i < 4; i++) sliceBus.Put(0x2000 + i * 4, 0x11223340u + i, 32);

        // Act
        var step1 = sliceCpu.Step();
        var cont1 = sliceCpu.IsInstructionSliceContinuation;
        var ecxAfter1 = sliceCpu.State.ECX;
        var firstSlotAfterStep1 = sliceBus.Value(0x3000, 32);
        var secondSlotAfterStep1 = sliceBus.Value(0x3004, 32);
        var step2 = sliceCpu.StepSlice();
        var cont2 = sliceCpu.IsInstructionSliceContinuation;
        var ecxAfter2 = sliceCpu.State.ECX;
        var secondSlotAfterStep2 = sliceBus.Value(0x3004, 32);
        var step3 = sliceCpu.StepSlice();
        var cont3 = sliceCpu.IsInstructionSliceContinuation;
        var step4 = sliceCpu.Step();
        var cont4 = sliceCpu.IsInstructionSliceContinuation;

        // Assert
        step1.Cycles.Should().Be(7);
        cont1.Should().BeTrue();
        ecxAfter1.Should().Be(3);
        firstSlotAfterStep1.Should().Be(0x11223340u);
        secondSlotAfterStep1.Should().Be(0);

        step2.Cycles.Should().Be(7);
        cont2.Should().BeTrue();
        ecxAfter2.Should().Be(2);
        secondSlotAfterStep2.Should().Be(0x11223341u);

        step3.Cycles.Should().Be(7);
        cont3.Should().BeTrue();
        step4.Cycles.Should().Be(7);
        cont4.Should().BeFalse();
        sliceCpu.State.ECX.Should().Be(0);
        sliceCpu.State.ESI.Should().Be(0x2010);
        sliceCpu.State.EDI.Should().Be(0x3010);
        sliceCpu.State.EIP.Should().Be(0x104);

        // Arrange — batched Machine.RunFastCore vs single-step reference on REP MOVSD (ECX = 12)
        const int movsdCount = 12;
        var (refMovsdCpu, refMovsdBus) = CreateSyncProgram(movsdProgram);
        var (batchedMovsdCpu, batchedMovsdBus) = CreateSyncProgram(movsdProgram);
        foreach (var (cpu, bus) in new[] { (refMovsdCpu, refMovsdBus), (batchedMovsdCpu, batchedMovsdBus) })
        {
            cpu.SetRegister("ECX", movsdCount);
            cpu.SetRegister("ESI", 0x2000);
            cpu.SetRegister("EDI", 0x3000);
            for (uint i = 0; i < movsdCount; i++) bus.Put(0x2000 + i * 4, 0xA0B0C000u + i, 32);
        }
        var batchedMovsdMachine = new Machine(batchedMovsdCpu, batchedMovsdBus, [], new MachineTiming(20_000_000), deviceBatchCycles: 64);

        // Act
        while (!refMovsdCpu.Halted) refMovsdCpu.Step();
        var movsdRun = batchedMovsdMachine.Run(10_000, CancellationToken.None);

        // Assert
        movsdRun.Reason.Should().Be(StopReason.Halted);
        batchedMovsdCpu.State.ECX.Should().Be(0).And.Be(refMovsdCpu.State.ECX);
        batchedMovsdCpu.State.ESI.Should().Be(0x2000u + movsdCount * 4).And.Be(refMovsdCpu.State.ESI);
        batchedMovsdCpu.State.EDI.Should().Be(0x3000u + movsdCount * 4).And.Be(refMovsdCpu.State.EDI);
        batchedMovsdMachine.TotalCpuCycles.Should().Be(7 * movsdCount + 2).And.Be(refMovsdCpu.TotalCycles);
        for (uint i = 0; i < movsdCount; i++)
            batchedMovsdBus.Value(0x3000 + i * 4, 32).Should().Be(refMovsdBus.Value(0x3000 + i * 4, 32));

        // Arrange — batched Machine.RunFastCore vs single-step reference on REPE CMPSB (mismatch at index 5 of 12)
        byte[] cmpsbProgram = [0xF3, 0x67, 0xA6, 0xF4]; // REPE CMPSB (32-bit addr) + HLT
        var (refCmpsCpu, refCmpsBus) = CreateSyncProgram(cmpsbProgram);
        var (batchedCmpsCpu, batchedCmpsBus) = CreateSyncProgram(cmpsbProgram);
        foreach (var (cpu, bus) in new[] { (refCmpsCpu, refCmpsBus), (batchedCmpsCpu, batchedCmpsBus) })
        {
            cpu.SetRegister("ECX", 12);
            cpu.SetRegister("ESI", 0x2000);
            cpu.SetRegister("EDI", 0x3000);
            for (uint i = 0; i < 12; i++)
            {
                bus.Write(0x2000 + i, (byte)(0x40 + i));
                bus.Write(0x3000 + i, (byte)(i == 5 ? 0x99 : 0x40 + i));
            }
        }
        var batchedCmpsMachine = new Machine(batchedCmpsCpu, batchedCmpsBus, [], new MachineTiming(20_000_000), deviceBatchCycles: 64);

        // Act
        while (!refCmpsCpu.Halted) refCmpsCpu.Step();
        var cmpsRun = batchedCmpsMachine.Run(10_000, CancellationToken.None);

        // Assert
        cmpsRun.Reason.Should().Be(StopReason.Halted);
        batchedCmpsCpu.State.ECX.Should().Be(6).And.Be(refCmpsCpu.State.ECX);
        batchedCmpsCpu.State.ESI.Should().Be(0x2006).And.Be(refCmpsCpu.State.ESI);
        batchedCmpsCpu.State.EDI.Should().Be(0x3006).And.Be(refCmpsCpu.State.EDI);
        (batchedCmpsCpu.State.EFLAGS & 0x40).Should().Be(0);
        batchedCmpsMachine.TotalCpuCycles.Should().Be(7 * 6 + 2).And.Be(refCmpsCpu.TotalCycles);
    }

    [Fact]
    public void MachineRun_ShouldBatchHaltedCyclesAndWakeOnIrq()
    {
        // Arrange
        byte[] program = [0xFB, 0xF4, 0xB3, 0x77, 0xF4]; // STI; HLT; MOV BL, 0x77; HLT
        var (cpu, bus) = CreateSyncProgram(program);
        // ISR at vector 0x20 -> 0x2000:0x0000: MOV AL, 0x5A; IRET
        bus.Put(0x20 * 4, 0x0000, 16);
        bus.Put(0x20 * 4 + 2, 0x2000, 16);
        bus.Write(0x20000, 0xB0);
        bus.Write(0x20001, 0x5A);
        bus.Write(0x20002, 0xCF);

        var advanceCalls = new List<long>();
        var device = new Mock<IDevice>();
        device.Setup(d => d.Advance(It.IsAny<long>())).Callback<long>(cycles =>
        {
            advanceCalls.Add(cycles);
            if (advanceCalls.Count == 3)
                cpu.RaiseMaskableInterrupt(0x20);
        });
        var machine = new Machine(cpu, bus, [device.Object], new MachineTiming(20_000_000), continueWhenHalted: true, deviceBatchCycles: 64);

        // Act
        var haltedPhase = machine.Run(192, CancellationToken.None);
        var wakePhase = machine.Run(200, CancellationToken.None);

        // Assert
        haltedPhase.Reason.Should().Be(StopReason.BudgetReached);
        haltedPhase.CyclesExecuted.Should().Be(192);
        advanceCalls.Take(3).Should().Equal(64L, 64L, 64L);

        wakePhase.Reason.Should().Be(StopReason.BudgetReached);
        cpu.State.AL.Should().Be(0x5A);
        cpu.State.BL.Should().Be(0x77);
        cpu.Halted.Should().BeTrue();
        cpu.State.EIP.Should().Be(0x105);
    }

    [Fact]
    public void V86PrivilegeTrapsAndIret_ShouldAllocateZeroManagedBytes()
    {
        // Arrange
        var bus = new FlatRamBus(0x20000);
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.State.CR0 = 1;
        cpu.State.GdtrBase = 0x1000;
        cpu.State.GdtrLimit = 0x37;
        WriteFlatDescriptor(bus, 0x1008, 0, 0xFFFFF, 0x9B, 0xC); // 32-bit ring-0 code
        WriteFlatDescriptor(bus, 0x1010, 0, 0xFFFFF, 0x93, 0xC); // 32-bit ring-0 data
        cpu.State.IdtrBase = 0x5000;
        cpu.State.IdtrLimit = 0x7FF;
        // #GP (vector 13) -> 0x08:0x0200 (32-bit interrupt gate)
        bus.Put(0x5000 + 13 * 8, 0x00080200u, 32);
        bus.Put(0x5000 + 13 * 8 + 4, 0x00008E00u, 32);
        // TSS at 0x3000 with ring-0 SS0=0x10, ESP0=0x9000
        cpu.State.TrSelector = 0x28;
        cpu.State.TrCache = new(0x28, 0x3000, 0x67, 0x89, false, false, true);
        bus.Put(0x3004, 0x9000, 32);
        bus.Put(0x3008, 0x10, 16);
        // V86 guest at 0x0456:0x0100 -> HLT (0xF4)
        cpu.State.CS = 0x0456;
        cpu.State.CsCache = new(0x0456, 0x4560, 0xFFFF, 0x9B, false, false, true);
        cpu.State.SS = 0x0789;
        cpu.State.SsCache = new(0x0789, 0x7890, 0xFFFF, 0x93, false, false, true);
        cpu.State.ES = 0x11; cpu.State.EsCache = new(0x11, 0x110, 0xFFFF, 0x93, false, false, true);
        cpu.State.DS = 0x22; cpu.State.DsCache = new(0x22, 0x220, 0xFFFF, 0x93, false, false, true);
        cpu.State.FS = 0x33; cpu.State.FsCache = new(0x33, 0x330, 0xFFFF, 0x93, false, false, true);
        cpu.State.GS = 0x44; cpu.State.GsCache = new(0x44, 0x440, 0xFFFF, 0x93, false, false, true);
        cpu.State.EIP = 0x100;
        cpu.State.ESP = 0x7000;
        cpu.State.EFLAGS = 0x23002;
        bus.Write(0x4660, 0xF4); // HLT in V86 -> #GP(0)
        // Protected #GP handler at 0x0200: ADD ESP, 4; IRETD
        bus.Write(0x0200, 0x83);
        bus.Write(0x0201, 0xC4);
        bus.Write(0x0202, 0x04);
        bus.Write(0x0203, 0xCF);

        for (var i = 0; i < 50; i++)
        {
            cpu.Step(); // V86 HLT -> #GP
            cpu.Step(); // ADD ESP, 4
            cpu.Step(); // IRETD -> back to V86
        }

        // Act
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                cpu.Step();
                cpu.Step();
                cpu.Step();
            }
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        // Assert
        allocated.Should().Be(0);
        (cpu.State.EFLAGS & 0x20000).Should().NotBe(0);
        cpu.State.CS.Should().Be(0x0456);
        cpu.State.EIP.Should().Be(0x100);
        cpu.State.ESP.Should().Be(0x7000);
        cpu.Shutdown.Should().BeFalse();
    }

    private static List<byte> Prefix(int width, bool address32 = false)
    {
        var code = new List<byte>();
        if (width == 32) code.Add(0x66);
        if (address32) code.Add(0x67);
        return code;
    }
    private static void AddValue(List<byte> code, uint value, int width)
    {
        for (var i = 0; i < width / 8; i++) code.Add((byte)(value >> (8 * i)));
    }
    private static void AddMemory(List<byte> code, int reg, bool address32)
    {
        code.Add((byte)((reg << 3) | (address32 ? 5 : 6)));
        AddValue(code, 0x2000, address32 ? 32 : 16);
    }
    private static (Cpu80386 Cpu, TestBus Bus) Create(IEnumerable<byte> program, IPortBus? ports = null)
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, ports ?? new TestPorts());
        cpu.SetRegister("CS", 0); cpu.SetRegister("EIP", 0x100); cpu.SetRegister("SP", 0x8000);
        uint offset = 0x100;
        foreach (var value in program) bus.Write(offset++, value);
        foreach (var vector in new[] { 0, 6, 12, 13 })
        {
            bus.Put((uint)vector * 4, (uint)(0x400 + vector * 0x10), 16);
            bus.Put((uint)vector * 4 + 2, 0x2000, 16);
        }
        return (cpu, bus);
    }
    private static void AssertFault(Cpu80386 cpu, TestBus bus, int vector, ushort flags)
    {
        cpu.GetRegister("CS").Should().Be(0x2000);
        cpu.GetRegister("EIP").Should().Be(0x400 + vector * 0x10);
        cpu.GetRegister("SP").Should().Be(0x7FFA);
        bus.Value(0x7FFA, 16).Should().Be(0x100);
        bus.Value(0x7FFC, 16).Should().Be(0);
        bus.Value(0x7FFE, 16).Should().Be(flags);
    }

    private static void ConfigureFaultGate(Cpu80386 cpu, TestBus bus, byte vector)
    {
        var cpl = (byte)(cpu.State.CS & 3);
        var selector = (ushort)(0x18 | cpl);
        cpu.State.GdtrLimit = Math.Max(cpu.State.GdtrLimit, (ushort)0x1F);
        WriteDescriptor(bus, cpu.State.GdtrBase + 0x18, 0, 0xFFFFF, (byte)(0x9B | (cpl << 5)), 0xC);
        var idt = cpu.State.IdtrBase = 0x5000;
        cpu.State.IdtrLimit = 0x7FF;
        var address = idt + (uint)vector * 8;
        bus.Put(address, 0x00000200u | ((uint)selector << 16), 32);
        bus.Write(address + 4, 0); bus.Write(address + 5, (byte)(0x8E | (cpl << 5)));
        bus.Write(address + 6, 0); bus.Write(address + 7, 0);
    }
    private static void WriteDescriptor(TestBus bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Put(address, (limit & 0xFFFF) | ((baseAddress & 0xFFFF) << 16), 32);
        bus.Put(address + 4, ((baseAddress >> 16) & 0xFF) | ((uint)access << 8) | (limit & 0xF0000) | ((uint)flags << 20) | (baseAddress & 0xFF000000), 32);
    }
    private sealed class TestBus : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public List<(uint Address, byte Value)> Writes { get; } = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) { _memory[address] = value; Writes.Add((address, value)); }
        public void Put(uint address, uint value, int width) { for (var i = 0; i < width / 8; i++) Write(address + (uint)i, (byte)(value >> (8 * i))); }
        public uint Value(uint address, int width) { uint value = 0; for (var i = 0; i < width / 8; i++) value |= (uint)Read(address + (uint)i) << (8 * i); return value; }
    }
    private static (Cpu80386 Cpu, SyncTestBus Bus) CreateSyncProgram(IEnumerable<byte> program)
    {
        var bus = new SyncTestBus(0x40000);
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("SP", 0x8000);
        uint offset = 0x100;
        foreach (var value in program) bus.Write(offset++, value);
        return (cpu, bus);
    }

    private static void WriteFlatDescriptor(FlatRamBus bus, uint address, uint baseAddress, uint limit, byte access, byte flags)
    {
        bus.Put(address, (limit & 0xFFFF) | ((baseAddress & 0xFFFF) << 16), 32);
        bus.Put(address + 4, ((baseAddress >> 16) & 0xFF) | ((uint)access << 8) | (limit & 0xF0000) | ((uint)flags << 20) | (baseAddress & 0xFF000000), 32);
    }

    private sealed class FlatRamBus(int size) : IWideBus
    {
        private readonly byte[] _ram = new byte[size];
        public byte Read(uint address) => address < (uint)_ram.Length ? _ram[address] : (byte)0xFF;
        public void Write(uint address, byte value) { if (address < (uint)_ram.Length) _ram[address] = value; }
        public void Put(uint address, uint value, int width) { for (var i = 0; i < width / 8; i++) Write(address + (uint)i, (byte)(value >> (8 * i))); }
    }

    private sealed class SyncTestBus(int size) : IWideBus, IDeviceAccessSync
    {
        private readonly byte[] _ram = new byte[size];
        public Action? BeforeDeviceAccess { get; set; }
        public byte Read(uint address) => address < (uint)_ram.Length ? _ram[address] : (byte)0xFF;
        public void Write(uint address, byte value) { if (address < (uint)_ram.Length) _ram[address] = value; }
        public void Put(uint address, uint value, int width) { for (var i = 0; i < width / 8; i++) Write(address + (uint)i, (byte)(value >> (8 * i))); }
        public uint Value(uint address, int width) { uint value = 0; for (var i = 0; i < width / 8; i++) value |= (uint)Read(address + (uint)i) << (8 * i); return value; }
    }

    private sealed class TestPorts : IPortBus
    {
        private readonly Dictionary<ushort, byte> _input = [];
        public List<ushort> Reads { get; } = [];
        public List<(ushort Port, byte Value)> Writes { get; } = [];
        public byte In(ushort port) { Reads.Add(port); return _input.GetValueOrDefault(port); }
        public void Out(ushort port, byte value) => Writes.Add((port, value));
        public void Put(ushort port, uint value) { for (var i = 0; i < 4; i++) _input[(ushort)(port + i)] = (byte)(value >> (8 * i)); }
        public uint OutputValue(ushort port, int width) { uint value = 0; for (var i = 0; i < width / 8; i++) value |= (uint)Writes.Single(x => x.Port == (ushort)(port + i)).Value << (8 * i); return value; }
    }
}
