using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

public sealed class Cpu80386ExtendedTests
{
    // Intel 80386 PRM: MOVSX/MOVZX, SETcc, BT/BTS/BTR/BTC, BSF/BSR, SHLD/SHRD,
    // IMUL, CBW/CWDE, CWD/CDQ and LGS/LSS/LFS. Undefined results/flags are excluded from goldens.
    // https://pdos.csail.mit.edu/6.828/2005/readings/i386/LGS.htm
    // https://people.freebsd.org/~jhb/386htm/SHLD.htm
    // https://www.cs.yale.edu/flint/cs422/readings/i386/IMUL.htm

    [Theory]
    [InlineData(16, 8)] [InlineData(32, 8)] [InlineData(32, 16)]
    public void ExtendMoves_ShouldCoverSignedUnsignedRegisterMemoryAndSourceBoundaries(int width, int sourceWidth)
    {
        foreach (var signExtend in new[] { false, true })
            foreach (var memory in new[] { false, true })
                foreach (var address32 in new[] { false, true })
                    foreach (var source in new[] { 0u, (1u << (sourceWidth - 1)) - 1, 1u << (sourceWidth - 1), Mask(sourceWidth) })
                    {
                        var code = Prefix(width, address32); code.Add(0x0F);
                        code.Add((byte)((signExtend ? 0xBE : 0xB6) + (sourceWidth == 16 ? 1 : 0)));
                        Operand(code, 0, memory, address32);
                        var (cpu, bus) = Create(code);
                        cpu.SetRegister("EAX", 0xAABBCCDD); cpu.SetRegister("EBX", source);
                        cpu.SetRegister("EFLAGS", 0xCD7); bus.Put(0x2000, source, sourceWidth);
                        var negative = signExtend && (source & (1u << (sourceWidth - 1))) != 0;
                        var extended = negative ? source | ~Mask(sourceWidth) : source;
                        cpu.Step();
                        cpu.GetRegister("EAX").Should().Be(Merge(0xAABBCCDD, extended, width));
                        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                        cpu.GetRegister("EIP").Should().Be(0x100 + code.Count);
                    }
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)]
    [InlineData(4)] [InlineData(5)] [InlineData(6)] [InlineData(7)]
    [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
    [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    public void Setcc_ShouldMatchCompleteFiveFlagTruthTableForByteRegisterAndMemory(int condition)
    {
        // Bit n is the condition result for n=(CF | ZF<<1 | SF<<2 | OF<<3 | PF<<4).
        uint[] truth = [0xFF00FF00, 0x00FF00FF, 0xAAAAAAAA, 0x55555555, 0xCCCCCCCC, 0x33333333,
            0xEEEEEEEE, 0x11111111, 0xF0F0F0F0, 0x0F0F0F0F, 0xFFFF0000, 0x0000FFFF,
            0x0FF00FF0, 0xF00FF00F, 0xCFFCCFFC, 0x30033003];
        for (var flagsIndex = 0; flagsIndex < 32; flagsIndex++)
            foreach (var memory in new[] { false, true })
            {
                var code = Prefix(32, memory); code.AddRange([0x0F, (byte)(0x90 + condition)]);
                if (memory) Operand(code, 0, true, true); else code.Add(0xC4); // AH, not SP.
                var (cpu, bus) = Create(code);
                uint flags = 0x412u | (uint)(flagsIndex & 1) | ((uint)(flagsIndex & 2) << 5)
                    | ((uint)(flagsIndex & 4) << 5) | ((uint)(flagsIndex & 8) << 8) | ((uint)(flagsIndex & 16) >> 2);
                cpu.SetRegister("EAX", 0xAABBCCDD); cpu.SetRegister("EFLAGS", flags); bus.Put(0x2000, 0xA5, 8);
                cpu.Step();
                var expected = (truth[condition] >> flagsIndex) & 1;
                if (memory) bus.Value(0x2000, 8).Should().Be(expected);
                else cpu.GetRegister("EAX").Should().Be((0xAABBCCDDu & 0xFFFF00FF) | (expected << 8));
                cpu.GetRegister("EFLAGS").Should().Be(flags);
            }
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void BitRegisterAndImmediateForms_ShouldMaskIndexAndModifyOnlySelectedBit(int width)
    {
        for (var operation = 0; operation < 4; operation++)
            foreach (var immediate in new[] { false, true })
                foreach (var index in new[] { 0u, (uint)width - 1, (uint)width, (uint)width + 1, 255u })
                    foreach (var set in new[] { false, true })
                    {
                        var code = Prefix(width); code.Add(0x0F);
                        code.Add((byte)(immediate ? 0xBA : 0xA3 + operation * 8));
                        code.Add((byte)(0xC3 | ((immediate ? operation + 4 : 2) << 3)));
                        if (immediate) code.Add((byte)index);
                        var (cpu, _) = Create(code);
                        var bit = 1u << (int)(index & (uint)(width - 1));
                        var original = set ? bit : 0u;
                        cpu.SetRegister("EBX", Merge(0xABCD0000, original, width)); cpu.SetRegister("EDX", index);
                        cpu.SetRegister("EFLAGS", set ? 2 : 3);
                        cpu.Step();
                        var expected = operation switch { 0 => original, 1 => bit, 2 => 0u, _ => set ? 0u : bit };
                        cpu.GetRegister("EBX").Should().Be(Merge(0xABCD0000, expected, width));
                        ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(set ? 1u : 0u);
                    }
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void MemoryBitStrings_ShouldUseSignedFloorIndexButImmediateStaysInsideWord(int width)
    {
        var bytes = width / 8;
        (int Index, int Delta, int Bit)[] cases = [(-1, -bytes, width - 1), (-width, -bytes, 0),
            (-width - 1, -2 * bytes, width - 1), (0, 0, 0), (width - 1, 0, width - 1),
            (width, bytes, 0), (2 * width - 1, bytes, width - 1)];
        foreach (var item in cases)
            for (var operation = 0; operation < 4; operation++)
            {
                var code = Prefix(width); code.AddRange([0x0F, (byte)(0xA3 + 8 * operation)]); Operand(code, 2, true, false);
                var (cpu, bus) = Create(code);
                var address = (uint)(0x2000 + item.Delta); var bit = 1u << item.Bit;
                cpu.SetRegister("EDX", item.Index); bus.Put(address, bit, width);
                cpu.Step();
                ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(1);
                bus.Value(address, width).Should().Be(operation is 2 or 3 ? 0u : bit);
            }
        var immediateCode = Prefix(width); immediateCode.AddRange([0x0F, 0xBA]); Operand(immediateCode, 5, true, false); immediateCode.Add((byte)width);
        var (immediateCpu, immediateBus) = Create(immediateCode);
        immediateBus.Put(0x2000, 0, width); immediateBus.Put((uint)(0x2000 + bytes), 0x1234, width);
        immediateCpu.Step();
        immediateBus.Value(0x2000, width).Should().Be(1);
        immediateBus.Value((uint)(0x2000 + bytes), width).Should().Be(0x1234);
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void BitStringOffset_ShouldWrapAtAddressSizeAfterNegativeOrPositiveCorrection(int width)
    {
        // Hardware corroboration: SingleStepTests/80386 SHA 459d49fbe6280e9ed46fee887b58dacd9cb880ab.
        // 0FA3 idx3 hash 0d32013d6ac6f43e8ef5fa6dead481aac679a740: EA=2843, index=-27918,
        // adjusted=-647, addr16=64889, no exception. This test exercises the simplified EA=0/index=-1 boundary.
        foreach (var address32 in new[] { false, true })
            foreach (var setInstruction in new[] { false, true })
                foreach (var negative in new[] { false, true })
                {
                    var ea = negative ? 0u : (uint)(0x10000 - width / 8);
                    var index = negative ? uint.MaxValue : (uint)width;
                    var target = negative ? (uint)(0x10000 - width / 8) : 0u;
                    var code = Prefix(width, address32); code.AddRange([0x0F, (byte)(setInstruction ? 0xAB : 0xA3)]);
                    Operand(code, 2, true, address32, ea);
                    var (cpu, bus) = Create(code);
                    cpu.SetRegister("EDX", index); cpu.SetRegister("EFLAGS", 3);
                    var bit = negative ? 1u << (width - 1) : 1u;
                    bus.Put(target, setInstruction ? 0u : bit, width);
                    cpu.Step();
                    if (address32)
                    {
                        AssertFault(cpu, bus, 13, 3);
                        bus.Value(target, width).Should().Be(setInstruction ? 0u : bit);
                    }
                    else
                    {
                        cpu.GetRegister("EIP").Should().Be(0x100 + code.Count);
                        ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(setInstruction ? 0u : 1u);
                        bus.Value(target, width).Should().Be(bit);
                    }
                }
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void BitScans_ShouldCoverZeroFirstLastAndMultipleSetBits(int width)
    {
        uint[] values = [0, 1, 1u << (width - 1), (1u << (width - 1)) | 8];
        int[] first = [-1, 0, width - 1, 3];
        int[] last = [-1, 0, width - 1, width - 1];
        foreach (var reverse in new[] { false, true })
            foreach (var memory in new[] { false, true })
                for (var i = 0; i < values.Length; i++)
                {
                    var code = Prefix(width); code.AddRange([0x0F, (byte)(reverse ? 0xBD : 0xBC)]); Operand(code, 0, memory, false);
                    var (cpu, bus) = Create(code);
                    cpu.SetRegister("EAX", 0xAABBCCDD); cpu.SetRegister("EBX", values[i]); bus.Put(0x2000, values[i], width);
                    cpu.Step();
                    ((uint)cpu.GetRegister("EFLAGS") & 0x40).Should().Be(i == 0 ? 0x40u : 0u);
                    if (i != 0) cpu.GetRegister("EAX").Should().Be(Merge(0xAABBCCDD, (uint)(reverse ? last[i] : first[i]), width));
                    // Zero-source destination and non-ZF flags are architecturally undefined; do not assert them.
                }
    }

    [Theory]
    [InlineData(16, false, 0x234Au, 1u)] [InlineData(16, true, 0xD123u, 0x80u)]
    [InlineData(32, false, 0x23456789u, 1u)] [InlineData(32, true, 0xF1234567u, 0x81u)]
    public void DoubleShifts_ShouldCoverImmediateClRegisterMemoryAndDefinedFlags(int width, bool right, uint expected, uint flags)
    {
        foreach (var useCl in new[] { false, true })
            foreach (var memory in new[] { false, true })
            {
                var code = Prefix(width); code.AddRange([0x0F, (byte)((right ? 0xAC : 0xA4) + (useCl ? 1 : 0))]);
                Operand(code, 2, memory, false); if (!useCl) code.Add(4);
                var (cpu, bus) = Create(code);
                var destination = width == 16 ? 0x1234u : 0x12345678u;
                var source = width == 16 ? 0xABCDu : 0x9ABCDEFFu;
                cpu.SetRegister("EBX", destination); cpu.SetRegister("EDX", source); cpu.SetRegister("CL", 4);
                cpu.SetRegister("EFLAGS", 0xCD7); bus.Put(0x2000, destination, width);
                cpu.Step();
                (memory ? bus.Value(0x2000, width) : (uint)cpu.GetRegister("EBX") & Mask(width)).Should().Be(expected);
                ((uint)cpu.GetRegister("EFLAGS") & 0xC5).Should().Be(flags);
                cpu.GetRegister("EDX").Should().Be(source);
            }
    }

    [Theory]
    [InlineData(false, 0x23456781u, 0x2340004Au)]
    [InlineData(true, 0x81234567u, 0x11234000u)]
    public void DoubleShifts_ShouldCaptureOverlappingSourceDestinationAndCl(bool right, uint sameRegister, uint clDestination)
    {
        var (cpu, _) = Create([0x66, 0x0F, (byte)(right ? 0xAC : 0xA4), 0xDB, 4]);
        cpu.SetRegister("EBX", 0x12345678); cpu.Step(); cpu.GetRegister("EBX").Should().Be(sameRegister);
        var (clCpu, _) = Create([0x66, 0x0F, (byte)(right ? 0xAD : 0xA5), 0xD9]);
        clCpu.SetRegister("ECX", 0x12340004); clCpu.SetRegister("EBX", 0xABCDEF01);
        clCpu.Step(); clCpu.GetRegister("ECX").Should().Be(clDestination);
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void DoubleShiftCounts_ShouldMaskFiveBitsAndLeaveUndefinedCasesOutOfOracle(int width)
    {
        foreach (var right in new[] { false, true })
            foreach (var count in new byte[] { 0, 1, 15, 16, 17, 31, 32, 33, 255 })
            {
                var code = Prefix(width); code.AddRange([0x0F, (byte)(right ? 0xAC : 0xA4), 0xD3, count]);
                var (cpu, _) = Create(code);
                cpu.SetRegister("EBX", 1); cpu.SetRegister("EDX", 0); cpu.SetRegister("EFLAGS", 0xCD7);
                cpu.Step();
                var effective = count & 31;
                if (effective == 0)
                {
                    cpu.GetRegister("EBX").Should().Be(1); cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                }
                else if (effective < width)
                {
                    var expected = right ? 0u : 1u << effective;
                    ((uint)cpu.GetRegister("EBX") & Mask(width)).Should().Be(expected);
                    ((uint)cpu.GetRegister("EFLAGS") & 1).Should().Be(right && effective == 1 ? 1u : 0u);
                }
                // PRM: for count >= width result and arithmetic flags are undefined, not modern-x86 goldens.
                cpu.GetRegister("EIP").Should().Be(0x100 + code.Count);
            }
    }

    [Theory]
    [InlineData(16)] [InlineData(32)]
    public void Imul_ShouldCoverTwoAndThreeOperandsImmediateSignAndTruncatedOverflow(int width)
    {
        (uint Source, uint Multiplier, uint Result, bool Overflow)[] cases =
        [(3, 0xFFFFFFFE, 0xFFFFFFFA, false), (1u << (width - 1), uint.MaxValue, 1u << (width - 1), true),
            ((1u << (width - 1)) - 1, 2, Mask(width) - 1, true), (1u << (width - 1), 1, 1u << (width - 1), false), (0, 3, 0, false)];
        foreach (var opcode in new[] { 0x0FAF, 0x69, 0x6B })
            foreach (var memory in new[] { false, true })
                foreach (var item in cases)
                {
                    var code = Prefix(width); if (opcode > 255) code.Add(0x0F); code.Add((byte)opcode);
                    Operand(code, 0, memory, false);
                    if (opcode != 0x0FAF) AddValue(code, item.Multiplier, opcode == 0x6B ? 8 : width);
                    var (cpu, bus) = Create(code);
                    var oldDestination = opcode == 0x0FAF ? item.Multiplier : 0xAABBCCDD;
                    cpu.SetRegister("EAX", oldDestination); cpu.SetRegister("EBX", item.Source); cpu.SetRegister("EDX", 0x12345678);
                    bus.Put(0x2000, item.Source, width);
                    cpu.Step();
                    cpu.GetRegister("EAX").Should().Be(Merge(oldDestination, item.Result, width));
                    cpu.GetRegister("EDX").Should().Be(0x12345678);
                    ((uint)cpu.GetRegister("EFLAGS") & 0x801).Should().Be(item.Overflow ? 0x801u : 0u);
                }
    }

    [Theory]
    [InlineData(16, 0x98, 0xAABB007Fu, 0xAABB007Fu, 0xCCCC1234u)]
    [InlineData(16, 0x98, 0xAABB0080u, 0xAABBFF80u, 0xCCCC1234u)]
    [InlineData(32, 0x98, 0xAABB7FFFu, 0x7FFFu, 0xCCCC1234u)]
    [InlineData(32, 0x98, 0xAABB8000u, 0xFFFF8000u, 0xCCCC1234u)]
    [InlineData(16, 0x99, 0xAABB7FFFu, 0xAABB7FFFu, 0xCCCC0000u)]
    [InlineData(16, 0x99, 0xAABB8000u, 0xAABB8000u, 0xCCCCFFFFu)]
    [InlineData(32, 0x99, 0x7FFFFFFFu, 0x7FFFFFFFu, 0u)]
    [InlineData(32, 0x99, 0x80000000u, 0x80000000u, 0xFFFFFFFFu)]
    public void AccumulatorSignExtension_ShouldSelectCbwCwdeCwdCdqAndPreserveFlags(int width, byte opcode, uint eax, uint expectedEax, uint expectedEdx)
    {
        var code = Prefix(width); code.Add(opcode);
        var (cpu, _) = Create(code);
        cpu.SetRegister("EAX", eax); cpu.SetRegister("EDX", 0xCCCC1234); cpu.SetRegister("EFLAGS", 0xCD7);
        cpu.Step(); cpu.GetRegister("EAX").Should().Be(expectedEax); cpu.GetRegister("EDX").Should().Be(expectedEdx);
        cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
    }

    [Theory]
    [InlineData(0xB2, "SS")] [InlineData(0xB4, "FS")] [InlineData(0xB5, "GS")]
    public void FarPointerLoads_ShouldReadComplete16And32BitPointerBeforeUpdatingRegisters(byte opcode, string segment)
    {
        foreach (var width in new[] { 16, 32 })
            foreach (var address32 in new[] { false, true })
                foreach (var selector in new ushort[] { 0, 0x1234 })
                {
                    var code = Prefix(width, address32); code.AddRange([0x0F, opcode]); Operand(code, 0, true, address32);
                    var (cpu, bus) = Create(code);
                    cpu.SetRegister("EAX", 0xAABBCCDD); cpu.SetRegister("EFLAGS", 0xCD7);
                    bus.Put(0x2000, 0x89ABCDEF, width); bus.Put((uint)(0x2000 + width / 8), selector, 16);
                    cpu.Step();
                    cpu.GetRegister("EAX").Should().Be(Merge(0xAABBCCDD, 0x89ABCDEF, width));
                    cpu.GetRegister(segment).Should().Be(selector);
                    var cache = segment == "SS" ? cpu.State.SsCache : segment == "FS" ? cpu.State.FsCache : cpu.State.GsCache;
                    cache.Base.Should().Be((uint)selector << 4);
                    cpu.GetRegister("EFLAGS").Should().Be(0xCD7);
                }
    }

    [Theory]
    [InlineData(0xB2, "SS")] [InlineData(0xB4, "FS")] [InlineData(0xB5, "GS")]
    public void FarPointerFault_ShouldPreserveBothDestinationsAndRestartAtFirstPrefix(byte opcode, string segment)
    {
        foreach (var width in new[] { 16, 32 })
        {
            var pointerOffset = (uint)(0x10000 - width / 8 - 1);
            var code = Prefix(width); code.AddRange([0x0F, opcode]); Operand(code, 0, true, false, pointerOffset);
            var (cpu, bus) = Create(code);
            cpu.SetRegister(segment, 0x1234); cpu.SetRegister("EAX", 0xAABBCCDD); cpu.SetRegister("EFLAGS", 0xCD7);
            bus.Put(pointerOffset, 0x89ABCDEF, width); bus.Put(pointerOffset + (uint)(width / 8), 0x4567, 16);
            cpu.Step();
            AssertFault(cpu, bus, 13, 0xCD7);
            cpu.GetRegister(segment).Should().Be(0x1234); cpu.GetRegister("EAX").Should().Be(0xAABBCCDD);
            ReturnFromFaultForTest(cpu, bus); // IRET execution is a later task; restore exactly the saved frame here.
            var repaired = Prefix(width); repaired.AddRange([0x0F, opcode]); Operand(repaired, 0, true, false);
            bus.Program(repaired);
            bus.Put(0x2000, 0xCAFEBABE, width); bus.Put((uint)(0x2000 + width / 8), 0x4567, 16);
            cpu.Step();
            cpu.GetRegister(segment).Should().Be(0x4567);
            cpu.GetRegister("EAX").Should().Be(Merge(0xAABBCCDD, 0xCAFEBABE, width));
        }
    }

    [Fact]
    public void LfsOverride_ShouldReadSelectorThroughOldFsCacheAndLssCanReplaceEsp()
    {
        var (cpu, bus) = Create([0x64, 0x66, 0x0F, 0xB4, 0x06, 0x00, 0x20]);
        cpu.SetRegister("FS", 0x1000); bus.Put(0x12000, 0x12345678, 32); bus.Put(0x12004, 0x2000, 16);
        cpu.Step(); cpu.GetRegister("EAX").Should().Be(0x12345678); cpu.GetRegister("FS").Should().Be(0x2000);
        var (stackCpu, stackBus) = Create([0x66, 0x0F, 0xB2, 0x26, 0x00, 0x20]);
        stackBus.Put(0x2000, 0x12348000, 32); stackBus.Put(0x2004, 0x3000, 16);
        stackCpu.Step(); stackCpu.GetRegister("ESP").Should().Be(0x12348000); stackCpu.GetRegister("SS").Should().Be(0x3000);
    }

    [Fact]
    public void MemoryFaults_ShouldPrecedeFlagAndRegisterChangesAndLoadSourceWidthOnly()
    {
        foreach (var opcode in new byte[] { 0xB7, 0xBF, 0xBC, 0xBD, 0xAF, 0xA4 })
        {
            var code = Prefix(32); code.AddRange([0x0F, opcode]); Operand(code, 0, true, false, 0xFFFF);
            if (opcode == 0xA4) code.Add(1);
            var (cpu, bus) = Create(code);
            cpu.SetRegister("EAX", 0x12345678); cpu.SetRegister("EFLAGS", 0xCD7);
            cpu.Step(); AssertFault(cpu, bus, 13, 0xCD7);
            cpu.GetRegister("EAX").Should().Be(0x12345678);
        }
        var (byteCpu, byteBus) = Create([0x66, 0x0F, 0xBE, 0x06, 0xFF, 0xFF]);
        byteBus.Put(0xFFFF, 0x80, 8); byteCpu.Step(); byteCpu.GetRegister("EAX").Should().Be(0xFFFFFF80);
        var (stackCpu, stackBus) = Create([0x66, 0x0F, 0xBC, 0x46, 0xFF]);
        stackCpu.SetRegister("BP", 0); stackCpu.Step(); AssertFault(stackCpu, stackBus, 12, 2);
    }

    [Fact]
    public void InvalidPointerRegisterAndReservedBitGroup_ShouldRaiseRealModeUd()
    {
        foreach (var code in new byte[][] { [0x0F, 0xB2, 0xC3], [0x0F, 0xB4, 0xC3], [0x0F, 0xB5, 0xC3], [0x0F, 0xBA, 0xC3, 0] })
        {
            var (cpu, bus) = Create(code); cpu.SetRegister("EAX", 0x12345678);
            cpu.Step(); AssertFault(cpu, bus, 6, 2); cpu.GetRegister("EAX").Should().Be(0x12345678);
        }
    }

    [Fact]
    public void NormalExtendedExecution_ShouldAllocateNoManagedObjectsAndKeep486Unavailable()
    {
        byte[] program = [0x66, 0x0F, 0xBE, 0xC3, 0x0F, 0x94, 0xC2, 0x66, 0x0F, 0xBC, 0xCB,
            0x66, 0x0F, 0xAF, 0xC3, 0x66, 0x0F, 0xA4, 0xC3, 1, 0x66, 0x0F, 0xA3, 0xC3,
            0x66, 0x98, 0x66, 0x99, 0x66, 0x0F, 0xB4, 0x06, 0, 0x20];
        var (cpu, bus) = Create(program); bus.Put(0x2000, 0x1234, 32); bus.Put(0x2004, 0x1000, 16);
        var warmupFaulted = false;
        for (var i = 0; i < 100; i++) { cpu.State.EIP = 0x100; cpu.State.EBX = 0x12345678; for (var j = 0; j < 9; j++) { cpu.Step(); warmupFaulted |= cpu.LastFaultVector is not null; } }
        warmupFaulted.Should().BeFalse();
        var allocated = long.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) { cpu.State.EIP = 0x100; cpu.State.EBX = 0x12345678; for (var j = 0; j < 9; j++) cpu.Step(); }
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        allocated.Should().Be(0);
        foreach (var opcode in new byte[] { 0xA2, 0xB1, 0xC1, 0xC8 })
        {
            var (unsupported, udBus) = Create([0x0F, opcode, 0xC3]);
            unsupported.Step(); AssertFault(unsupported, udBus, 6, 2);
        }
    }

    private static uint Mask(int width) => width == 32 ? uint.MaxValue : (1u << width) - 1;
    private static uint Merge(uint original, uint value, int width) => (original & ~Mask(width)) | (value & Mask(width));
    private static List<byte> Prefix(int width, bool address32 = false)
    {
        var code = new List<byte>(); if (width == 32) code.Add(0x66); if (address32) code.Add(0x67); return code;
    }
    private static void AddValue(List<byte> code, uint value, int width)
    {
        for (var i = 0; i < width / 8; i++) code.Add((byte)(value >> (8 * i)));
    }
    private static void Operand(List<byte> code, int reg, bool memory, bool address32, uint offset = 0x2000)
    {
        if (!memory) { code.Add((byte)(0xC3 | (reg << 3))); return; }
        code.Add((byte)((reg << 3) | (address32 ? 5 : 6))); AddValue(code, offset, address32 ? 32 : 16);
    }
    private static (Cpu80386 Cpu, TestBus Bus) Create(IEnumerable<byte> program)
    {
        var bus = new TestBus(); var cpu = new Cpu80386(bus, Mock.Of<IPortBus>());
        cpu.SetRegister("CS", 0); cpu.SetRegister("EIP", 0x100); cpu.SetRegister("SP", 0x8000); bus.Program(program);
        foreach (var vector in new[] { 6, 12, 13 }) { bus.Put((uint)vector * 4, (uint)(0x400 + vector * 16), 16); bus.Put((uint)vector * 4 + 2, 0x2000, 16); }
        return (cpu, bus);
    }
    private static void AssertFault(Cpu80386 cpu, TestBus bus, int vector, ushort flags)
    {
        cpu.GetRegister("CS").Should().Be(0x2000); cpu.GetRegister("EIP").Should().Be(0x400 + vector * 16);
        cpu.GetRegister("SP").Should().Be(0x7FFA);
        var address = cpu.State.SsCache.Base + 0x7FFA;
        bus.Value(address, 16).Should().Be(0x100); bus.Value(address + 2, 16).Should().Be(0); bus.Value(address + 4, 16).Should().Be(flags);
    }
    private static void ReturnFromFaultForTest(Cpu80386 cpu, TestBus bus)
    {
        var address = cpu.State.SsCache.Base + cpu.State.SP;
        cpu.SetRegister("CS", bus.Value(address + 2, 16)); cpu.SetRegister("EIP", bus.Value(address, 16));
        cpu.SetRegister("FLAGS", bus.Value(address + 4, 16)); cpu.SetRegister("SP", cpu.State.SP + 6);
    }
    private sealed class TestBus : IBus
    {
        private readonly Dictionary<uint, byte> _memory = [];
        public byte Read(uint address) => _memory.GetValueOrDefault(address);
        public void Write(uint address, byte value) => _memory[address] = value;
        public void Program(IEnumerable<byte> bytes) { uint address = 0x100; foreach (var value in bytes) Write(address++, value); }
        public void Put(uint address, uint value, int width) { for (var i = 0; i < width / 8; i++) Write(address + (uint)i, (byte)(value >> (8 * i))); }
        public uint Value(uint address, int width) { uint value = 0; for (var i = 0; i < width / 8; i++) value |= (uint)Read(address + (uint)i) << (8 * i); return value; }
    }
}
