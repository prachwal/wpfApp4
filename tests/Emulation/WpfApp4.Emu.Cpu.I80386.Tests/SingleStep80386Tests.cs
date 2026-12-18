using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80386;

namespace WpfApp4.Emu.Cpu.I80386.Tests;

[Trait("Category", "Conformance")]
public sealed class SingleStep80386Tests
{
    [Fact]
    public void Runner_ShouldPassKnownFixture_AndDetectCorruptedExpectedResult()
    {
        var initial = new Moo386State();
        initial.Registers[24] = 0;
        initial.Registers[29] = 0;
        initial.Registers[23] = 0x1000;
        initial.Registers[30] = 0;
        initial.Registers[31] = 2;
        var final = new Moo386State();
        final.Registers[16] = 0x1234;
        final.Registers[30] = 7;
        var vector = new Moo386Vector(0, "MOV EAX,1234h", [0x66, 0xB8, 0x34, 0x12, 0, 0, 0xF4], initial, final, new Dictionary<int, uint>());
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());

        RunVector(vector, cpu, bus).Should().BeEmpty();

        final.Registers[16] = 0x1235;
        RunVector(vector, cpu, bus).Should().ContainSingle(mismatch => mismatch.Contains("EAX expected=00001235 actual=00001234"));

        initial.Registers[18] = 3;
        initial.Registers[20] = 0x200;
        initial.Registers[21] = 0x300;
        initial.Memory[0x200] = 0x11;
        initial.Memory[0x201] = 0x22;
        initial.Memory[0x202] = 0x33;
        final.Registers.Clear();
        final.Registers[18] = 0;
        final.Registers[20] = 0x203;
        final.Registers[21] = 0x303;
        final.Memory[0x300] = 0x11;
        final.Memory[0x301] = 0x22;
        final.Memory[0x302] = 0x33;
        vector = new Moo386Vector(0, "REP MOVSB", [0xF3, 0xA4], initial, final, new Dictionary<int, uint>());
        RunVector(vector, cpu, bus).Should().BeEmpty();
    }

    [Fact]
    public void InAddressConfigurationPorts_ShouldReturn386ExResetValues()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0xE4); bus.Write(0x201, 0x22);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0x7F);
        cpu.SetRegister("EIP", 0x202);
        bus.Write(0x202, 0x66); bus.Write(0x203, 0xE5); bus.Write(0x204, 0x21);

        cpu.Step();

        cpu.GetRegister("EAX").Should().Be(0xFF427FFF);
    }

    [Fact]
    public void BoundWordOperands_ShouldWrapAtRealModeOffsetBoundary()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0xCE31);
        cpu.SetRegister("BX", 0xFFFF);
        cpu.SetRegister("DI", 0xFFFF);
        cpu.SetRegister("BP", 0xC2B9);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x62); bus.Write(0x201, 0x29);
        bus.Write(0xDE30E, 0xE3); bus.Write(0xDE30F, 0xB0);
        bus.Write(0xCE310, 0xA7); bus.Write(0xCE311, 0x03);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("EIP").Should().Be(0x202);
    }

    [Fact]
    public void FarCallPointerAtSegmentLimit_ShouldWrapSelectorRead()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0x1000);
        cpu.SetRegister("SS", 0x2000);
        cpu.SetRegister("BX", 0xFFFE);
        cpu.SetRegister("DI", 0);
        cpu.SetRegister("ESP", 0x100);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0xFF); bus.Write(0x201, 0x19);
        bus.Write(0x1FFFE, 0x34); bus.Write(0x1FFFF, 0x12);
        bus.Write(0x10000, 0x78); bus.Write(0x10001, 0x56);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("CS").Should().Be(0x5678);
        cpu.GetRegister("IP").Should().Be(0x1234);
        cpu.GetRegister("SP").Should().Be(0xFC);
    }

    [Fact]
    public void Rotate_ShouldSetCarryAfterFullDataRotation()
    {
        var initial = new Moo386State();
        initial.Registers[24] = 0;
        initial.Registers[29] = 0;
        initial.Registers[16] = 1;
        initial.Registers[18] = 8;
        initial.Registers[30] = 0;
        initial.Registers[31] = 2;
        var final = new Moo386State();
        final.Registers[16] = 1;
        final.Registers[31] = 3;
        var vector = new Moo386Vector(0, "ROL AL,CL (full data rotation)", [0xD2, 0xC0], initial, final, new Dictionary<int, uint>());
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());

        RunVector(vector, cpu, bus).Should().BeEmpty();
    }

    [Fact]
    public void MoveSegmentToRegister32_ShouldZeroExtendSelector()
    {
        var initial = new Moo386State();
        initial.Registers[24] = 0;
        initial.Registers[29] = 0;
        initial.Registers[16] = 0xB93D0FB1;
        initial.Registers[27] = 0x65;
        initial.Registers[30] = 0;
        initial.Registers[31] = 2;
        var final = new Moo386State();
        final.Registers[16] = 0x00000065;
        final.Registers[31] = 2;
        var vector = new Moo386Vector(0, "MOV EAX,FS", [0x66, 0x8C, 0xE0], initial, final, new Dictionary<int, uint>());
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());

        RunVector(vector, cpu, bus).Should().BeEmpty();
    }

    [Fact]
    public void DoubleShift_ShouldIgnoreUndefinedDestinationAndFlags_WhenCountEqualsWidth()
    {
        var initial = new Moo386State();
        initial.Registers[24] = 0;
        initial.Registers[29] = 0;
        initial.Registers[16] = 0xABCD0001;
        initial.Registers[19] = 0x1234;
        initial.Registers[30] = 0;
        initial.Registers[31] = 2;
        var final = new Moo386State();
        final.Registers[16] = 0xABCDFFFF;
        final.Registers[30] = 5;
        final.Registers[31] = 0x8D7;
        var vector = new Moo386Vector(0, "SHLD AX,DX,16 (undefined result)", [0x0F, 0xA4, 0xD0, 16], initial, final, new Dictionary<int, uint>());
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());

        RunVector(vector, cpu, bus).Should().BeEmpty();
    }

    [Fact]
    public void UndefinedSibRows_ShouldBeClassifiedSeparately()
    {
        var undefined = new Moo386Vector(0, "rol word [ds:ebx],cl", [0x67, 0xD3, 0x0C, 0x63], new(), new(), new Dictionary<int, uint>());
        var defined = new Moo386Vector(0, "rol word [ds:ebx],cl", [0x67, 0xD3, 0x0C, 0x23], new(), new(), new Dictionary<int, uint>());

        HasUndefinedSib(undefined).Should().BeTrue();
        HasUndefinedSib(defined).Should().BeFalse();
    }

    [Fact]
    public void TestDwordRegisterImmediateExtensionOne_ShouldRetireWithoutFault()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        byte[] instruction = [0x66, 0xF7, 0xCA, 0xC9, 0xBA, 0xB4, 0xE8];
        for (var index = 0; index < instruction.Length; index++) bus.Write((uint)index, instruction[index]);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("EIP", 0);
        cpu.SetRegister("EDX", 0x12345678);
        cpu.SetRegister("EFLAGS", 2);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("EIP").Should().Be(instruction.Length);
    }

    [Fact]
    public void ShiftGroupExtensionSix_ShouldAliasSal()
    {
        var initial = new Moo386State();
        initial.Registers[24] = 0;
        initial.Registers[29] = 0;
        initial.Registers[16] = 0x12340001;
        initial.Registers[30] = 0;
        initial.Registers[31] = 2;
        var final = new Moo386State();
        final.Registers[16] = 0x12340002;
        var vector = new Moo386Vector(0, "sal ax,1 (/6 alias)", [0xD1, 0xF0], initial, final, new Dictionary<int, uint>());
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());

        RunVector(vector, cpu, bus).Should().BeEmpty();
    }

    [Fact]
    public void Enter32Bit_ShouldUseRealModeStackOffsetForFrameReads()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        byte[] instruction = [0x66, 0xC8, 0x86, 0x7A, 0x0B];
        for (var index = 0; index < instruction.Length; index++) bus.Write((uint)index, instruction[index]);
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0x1000);
        cpu.SetRegister("EBP", 0x8000B04A);
        cpu.SetRegister("ESP", 0x0000B04C);
        cpu.SetRegister("EIP", 0);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("EIP").Should().Be(instruction.Length);
        cpu.GetRegister("EBP").Should().Be(0x0000B048);
    }

    [Fact]
    public void Popad32_ShouldPreserve386ExHighWordFromDiscardedEspSlot()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x00009618);
        cpu.SetRegister("EIP", 0);
        bus.Write(0, 0x66); bus.Write(1, 0x61);
        bus.Write(0x9624, 0x8B); bus.Write(0x9625, 0x15); bus.Write(0x9626, 0xFF); bus.Write(0x9627, 0xC4);

        cpu.Step();

        cpu.GetRegister("ESP").Should().Be(0xC4FF9638);
    }

    [Fact]
    public void PopGs32_ShouldReadWordAndAdvanceFourBytesAtBoundary()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x0000FFFE);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x66); bus.Write(0x201, 0x0F); bus.Write(0x202, 0xA9);
        bus.Write(0xFFFE, 0x34); bus.Write(0xFFFF, 0x12); bus.Write(0, 0x78); bus.Write(1, 0x56);

        cpu.Step();

        cpu.GetRegister("GS").Should().Be(0x1234);
        cpu.GetRegister("ESP").Should().Be(0x00000002);
    }

    [Fact]
    public void PopDwordToEspBasedMemory_ShouldUsePostIncrementEsp()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x100);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x67); bus.Write(0x201, 0x66); bus.Write(0x202, 0x8F);
        bus.Write(0x203, 0x04); bus.Write(0x204, 0x24);
        bus.Write(0x100, 0x78); bus.Write(0x101, 0x56); bus.Write(0x102, 0x34); bus.Write(0x103, 0x12);

        cpu.Step();

        cpu.GetRegister("ESP").Should().Be(0x104);
        bus.Read(0x104).Should().Be(0x78);
        bus.Read(0x105).Should().Be(0x56);
        bus.Read(0x106).Should().Be(0x34);
        bus.Read(0x107).Should().Be(0x12);
    }

    [Fact]
    public void PopRm_ShouldReadStackBeforeCheckingMemoryDestination()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EDX", 0x101);
        cpu.SetRegister("ESP", 0xFFFE);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x66); bus.Write(0x201, 0x67); bus.Write(0x202, 0x8F);
        bus.Write(0x203, 0x82); bus.Write(0x204, 0x1E); bus.Write(0x205, 0xAB);
        bus.Write(0x206, 0xFF); bus.Write(0x207, 0xFF);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(12);
        cpu.GetRegister("ESP").Should().Be(0xFFF8);
    }

    [Fact]
    public void Pushad_ShouldPreserveEarlierStoresWhenLaterStoreCrossesSegmentLimit()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0x5B49);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("ESP", 0x0E);
        cpu.SetRegister("EAX", 0xED384248);
        cpu.SetRegister("EBX", 0x78BC9C3D);
        cpu.SetRegister("ECX", 0x656BD928);
        cpu.SetRegister("EDX", 0x07FFFFFF);
        cpu.SetRegister("ESI", 0x70B26E4C);
        cpu.SetRegister("EDI", 0x6CF1664C);
        cpu.SetRegister("EBP", 0x09FB5D06);
        bus.Write(0x200, 0x66); bus.Write(0x201, 0x60);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(12);
        cpu.GetRegister("ESP").Should().Be(8);
        bus.Read(0x6B47E).Should().Be(0x4C);
        bus.Read(0x6B47F).Should().Be(0x66);
        bus.Read(0x6B480).Should().Be(0xF1);
        bus.Read(0x6B481).Should().Be(0x6C);
        bus.Read(0x6B482).Should().Be(0x4C);
        bus.Read(0x6B486).Should().Be(0x06);
        bus.Read(0x6B48A).Should().Be(0x0E);
    }

    [Fact]
    public void RepMovsb_ShouldContinueLatchedInstructionAfterOverwritingItsOpcode()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("ES", 0);
        cpu.SetRegister("EIP", 0x100);
        cpu.SetRegister("ESI", 0x200);
        cpu.SetRegister("EDI", 0x100);
        cpu.SetRegister("ECX", 2);
        bus.Write(0x100, 0xF3); bus.Write(0x101, 0xA4);
        bus.Write(0x200, 0xAA); bus.Write(0x201, 0xBB);

        cpu.Step().Halted.Should().BeFalse();
        cpu.IsInstructionSliceContinuation.Should().BeTrue();
        bus.Read(0x100).Should().Be(0xAA);
        var restored = new Cpu80386(bus, new TestPorts());
        restored.Restore(cpu.Capture());

        restored.Step();

        restored.IsInstructionSliceContinuation.Should().BeFalse();
        restored.GetRegister("EIP").Should().Be(0x102);
        restored.GetRegister("ECX").Should().Be(0);
        restored.GetRegister("ESI").Should().Be(0x202);
        restored.GetRegister("EDI").Should().Be(0x102);
        bus.Read(0x100).Should().Be(0xAA);
        bus.Read(0x101).Should().Be(0xBB);
    }

    [Fact]
    public void LesPointerWith16BitAddress_ShouldWrapAtSegmentLimit()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("DS", 0);
        cpu.SetRegister("EIP", 0x200);
        cpu.SetRegister("EBX", 0xFFFF);
        cpu.SetRegister("EDI", 0xFFFF);
        cpu.SetRegister("EBP", 0x5405C2B9);
        bus.Write(0x200, 0xC4); bus.Write(0x201, 0x29);
        bus.Write(0xFFFE, 0xFF); bus.Write(0xFFFF, 0xFF);
        bus.Write(0, 0xFF); bus.Write(1, 0xFF);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("EBP").Should().Be(0x5405FFFF);
        cpu.GetRegister("ES").Should().Be(0xFFFF);
        cpu.GetRegister("EIP").Should().Be(0x202);
    }

    [Fact]
    public void LssWordPointerAtSegmentLimit_ShouldWrapSelectorRead()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0x1000);
        cpu.SetRegister("BX", 0xFFFE);
        cpu.SetRegister("DI", 0);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x36); bus.Write(0x201, 0x0F); bus.Write(0x202, 0xB2); bus.Write(0x203, 0x1F);
        bus.Write(0x1FFFE, 0x34); bus.Write(0x1FFFF, 0x12);
        bus.Write(0x10000, 0x78); bus.Write(0x10001, 0x56);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("BX").Should().Be(0x1234);
        cpu.GetRegister("SS").Should().Be(0x5678);
        cpu.GetRegister("EIP").Should().Be(0x204);
    }

    [Fact]
    public void LfsDwordPointerAtSegmentLimit_ShouldWrapSelectorRead()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0x1000);
        cpu.SetRegister("ESI", 0xAAAA0000);
        cpu.SetRegister("SI", 0xFFFC);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x66); bus.Write(0x201, 0x36); bus.Write(0x202, 0x0F); bus.Write(0x203, 0xB4); bus.Write(0x204, 0x34);
        bus.Write(0x1FFFC, 0x78); bus.Write(0x1FFFD, 0x56); bus.Write(0x1FFFE, 0x34); bus.Write(0x1FFFF, 0x12);
        bus.Write(0x10000, 0xBC); bus.Write(0x10001, 0x9A);

        cpu.Step();

        cpu.LastFaultVector.Should().BeNull();
        cpu.GetRegister("ESI").Should().Be(0x12345678);
        cpu.GetRegister("FS").Should().Be(0x9ABC);
        cpu.GetRegister("EIP").Should().Be(0x205);
    }

    [Fact]
    public void RetdInvalidTarget_ShouldFaultBeforeAdvancingStack()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("SS", 0);
        cpu.SetRegister("ESP", 0x100);
        cpu.SetRegister("EIP", 0x200);
        bus.Write(0x200, 0x66); bus.Write(0x201, 0xC3);
        bus.Write(0x100, 0); bus.Write(0x101, 0); bus.Write(0x102, 1); bus.Write(0x103, 0);

        cpu.Step();

        cpu.LastFaultVector.Should().Be(13);
        cpu.GetRegister("ESP").Should().Be(0xFA);
    }

    [Fact]
    public void Das_ShouldKeepBorrowFromLowDigitCorrectionInCarry()
    {
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts());
        cpu.SetRegister("CS", 0);
        cpu.SetRegister("EIP", 0);
        cpu.SetRegister("AL", 1);
        cpu.SetRegister("EFLAGS", 0x12);
        bus.Write(0, 0x2F);

        cpu.Step();

        cpu.GetRegister("AL").Should().Be(0xFB);
        (cpu.GetRegister("EFLAGS") & 0x11).Should().Be(0x11);
    }

    [SingleStep80386Fact]
    public void SingleStepTests_ShouldMatchFinalRegistersAndMemory_ForEveryOpcode() => RunCorpus(Cpu80386Model.I80386DX);

    [SingleStep80386Fact]
    public void Shared386Instructions_ShouldMatchHardwareVectorsOn486() => RunCorpus(Cpu80386Model.I80486DX);

    private static void RunCorpus(Cpu80386Model model)
    {
        var root = Sst386Vectors.Locate()!;
        var revocationPath = Sst386Vectors.LocateList("80386-revocation_list.txt")
            ?? throw new FileNotFoundException("Brak przypiętej listy odwołań SingleStepTests/80386.");
        var revokedHashes = File.ReadLines(revocationPath)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errataPath = Sst386Vectors.LocateList("80386-errata-exclusions.txt")
            ?? throw new FileNotFoundException("Brak jawnej listy wektorów wyłączonych z powodu erratum 386EX.");
        var errataExclusions = File.ReadLines(errataPath)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var full = Environment.GetEnvironmentVariable("EMU_FULL_CONFORMANCE") == "1";
        var random = new Random(0x386);
        var bus = new TestBus();
        var cpu = new Cpu80386(bus, new TestPorts(), model);
        var coverage = new SortedDictionary<string, (int Passed, int Failed, int SkipUndefinedSib, int SkipErrata, int SkipRevoked)>(StringComparer.Ordinal);
        var eflagsMasks = new SortedDictionary<string, SortedSet<uint>>(StringComparer.Ordinal);
        var failures = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var vectorCount = 0;
        var skippedFiles = 0;
        var undefinedSibSkipped = 0;
        var revokedSkipped = 0;
        var errataSkipped = 0;

        foreach (var path in Directory.EnumerateFiles(root, "*.MOO.gz", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var opcode = Path.GetFileName(path).Split('.')[0];
            if (opcode is "D8" or "D9" or "DA" or "DB" or "DC" or "DD" or "DE" or "DF")
            {
                skippedFiles++;
                continue;
            }
            var vectors = Moo386Reader.ReadSamples(path, full ? int.MaxValue : 5, random, revokedHashes, out var fileRevoked);
            revokedSkipped += fileRevoked;
            vectorCount += fileRevoked;
            var counts = coverage.GetValueOrDefault(opcode);
            counts.SkipRevoked += fileRevoked;
            if (vectors.Count == 0)
            {
                coverage[opcode] = counts;
                continue;
            }
            foreach (var vector in vectors)
            {
                vectorCount++;
                if (errataExclusions.Contains($"{Path.GetFileName(path)}#{vector.Index}"))
                {
                    errataSkipped++;
                    counts.SkipErrata++;
                    continue;
                }
                if (HasUndefinedSib(vector))
                {
                    undefinedSibSkipped++;
                    counts.SkipUndefinedSib++;
                    continue;
                }
                if (!eflagsMasks.TryGetValue(opcode, out var masks))
                    eflagsMasks[opcode] = masks = [];
                foreach (var register in new[] { 13, 31 })
                    if (vector.Final.Registers.ContainsKey(register)) masks.Add(GetRegisterMask(vector, register));
                try
                {
                    var mismatches = RunVector(vector, cpu, bus);
                    if (mismatches.Count == 0) counts.Passed++;
                    else
                    {
                        counts.Failed++;
                        failures.TryAdd(opcode, $"{opcode} {vector.Name} (#{vector.Index}): {string.Join(", ", mismatches)}");
                    }
                }
                catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
                {
                    counts.Failed++;
                    failures.TryAdd(opcode, $"{opcode} {vector.Name} (#{vector.Index}): {exception.GetType().Name}: {exception.Message}");
                }
            }
            coverage[opcode] = counts;
        }

        vectorCount.Should().BeGreaterThan(0, $"No 80386 vectors were read from {root}; corpus absence must not pass");
        if (full) revokedSkipped.Should().Be(revokedHashes.Count, "the full corpus must account for every pinned upstream revocation hash");
        if (full) errataSkipped.Should().Be(errataExclusions.Count, "the full corpus must account for every documented 386EX erratum exclusion");
        var reportLines = new List<string> { "mode,opcode_encoding,pass,fail,checked,pass_percent,eflags_compare_masks_hex,skip_undefined_sib,skip_386ex_idiv_erratum,skip_upstream_revoked" };
        foreach (var pair in coverage)
        {
            var checkedCount = pair.Value.Passed + pair.Value.Failed;
            var rate = checkedCount == 0 ? "" : (100.0 * pair.Value.Passed / checkedCount).ToString("F4", CultureInfo.InvariantCulture);
            var masks = eflagsMasks.TryGetValue(pair.Key, out var observedMasks)
                ? string.Join(';', observedMasks.Select(mask => mask.ToString("X8", CultureInfo.InvariantCulture)))
                : string.Empty;
            reportLines.Add($"real mode (386EX),{pair.Key},{pair.Value.Passed},{pair.Value.Failed},{checkedCount},{rate},{masks},{pair.Value.SkipUndefinedSib},{pair.Value.SkipErrata},{pair.Value.SkipRevoked}");
        }
        var report = string.Join(Environment.NewLine, reportLines.Skip(1));
        var reportPath = Environment.GetEnvironmentVariable("EMU_80386_COVERAGE_CSV");
        if (full && model == Cpu80386Model.I80386DX && !string.IsNullOrWhiteSpace(reportPath))
            File.WriteAllLines(reportPath, reportLines, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.WriteLine($"SingleStepTests/80386 v1.0.0, {model}, real mode, {(full ? "full corpus" : "up to 5 samples per file")}; seed=0x386; vectors={vectorCount}; CHECKED={coverage.Values.Sum(value => value.Passed + value.Failed)}; PASS={coverage.Values.Sum(value => value.Passed)}; FAIL={coverage.Values.Sum(value => value.Failed)}; SKIP undefined SIB={undefinedSibSkipped}; SKIP 386EX IDIV errata={errataSkipped}; SKIP revoked={revokedSkipped}; SKIP files={skippedFiles} (FPU opcodes D8-DF).\n{report}");
        var failedOpcodes = string.Join(", ", coverage.Where(pair => pair.Value.Failed > 0)
            .OrderByDescending(pair => pair.Value.Failed)
            .Take(60)
            .Select(pair => $"{pair.Key} {pair.Value.Failed}/{pair.Value.Passed + pair.Value.Failed}"));
        var representativeFailures = coverage.Where(pair => pair.Value.Failed > 0)
            .OrderByDescending(pair => pair.Value.Failed)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(60)
            .Select(pair => failures[pair.Key]);
        failures.Should().BeEmpty($"{(full ? "FULL" : "SAMPLE")} real-mode run: {vectorCount} vectors; PASS={coverage.Values.Sum(value => value.Passed)}; FAIL={coverage.Values.Sum(value => value.Failed)}; SKIP undefined SIB={undefinedSibSkipped}; SKIP 386EX IDIV errata={errataSkipped}; SKIP revoked={revokedSkipped}. Most failing opcodes: {failedOpcodes}. Representative failures:{Environment.NewLine}{string.Join(Environment.NewLine, representativeFailures)}");
    }

    internal static List<string> RunVector(Moo386Vector vector, Cpu80386 cpu, TestBus bus)
    {
        bus.Clear();
        foreach (var pair in vector.Initial.Memory) bus.Write(pair.Key, pair.Value);
        cpu.Reset();
        foreach (var pair in vector.Initial.Registers.Where(pair => pair.Key < 14))
            cpu.SetRegister(RegisterName(pair.Key), pair.Value);
        foreach (var pair in vector.Initial.Registers.Where(pair => pair.Key >= 14))
            // The 386EX corpus has no alignment-check flag. Keep it disabled when
            // replaying shared instructions on the 486 model.
            cpu.SetRegister(RegisterName(pair.Key), cpu.Model != Cpu80386Model.I80386DX && pair.Key == 31
                ? pair.Value & ~0x40000u : pair.Value);

        var codeAddress = (unchecked((uint)cpu.GetRegister("CS") << 4) + unchecked((uint)cpu.GetRegister("EIP"))) & 0xFFFFFF;
        for (var index = 0; index < vector.Bytes.Length; index++) bus.Write(codeAddress + (uint)index, vector.Bytes[index]);
        cpu.Step();
        var faultVector = cpu.LastFaultVector;
        var faultMessage = cpu.LastFaultMessage;
        for (var step = 0; step < 1_000_000 && cpu.IsInstructionSliceContinuation; step++)
        {
            cpu.Step();
            faultVector ??= cpu.LastFaultVector;
            faultMessage ??= cpu.LastFaultMessage;
        }
        if (cpu.IsInstructionSliceContinuation) throw new TimeoutException("REP nie zakończył się w limicie miliona wycinków CPU.");
        if (!cpu.Halted)
        {
            var nextAddress = (unchecked((uint)cpu.GetRegister("CS") << 4) + unchecked((uint)cpu.GetRegister("EIP"))) & 0xFFFFFF;
            if (nextAddress == codeAddress)
            {
                cpu.Step();
                faultVector ??= cpu.LastFaultVector;
                faultMessage ??= cpu.LastFaultMessage;
                nextAddress = (unchecked((uint)cpu.GetRegister("CS") << 4) + unchecked((uint)cpu.GetRegister("EIP"))) & 0xFFFFFF;
            }
            var overwrittenByte = bus.Read(nextAddress);
            bus.Write(nextAddress, 0xF4);
            cpu.Step();
            bus.Write(nextAddress, overwrittenByte);
            faultVector ??= cpu.LastFaultVector;
            faultMessage ??= cpu.LastFaultMessage;
        }
        if (faultVector == vector.ExceptionNumber && !cpu.Halted)
            cpu.Step();

        var mismatches = new List<string>();
        var undefinedDoubleShift = GetUndefinedDoubleShift(vector);
        foreach (var pair in vector.Final.Registers)
        {
            var mask = GetRegisterMask(vector, pair.Key);
            if (undefinedDoubleShift is { IsRegister: true } shiftTarget)
            {
                var legacyIndex = shiftTarget.RegisterCode switch { 0 => 0, 1 => 2, 2 => 3, 3 => 1, 4 => 8, 5 => 9, 6 => 10, _ => 11 };
                var fullIndex = shiftTarget.RegisterCode switch { 0 => 16, 1 => 18, 2 => 19, 3 => 17, 4 => 23, 5 => 22, 6 => 20, _ => 21 };
                if (pair.Key == legacyIndex) mask = 0;
                if (pair.Key == fullIndex) mask &= shiftTarget.Width == 16 ? 0xFFFF0000u : 0u;
            }
            var actual = unchecked((uint)cpu.GetRegister(RegisterName(pair.Key)));
            if ((actual & mask) != (pair.Value & mask))
                mismatches.Add($"{RegisterName(pair.Key)} expected={pair.Value & mask:X8} actual={actual & mask:X8} mask={mask:X8}" +
                    (pair.Key == 23 ? $" initial={vector.Initial.Registers.GetValueOrDefault(23):X8}" : string.Empty) +
                    (pair.Key == 30 ? $" expectedException={vector.ExceptionNumber?.ToString(CultureInfo.InvariantCulture) ?? "none"} actualException={faultVector?.ToString(CultureInfo.InvariantCulture) ?? "none"} halted={cpu.Halted}" : string.Empty));
        }
        var stackedFlagsMask = vector.ExceptionFlagsAddress.HasValue
            ? vector.GlobalMasks.GetValueOrDefault(13, uint.MaxValue) & vector.Final.Masks.GetValueOrDefault(13, uint.MaxValue) &
              vector.GlobalMasks.GetValueOrDefault(31, uint.MaxValue) & vector.Final.Masks.GetValueOrDefault(31, uint.MaxValue) &
              GetDefinedEflagsMask(vector) & 0xFFFFu
            : uint.MaxValue;
        foreach (var pair in vector.Final.Memory)
        {
            if (undefinedDoubleShift is { IsRegister: false }) continue;
            var actual = bus.Read(pair.Key);
            var mask = pair.Key == vector.ExceptionFlagsAddress ? (byte)stackedFlagsMask
                : vector.ExceptionFlagsAddress is { } flagsAddress && pair.Key == unchecked(flagsAddress + 1) ? (byte)(stackedFlagsMask >> 8)
                : byte.MaxValue;
            if ((actual & mask) != (pair.Value & mask)) mismatches.Add($"RAM[{pair.Key:X8}] expected={pair.Value & mask:X2} actual={actual & mask:X2} mask={mask:X2}");
        }
        if (faultVector.HasValue && mismatches.Count > 0) mismatches[0] += $" (Exception #{faultVector.Value}: {faultMessage})";
        return mismatches;
    }

    private static uint GetRegisterMask(Moo386Vector vector, int register)
    {
        var mask = vector.GlobalMasks.GetValueOrDefault(register, uint.MaxValue) &
            vector.Final.Masks.GetValueOrDefault(register, uint.MaxValue);
        if (register is 13 or 31)
            mask &= (register == 13 ? 0x00007FD5u : 0x00037FD5u) & GetDefinedEflagsMask(vector);
        return mask;
    }

    private static UndefinedDoubleShiftTarget? GetUndefinedDoubleShift(Moo386Vector vector)
    {
        var index = 0;
        var operand32 = false;
        var address32 = false;
        while (index < vector.Bytes.Length && vector.Bytes[index] is 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65 or 0x66 or 0x67 or 0xF0 or 0xF2 or 0xF3)
        {
            if (vector.Bytes[index] == 0x66) operand32 = true;
            if (vector.Bytes[index] == 0x67) address32 = true;
            index++;
        }
        if (index + 2 >= vector.Bytes.Length || vector.Bytes[index++] != 0x0F) return null;
        var opcode = vector.Bytes[index++];
        if (opcode is not (0xA4 or 0xA5 or 0xAC or 0xAD)) return null;
        var modRm = vector.Bytes[index];
        var countIndex = SkipModRm(vector.Bytes, index, address32);
        var count = opcode is 0xA4 or 0xAC
            ? vector.Bytes[countIndex]
            : (int)(vector.Initial.Registers.GetValueOrDefault(18) & 0xFF);
        count &= 31;
        var width = operand32 ? 32 : 16;
        if (count < width) return null;
        return new((modRm >> 6) == 3, modRm & 7, width);
    }

    internal static bool HasUndefinedSib(Moo386Vector vector)
    {
        if (!vector.Name.Contains('[')) return false;
        var index = 0;
        var address32 = false;
        while (index < vector.Bytes.Length && vector.Bytes[index] is 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65 or 0x66 or 0x67 or 0xF0 or 0xF2 or 0xF3)
        {
            if (vector.Bytes[index] == 0x67) address32 = true;
            index++;
        }
        if (!address32 || index >= vector.Bytes.Length) return false;
        index += vector.Bytes[index] == 0x0F ? 2 : 1;
        if (index + 1 >= vector.Bytes.Length) return false;
        var modRm = vector.Bytes[index];
        if ((modRm >> 6) == 3 || (modRm & 7) != 4) return false;
        var sib = vector.Bytes[index + 1];
        return ((sib >> 3) & 7) == 4 && (sib >> 6) != 0;
    }

    private static string RegisterName(int index) => index switch
    {
        0 => "AX", 1 => "BX", 2 => "CX", 3 => "DX", 4 => "CS", 5 => "SS", 6 => "DS", 7 => "ES",
        8 => "SP", 9 => "BP", 10 => "SI", 11 => "DI", 12 => "IP", 13 => "FLAGS",
        14 => "CR0", 15 => "CR3", 16 => "EAX", 17 => "EBX", 18 => "ECX", 19 => "EDX",
        20 => "ESI", 21 => "EDI", 22 => "EBP", 23 => "ESP", 24 => "CS", 25 => "DS", 26 => "ES",
        27 => "FS", 28 => "GS", 29 => "SS", 30 => "EIP", 31 => "EFLAGS", 32 => "DR6", 33 => "DR7",
        _ => throw new InvalidDataException($"Nieznany numer rejestru MOO 80386: {index.ToString(CultureInfo.InvariantCulture)}.")
    };

    private static uint GetDefinedEflagsMask(Moo386Vector vector)
    {
        var index = 0;
        var address32 = false;
        while (index < vector.Bytes.Length && vector.Bytes[index] is 0x26 or 0x2E or 0x36 or 0x3E or 0x64 or 0x65 or 0x66 or 0x67 or 0xF0 or 0xF2 or 0xF3)
        {
            if (vector.Bytes[index] == 0x67) address32 = true;
            index++;
        }
        if (index >= vector.Bytes.Length) return uint.MaxValue;
        ushort opcode = vector.Bytes[index++];
        if (opcode == 0x0F && index < vector.Bytes.Length) opcode = (ushort)(0x0F00 | vector.Bytes[index++]);
        if (opcode is >= 0xC0 and <= 0xC1 or >= 0xD0 and <= 0xD3 && index < vector.Bytes.Length)
        {
            var extension = (vector.Bytes[index] >> 3) & 7;
            var width = (opcode & 1) == 0 ? 8 : vector.Bytes.Take(index).Contains((byte)0x66) ? 32 : 16;
            var countIndex = SkipModRm(vector.Bytes, index, address32);
            var count = opcode is 0xC0 or 0xC1 && countIndex < vector.Bytes.Length
                ? vector.Bytes[countIndex]
                : opcode is 0xD0 or 0xD1 ? 1 : (int)(vector.Initial.Registers.GetValueOrDefault(18) & 0xFF);
            count &= 31;
            if (count == 0) return uint.MaxValue;
            if (extension <= 3) return uint.MaxValue & (count == 1 ? uint.MaxValue : ~0x800u);
            return 0xC4u | (count <= width ? 1u : 0u) | (count == 1 ? 0x800u : 0u);
        }
        if (opcode is 0x0FA3 or 0x0FAB or 0x0FB3 or 0x0FBB) return 1;
        if (opcode == 0x0FBA && index < vector.Bytes.Length && ((vector.Bytes[index] >> 3) & 7) >= 4) return 1;
        if (opcode is 0x0FBC or 0x0FBD) return 0x40;
        if (opcode is 0x0FA4 or 0x0FA5 or 0x0FAC or 0x0FAD)
        {
            var countIndex = SkipModRm(vector.Bytes, index, address32);
            var count = (opcode & 1) == 0 && countIndex < vector.Bytes.Length
                ? vector.Bytes[countIndex]
                : (int)(vector.Initial.Registers.GetValueOrDefault(18) & 0xFF);
            var width = vector.Bytes.Take(index).Contains((byte)0x66) ? 32 : 16;
            if ((count & 31) >= width) return ~0x8D5u;
            return (count & 31) == 1 ? 0x8C5u : 0xC5u;
        }
        if (opcode is 0x69 or 0x6B or 0x0FAF) return 0x801;
        // AAM with a zero base faults before producing its documented result; SF/ZF/PF are undefined on this path.
        if (opcode == 0xD4 && index < vector.Bytes.Length && vector.Bytes[index] == 0 && vector.ExceptionNumber == 0)
            return uint.MaxValue & ~0xC4u;
        if (opcode is 0xD4 or 0xD5) return 0xC4;
        if (opcode is 0xF6 or 0xF7 && index < vector.Bytes.Length)
        {
            var extension = (vector.Bytes[index] >> 3) & 7;
            if (extension is 4 or 5) return 0x801;
            if (extension is 6 or 7) return 0;
        }
        return uint.MaxValue;
    }

    private static int SkipModRm(byte[] bytes, int index, bool address32)
    {
        if (index >= bytes.Length) return bytes.Length;
        var modRm = bytes[index++];
        var mod = modRm >> 6;
        var rm = modRm & 7;
        if (mod == 3) return index;
        if (address32)
        {
            if (rm == 4)
            {
                if (index >= bytes.Length) return bytes.Length;
                var sibBase = bytes[index++] & 7;
                if (mod == 0 && sibBase == 5) index += 4;
            }
            else if (mod == 0 && rm == 5) index += 4;
            if (mod == 1) index++;
            else if (mod == 2) index += 4;
        }
        else if (mod == 0 && rm == 6) index += 2;
        else if (mod == 1) index++;
        else if (mod == 2) index += 2;
        return Math.Min(index, bytes.Length);
    }

    private sealed class SingleStep80386FactAttribute : FactAttribute
    {
        public SingleStep80386FactAttribute()
        {
            if (Sst386Vectors.Locate() is null)
                Skip = "Brak wektorów SingleStepTests 80386: ustaw WPFAPP_SST386 na katalog z *.MOO.gz (poza repo).";
        }
    }

    private readonly record struct UndefinedDoubleShiftTarget(bool IsRegister, int RegisterCode, int Width);

    internal sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[0x1000000];
        private readonly List<int> _written = [];
        public byte Read(uint address) => _memory[address & 0xFFFFFF];
        public void Write(uint address, byte value)
        {
            var index = (int)(address & 0xFFFFFF);
            _memory[index] = value;
            _written.Add(index);
        }
        public void Clear()
        {
            foreach (var address in _written) _memory[address] = 0;
            _written.Clear();
        }
    }

    private sealed class TestPorts : IPortBus
    {
        // The 386EX MOO fixture observes 427Fh from REMAPCFG at reset; unmapped ports read high.
        public byte In(ushort port) => port switch { 0x22 => 0x7F, 0x23 => 0x42, _ => 0xFF };
        public void Out(ushort port, byte value) { }
    }
}

/// <summary>Wektory SingleStepTests 80386 (MOO) leżą poza repozytorium; katalog podajemy zmienną WPFAPP_SST386.
/// Brak zmiennej lub katalogu = testy są pomijane. Małe listy (errata, unieważnienia) są w repo obok testów.</summary>
internal static class Sst386Vectors
{
    public static string? Locate()
    {
        var dir = Environment.GetEnvironmentVariable("WPFAPP_SST386");
        return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : null;
    }

    public static string? LocateList(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(path) ? path : null;
    }
}
