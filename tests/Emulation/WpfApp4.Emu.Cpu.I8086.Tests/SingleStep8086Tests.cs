using System.Text.Json;
using System.Globalization;
using System.IO.Compression;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

[Trait("Category", "Conformance")]
public sealed partial class SingleStep8086Tests
{
    [SingleStep8086Fact]
    public void SingleStepTests_ShouldMatchFinalRegistersAndMemory_ForSamplePerOpcode()
    {
        var root = Sst8086Vectors.Locate()!;
        var random = new Random(0x8086);
        var bus = new TestBus();
        var ports = new TestPorts();
        var cpu = new Cpu8086(bus, ports);
        var full = Environment.GetEnvironmentVariable("EMU_FULL_CONFORMANCE") == "1";
        using var metadataDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "metadata.json")));
        var opcodeMetadata = metadataDocument.RootElement.GetProperty("opcodes");

        for (var opcode = 0; opcode < 256; opcode++)
        {
            var opcodeName = $"{opcode:X2}";
            var metadata = opcodeMetadata.GetProperty(opcodeName);
            var status = metadata.TryGetProperty("status", out var statusProperty)
                ? statusProperty.GetString()
                : null;
            if (status is "prefix" or "fpu")
                continue;

            var vectorFiles = GetVectorFiles(root, opcodeName, metadata).ToArray();
            if (vectorFiles.Length == 0)
            {
                if (metadata.TryGetProperty("reg", out _)) continue;
                // The pinned dataset README explicitly omits POP CS, WAIT, and HALT.
                if (opcode is 0x0F or 0x9B or 0xF4) continue;
                throw new FileNotFoundException($"Brak plików wektorów dla opcode {opcodeName}.");
            }

            foreach (var vectorFile in vectorFiles)
            {
                using var document = ReadCompressedJson(vectorFile);
                var cases = document.RootElement;
                var sampleCount = full ? cases.GetArrayLength() : Math.Min(5, cases.GetArrayLength());
                var selected = full
                    ? Enumerable.Range(0, sampleCount)
                    : SelectSamples(cases.GetArrayLength(), sampleCount, random);

                foreach (var index in selected)
                {
                    var test = cases[index];
                    var flagsMask = GetFlagsMask(metadata, test, (byte)opcode);
                    RunCase(test, cpu, bus, flagsMask);
                }
            }
        }
    }

    [SingleStep8086Fact]
    public void SingleStepTests_ShouldMatchPrefetchQueueAndCycleCount_ForNopSamples()
    {
        var root = Sst8086Vectors.Locate()!;
        using var document = ReadCompressedJson(Path.Combine(root, "90.json.gz"));
        var bus = new TestBus();
        var cpu = new Cpu8086(bus, new TestPorts(), exactTimingEnabled: true);

        foreach (var test in document.RootElement.EnumerateArray().Take(5))
        {
            var initial = test.GetProperty("initial");
            var final = test.GetProperty("final");
            bus.Clear();
            LoadRam(initial.GetProperty("ram"), bus);
            cpu.Reset();
            SetRegisters(initial.GetProperty("regs"), cpu);
            cpu.LoadPrefetchQueue(ReadBytes(initial.GetProperty("queue")));

            cpu.Step();

            cpu.LastStepCycles.Should().Be(test.GetProperty("cycles").GetArrayLength(),
                $"{test.GetProperty("name").GetString()} cycle count");
            cpu.CopyPrefetchQueue().Should().Equal(ReadBytes(final.GetProperty("queue")),
                $"{test.GetProperty("name").GetString()} final queue");
        }
    }

    [SingleStep8086Fact]
    public void SingleStepTests_ShouldMatchCycleCount_ForMulDivAndStringSamples()
    {
        var root = Sst8086Vectors.Locate()!;
        using var metadataDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "metadata.json")));
        var opcodeMetadata = metadataDocument.RootElement.GetProperty("opcodes");
        var bus = new TestBus();
        var cpu = new Cpu8086(bus, new TestPorts(), exactTimingEnabled: true);
        var timingMismatches = new List<string>();
        var full = Environment.GetEnvironmentVariable("EMU_FULL_CONFORMANCE") == "1";

        foreach (var opcode in new[] { 0xA4, 0xA6, 0xAB, 0xF6, 0xF7 })
        {
            var opcodeName = $"{opcode:X2}";
            var metadata = opcodeMetadata.GetProperty(opcodeName);
            foreach (var vectorFile in GetVectorFiles(root, opcodeName, metadata))
            {
                using var document = ReadCompressedJson(vectorFile);
                foreach (var test in document.RootElement.EnumerateArray().Take(full ? int.MaxValue : 2))
                {
                    var initial = test.GetProperty("initial");
                    bus.Clear();
                    LoadRam(initial.GetProperty("ram"), bus);
                    cpu.Reset();
                    SetRegisters(initial.GetProperty("regs"), cpu);
                    cpu.LoadPrefetchQueue(ReadBytes(initial.GetProperty("queue")));
                    LoadFollowingQueue(initial.GetProperty("regs"), test.GetProperty("final"), bus);

                    cpu.Step();

                    var expectedCycles = test.GetProperty("cycles").GetArrayLength();
                    var unaryMemoryVector = opcode is 0xF6 or 0xF7 &&
                        Path.GetFileName(vectorFile).Split('.')[1] is "2" or "3" &&
                        IsMemoryModRmOperand(test.GetProperty("bytes"));
                    var testMemoryVector = opcode is 0xF6 or 0xF7 &&
                        Path.GetFileName(vectorFile).Split('.')[1] is "0" or "1" &&
                        IsMemoryModRmOperand(test.GetProperty("bytes"));
                    if (opcode is 0xA4 or 0xA6 or 0xAB || unaryMemoryVector || testMemoryVector)
                    {
                        var expectedBusStarts = test.GetProperty("cycles").EnumerateArray()
                            .Select((cycle, index) => (cycle, index))
                            .Where(item => item.cycle[8].GetString() == "T1" &&
                                item.cycle[7].GetString() is "CODE" or "MEMR" or "MEMW")
                            .Select(item => $"{item.index}:{item.cycle[7].GetString()}:T1:{item.cycle[1].GetUInt32():X5}:")
                            .ToArray();
                        var actualBusStarts = cpu.LastStepBusTrace
                            .Where(entry => entry.Contains(":T1:", StringComparison.Ordinal) &&
                                (entry.Contains(":CODE:", StringComparison.Ordinal) ||
                                 entry.Contains(":MEMR:", StringComparison.Ordinal) ||
                                 entry.Contains(":MEMW:", StringComparison.Ordinal)))
                            .ToArray();
                        actualBusStarts.Should().Equal(expectedBusStarts,
                            $"bus T1 positions and addresses for {test.GetProperty("name").GetString()}: {string.Join(";", cpu.LastStepBusTrace.Take(40))}");
                    }
                    if (cpu.LastStepCycles != expectedCycles)
                    {
                        var busStarts = cpu.LastStepBusTrace
                            .Where(entry => entry.Contains(":T1:", StringComparison.Ordinal))
                            .ToArray();
                        timingMismatches.Add($"{test.GetProperty("name").GetString()}: expected {expectedCycles}, got {cpu.LastStepCycles}, bus starts [{string.Join(";", busStarts.Take(12))}]");
                    }
                }
            }
        }

        timingMismatches.Should().BeEmpty("for selected vectors: {0}", string.Join("; ", timingMismatches));
    }

    [SingleStep8086Fact]
    public void SingleStepTests_ShouldMatchCycleCount_ForRegisterMulVectors()
    {
        var root = Sst8086Vectors.Locate()!;
        var bus = new TestBus();
        var cpu = new Cpu8086(bus, new TestPorts(), exactTimingEnabled: true);

        foreach (var vectorPath in new[] { "F6.4.json.gz", "F7.4.json.gz" })
        {
            using var document = ReadCompressedJson(Path.Combine(root, vectorPath));
            foreach (var test in document.RootElement.EnumerateArray())
            {
                var bytes = test.GetProperty("bytes");
                var modRmIndex = 1;
                while (modRmIndex < bytes.GetArrayLength() && IsPrefix(bytes[modRmIndex - 1].GetByte())) modRmIndex++;
                if (modRmIndex >= bytes.GetArrayLength() || (bytes[modRmIndex].GetByte() >> 6) != 3)
                    continue;

                var initial = test.GetProperty("initial");
                bus.Clear();
                LoadRam(initial.GetProperty("ram"), bus);
                cpu.Reset();
                SetRegisters(initial.GetProperty("regs"), cpu);
                cpu.LoadPrefetchQueue(ReadBytes(initial.GetProperty("queue")));

                cpu.Step();

                cpu.LastStepCycles.Should().Be(test.GetProperty("cycles").GetArrayLength(),
                    $"{test.GetProperty("name").GetString()} cycle count");
            }
        }
    }

    private static byte[] ReadBytes(JsonElement values) => values.EnumerateArray().Select(value => value.GetByte()).ToArray();

    private static bool IsMemoryModRmOperand(JsonElement bytes)
    {
        var index = 0;
        while (index < bytes.GetArrayLength() && IsPrefix(bytes[index].GetByte())) index++;
        var modRmIndex = index + 1;
        return modRmIndex < bytes.GetArrayLength() && (bytes[modRmIndex].GetByte() >> 6) != 3;
    }

    private static IEnumerable<string> GetVectorFiles(string root, string opcode, JsonElement metadata)
    {
        if (metadata.TryGetProperty("reg", out var registerMetadata))
        {
            for (var register = 0; register < 8; register++)
            {
                if (IsUndefinedGroupOpcode(registerMetadata, register)) continue;

                var groupFile = Path.Combine(root, $"{opcode}.{register}.json.gz");
                var wholeFile = Path.Combine(root, $"{opcode}.json.gz");
                if (!File.Exists(groupFile) && File.Exists(wholeFile))
                {
                    // Opcodes z jednym zdefiniowanym reg (np. 8F) mają jeden plik bez sufiksu.
                    yield return wholeFile;
                    yield break;
                }
                if (!File.Exists(groupFile))
                    throw new FileNotFoundException($"Brak plików wektorów dla opcode {opcode}, ModR/M reg={register}.", groupFile);
                yield return groupFile;
            }
            yield break;
        }

        var singleFile = Path.Combine(root, $"{opcode}.json.gz");
        if (File.Exists(singleFile))
        {
            yield return singleFile;
            yield break;
        }
    }

    private static JsonDocument ReadCompressedJson(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        return JsonDocument.Parse(gzip);
    }

    private static bool IsUndefinedGroupOpcode(JsonElement registerMetadata, int register)
    {
        return registerMetadata.TryGetProperty(register.ToString(CultureInfo.InvariantCulture), out var groupMetadata) &&
            groupMetadata.TryGetProperty("status", out var status) && status.GetString() == "undefined";
    }

    private static HashSet<int> SelectSamples(int total, int count, Random random)
    {
        var selected = new HashSet<int>();
        while (selected.Count < count)
            selected.Add(random.Next(total));
        return selected;
    }

    private static void RunCase(JsonElement test, Cpu8086 cpu, TestBus bus, ushort flagsMask)
    {
        var initial = test.GetProperty("initial");
        var final = test.GetProperty("final");
        bus.Clear();
        LoadRam(initial.GetProperty("ram"), bus);
        cpu.Reset();
        SetRegisters(initial.GetProperty("regs"), cpu);
        var initialStackPointer = (ushort)cpu.GetRegister("SP");

        cpu.Step();

        var expectedRegisters = MergeRegisters(initial.GetProperty("regs"), final.GetProperty("regs"));
        AssertRegisters(expectedRegisters, cpu, test.GetProperty("name").GetString()!, flagsMask);
        var divideException = IsDivideException(test.GetProperty("bytes"), initialStackPointer, cpu);
        uint? stackedFlagsAddress = divideException ? GetStackedFlagsAddress(cpu) : null;
        var expectedRam = MergeRam(initial.GetProperty("ram"), final.GetProperty("ram"));
        CompareRam(expectedRam, bus, test.GetProperty("name").GetString()!, flagsMask, stackedFlagsAddress);
    }

    private static Dictionary<string, long> MergeRegisters(JsonElement initial, JsonElement final)
    {
        var expected = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var register in initial.EnumerateObject())
            expected[register.Name] = register.Value.GetInt64();
        foreach (var register in final.EnumerateObject())
            expected[register.Name] = register.Value.GetInt64();
        return expected;
    }

    private static Dictionary<uint, byte> MergeRam(JsonElement initial, JsonElement final)
    {
        var expected = new Dictionary<uint, byte>();
        foreach (var pair in initial.EnumerateArray())
            expected[pair[0].GetUInt32()] = pair[1].GetByte();
        foreach (var pair in final.EnumerateArray())
            expected[pair[0].GetUInt32()] = pair[1].GetByte();
        return expected;
    }

    private static void SetRegisters(JsonElement registers, Cpu8086 cpu)
    {
        foreach (var register in registers.EnumerateObject())
            cpu.SetRegister(register.Name, register.Value.GetInt64());
    }

    private static void AssertRegisters(IReadOnlyDictionary<string, long> expected, Cpu8086 cpu, string name, ushort flagsMask)
    {
        foreach (var register in expected)
        {
            if (string.Equals(register.Key, "flags", StringComparison.OrdinalIgnoreCase))
            {
                var actualFlags = (ushort)cpu.GetRegister(register.Key);
                var expectedFlags = (ushort)register.Value;
                (actualFlags & flagsMask).Should().Be((ushort)(expectedFlags & flagsMask), $"{name} {register.Key}");
            }
            else
            {
                cpu.GetRegister(register.Key).Should().Be(register.Value, $"{name} {register.Key}");
            }
        }
    }

    private static ushort GetFlagsMask(JsonElement opcodeMetadata, JsonElement test, byte opcode)
    {
        var mask = ReadFlagsMask(opcodeMetadata, ushort.MaxValue);
        if (!opcodeMetadata.TryGetProperty("reg", out var registerMetadata))
            return mask;

        var bytes = test.GetProperty("bytes");
        var instructionIndex = 0;
        while (instructionIndex < bytes.GetArrayLength() && IsPrefix(bytes[instructionIndex].GetByte()))
            instructionIndex++;
        if (instructionIndex + 1 >= bytes.GetArrayLength() || bytes[instructionIndex].GetByte() != opcode)
            return mask;

        var register = (bytes[instructionIndex + 1].GetByte() >> 3) & 7;
        return registerMetadata.TryGetProperty(register.ToString(CultureInfo.InvariantCulture), out var groupMetadata)
            ? ReadFlagsMask(groupMetadata, mask)
            : mask;
    }

    private static ushort ReadFlagsMask(JsonElement metadata, ushort fallback) =>
        metadata.TryGetProperty("flags-mask", out var value) && value.TryGetUInt16(out var mask) ? mask : fallback;

    private static bool IsPrefix(byte opcode) => opcode is 0x26 or 0x2E or 0x36 or 0x3E or 0xF0 or 0xF1 or 0xF2 or 0xF3;

    private static void LoadRam(JsonElement ram, TestBus bus)
    {
        foreach (var pair in ram.EnumerateArray())
            bus.Write(pair[0].GetUInt32(), pair[1].GetByte());
    }

    private static void LoadFollowingQueue(JsonElement initialRegisters, JsonElement final, TestBus bus)
    {
        var registers = final.GetProperty("regs");
        var segment = GetRegister(registers, "CS", initialRegisters);
        var offset = GetRegister(registers, "IP", initialRegisters);
        var queue = ReadBytes(final.GetProperty("queue"));
        // Some vectors omit sequential code bytes from initial.ram but still model the next BIU fetch.
        for (var index = 0; index < queue.Length; index++)
        {
            var address = (((uint)segment << 4) + (ushort)(offset + index)) & 0xFFFFF;
            bus.Write(address, queue[index]);
        }
    }

    private static ushort GetRegister(JsonElement registers, string name, JsonElement fallback)
    {
        foreach (var property in registers.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value.GetUInt16();
        foreach (var property in fallback.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value.GetUInt16();
        throw new InvalidDataException($"Brak rejestru {name} w stanie wektora.");
    }

    private static void CompareRam(IReadOnlyDictionary<uint, byte> ram, TestBus bus, string name, ushort flagsMask, uint? stackedFlagsAddress)
    {
        foreach (var pair in ram)
        {
            var address = pair.Key;
            var expected = pair.Value;
            var actual = bus.Read(address);
            if (stackedFlagsAddress is { } flagsAddress && address == flagsAddress)
            {
                ((byte)(actual & (byte)flagsMask)).Should().Be((byte)(expected & (byte)flagsMask), $"{name} stacked FLAGS low byte");
            }
            else if (stackedFlagsAddress is { } && address == ((stackedFlagsAddress.Value + 1) & 0xFFFFF))
            {
                var mask = (byte)(flagsMask >> 8);
                ((byte)(actual & mask)).Should().Be((byte)(expected & mask), $"{name} stacked FLAGS high byte");
            }
            else
            {
                actual.Should().Be(expected, $"{name} RAM {address:X5}");
            }
        }
    }

    private static bool IsDivideException(JsonElement bytes, ushort initialStackPointer, Cpu8086 cpu)
    {
        var index = 0;
        while (index < bytes.GetArrayLength() && IsPrefix(bytes[index].GetByte())) index++;
        if (index >= bytes.GetArrayLength()) return false;

        var opcode = bytes[index].GetByte();
        var isAamZero = opcode == 0xD4 && index + 1 < bytes.GetArrayLength() && bytes[index + 1].GetByte() == 0;
        var isGrp3Divide = (opcode is 0xF6 or 0xF7) && index + 1 < bytes.GetArrayLength() &&
            (((bytes[index + 1].GetByte() >> 3) & 7) is 6 or 7);
        var isDivide = isAamZero || isGrp3Divide;
        var stackPointerAfterDivideException = unchecked((ushort)(initialStackPointer - 6));
        return isDivide && (ushort)cpu.GetRegister("SP") == stackPointerAfterDivideException;
    }

    private static uint GetStackedFlagsAddress(Cpu8086 cpu)
    {
        var stackOffset = unchecked((ushort)(cpu.GetRegister("SP") + 4));
        return (((uint)cpu.GetRegister("SS") << 4) + stackOffset) & 0xFFFFF;
    }

    private sealed class SingleStep8086FactAttribute : FactAttribute
    {
        public SingleStep8086FactAttribute()
        {
            if (Sst8086Vectors.Locate() is null)
                Skip = "Brak wektorów SingleStepTests 8086: ustaw WPFAPP_SST8086 na katalog z metadata.json i *.json.gz (poza repo).";
        }
    }

    private sealed class TestBus : IBus
    {
        private readonly byte[] _memory = new byte[0x100000];

        public byte Read(uint address) => _memory[address & 0xFFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFFF] = value;
        public void Clear() => Array.Clear(_memory);
    }

    private sealed class TestPorts : IPortBus
    {
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}

/// <summary>
/// Wektory SingleStepTests 8086 leżą poza repozytorium; katalog podajemy zmienną WPFAPP_SST8086.
/// Brak zmiennej lub katalogu = testy są pomijane.
/// </summary>
internal static class Sst8086Vectors
{
    public static string? Locate()
    {
        var dir = Environment.GetEnvironmentVariable("WPFAPP_SST8086");
        return !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, "metadata.json")) ? dir : null;
    }
}
