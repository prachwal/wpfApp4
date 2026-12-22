using System.Globalization;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I80286;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286.Tests;

[Trait("Category", "Conformance")]
public sealed class SingleStep80286Tests(ITestOutputHelper output)
{
    [SingleStep80286Fact]
    public void SingleStepTests_ShouldMatchFinalRegistersAndMemory_ForSamplePerFile()
    {
        var root = Sst286Vectors.Locate()!;
        var full = Environment.GetEnvironmentVariable("EMU_FULL_CONFORMANCE") == "1";
        var revoked = LoadRevocations(root);
        var random = new Random(0x286);
        var bus = new TestBus();
        var cpu = new Cpu80286(bus, new TestPorts());
        var vectorCount = 0;
        var revokedCount = 0;
        var anomalyCount = 0;
        var fpuFiles = 0;

        foreach (var path in Directory.EnumerateFiles(root, "*.MOO.gz", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var opcode = byte.Parse(Path.GetFileName(path).AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (opcode is >= 0xD8 and <= 0xDF) { fpuFiles++; continue; }

            foreach (var vector in Moo286Reader.ReadSamples(path, full ? int.MaxValue : 5, random))
            {
                if (vector.Hash is not null && revoked.Contains(vector.Hash)) { revokedCount++; continue; }
                if (vector.Hash is not null && KnownCaptureAnomalies.Contains(vector.Hash)) { anomalyCount++; continue; }
                RunVector(vector, cpu, bus);
                vectorCount++;
            }
        }

        vectorCount.Should().BeGreaterThan(0);
        output.WriteLine($"SST 80286 {(full ? "full" : "sample")}: passed={vectorCount}, failed=0, revoked={revokedCount}, capture-anomalies={anomalyCount}, FPU-files-excluded={fpuFiles}, revocation-hashes={revoked.Count}.");
    }

    /// <summary>Local exclusions for hardware-capture anomalies that upstream has not revoked.
    /// F6.7 IDIV r/m8 quotient-overflow vectors where the Harris 80C286 returns AL=0x80 (and a
    /// remainder derived from the saturated -128 quotient) instead of raising #DE. 1766 of the 1770
    /// captured quotient-overflow vectors fault normally and no reproducible predicate selects the
    /// other four, so they are treated as capture anomalies rather than emulated behaviour.</summary>
    private static readonly HashSet<string> KnownCaptureAnomalies = new(StringComparer.Ordinal)
    {
        "0038b4bacfb75535b5da175f619b0812b16d0601",
        "de153d1e3812cdb2c9d25272844b4b28a5adc35f",
        "dce03c62813266bf0ba50e3325fa3898132cad1f",
        "38a27640b8a9475f75998d2cab801d51eb8bb0b2",
    };

    /// <summary>Upstream <c>revocation_list.txt</c>: SHA-1 hashes of tests the corpus authors judged
    /// bad or impossible to verify (fetched as SingleStepTests-80286-revocations).</summary>
    private static HashSet<string> LoadRevocations(string vectorsRoot)
    {
        var directory = new DirectoryInfo(vectorsRoot);
        var path = new[] { directory, directory.Parent, directory.Parent?.Parent }
            .Where(item => item is not null)
            .Select(item => Path.Combine(item!.FullName, "revocation_list.txt"))
            .FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Brak revocation_list.txt przy katalogu SST 80286.");
        return File.ReadAllLines(path)
            .Select(line => line.Trim().ToLowerInvariant())
            .Where(line => line.Length != 0 && !line.StartsWith('#'))
            .ToHashSet(StringComparer.Ordinal);
    }

    private static void RunVector(Moo286Vector vector, Cpu80286 cpu, TestBus bus)
    {
        bus.Clear();
        foreach (var pair in vector.Initial.Memory) bus.Write(pair.Key, pair.Value);
        cpu.Reset();
        foreach (var pair in vector.Initial.Registers)
            cpu.SetRegister(RegisterName(pair.Key), pair.Value);

        var codeAddress = (((uint)cpu.GetRegister("CS") << 4) + (ushort)cpu.GetRegister("IP")) & 0xFFFFFF;
        for (var index = 0; index < vector.Bytes.Length; index++) bus.Write(codeAddress + (uint)index, vector.Bytes[index]);

        cpu.Step();
        if (!cpu.Halted)
        {
            var nextAddress = (((uint)cpu.GetRegister("CS") << 4) + (ushort)cpu.GetRegister("IP")) & 0xFFFFFF;
            bus.Write(nextAddress, 0xF4);
            for (var step = 0; step < 15 && !cpu.Halted; step++) cpu.Step();
        }

        cpu.Halted.Should().BeTrue($"{vector.Name} (#{vector.Index}) should end at its injected HALT");
        foreach (var pair in vector.Final.Registers)
        {
            var mask = vector.GlobalMasks.GetValueOrDefault(pair.Key, ushort.MaxValue) &
                vector.Final.Masks.GetValueOrDefault(pair.Key, ushort.MaxValue);
            if (pair.Key == 13) mask &= GetDefinedFlagsMask(vector);
            var actual = (ushort)cpu.GetRegister(RegisterName(pair.Key));
            ((ushort)(actual & mask)).Should().Be((ushort)(pair.Value & mask), $"{vector.Name} (#{vector.Index}) {RegisterName(pair.Key)}");
        }

        var flagsMask = vector.GlobalMasks.GetValueOrDefault(13, ushort.MaxValue) &
            vector.Final.Masks.GetValueOrDefault(13, ushort.MaxValue);
        foreach (var pair in vector.Final.Memory)
        {
            var actual = bus.Read(pair.Key);
            if (vector.ExceptionFlagsAddress == pair.Key)
                ((byte)(actual & flagsMask)).Should().Be((byte)(pair.Value & flagsMask), $"{vector.Name} stacked FLAGS low byte");
            else if (vector.ExceptionFlagsAddress is { } flagsAddress && pair.Key == ((flagsAddress + 1) & 0xFFFFFF))
                ((byte)(actual & (flagsMask >> 8))).Should().Be((byte)(pair.Value & (flagsMask >> 8)), $"{vector.Name} stacked FLAGS high byte");
            else
                actual.Should().Be(pair.Value, $"{vector.Name} (#{vector.Index}) RAM {pair.Key:X6}");
        }
    }

    private static string RegisterName(int index) => index switch
    {
        0 => "AX", 1 => "BX", 2 => "CX", 3 => "DX", 4 => "CS", 5 => "SS", 6 => "DS", 7 => "ES",
        8 => "SP", 9 => "BP", 10 => "SI", 11 => "DI", 12 => "IP", 13 => "FLAGS",
        _ => throw new InvalidDataException($"Nieznany numer rejestru MOO: {index.ToString(CultureInfo.InvariantCulture)}.")
    };

    private static ushort GetDefinedFlagsMask(Moo286Vector vector)
    {
        var bytes = vector.Bytes;
        var opcodeIndex = 0;
        while (opcodeIndex < bytes.Length && bytes[opcodeIndex] is 0x26 or 0x2E or 0x36 or 0x3E or 0xF0 or 0xF2 or 0xF3)
            opcodeIndex++;
        if (opcodeIndex >= bytes.Length) return ushort.MaxValue;

        var opcode = bytes[opcodeIndex];
        if (opcode is 0x69 or 0x6B) return unchecked((ushort)~0x00D4); // IMUL leaves SF, ZF, AF, and PF undefined.
        if ((opcode is 0xF6 or 0xF7) && opcodeIndex + 1 < bytes.Length)
        {
            int operation = (bytes[opcodeIndex + 1] >> 3) & 7;
            if (operation >= 6) return unchecked((ushort)~0x08D5); // DIV/IDIV leave all six arithmetic flags undefined.
            if (operation >= 4) return unchecked((ushort)~0x00D4); // MUL/IMUL define CF and OF.
        }
        if (opcode is 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3)
        {
            int count = opcode switch
            {
                0xC0 or 0xC1 => ImmediateShiftCount(bytes, opcodeIndex),
                0xD0 or 0xD1 => 1,
                _ => (int)(vector.Initial.Registers.GetValueOrDefault(2) & 0xFF),
            } & 0x1F;
            ushort mask = ushort.MaxValue;
            if (count > 0 && ((bytes[opcodeIndex + 1] >> 3) & 7) >= 4) mask &= 0xFFEF; // AF is undefined for shifts.
            if (count > 1) mask &= 0xF7FF; // OF is undefined for shifts and rotates by more than one bit.
            return mask;
        }
        return ushort.MaxValue;
    }

    private static int ImmediateShiftCount(byte[] bytes, int opcodeIndex)
    {
        int modrm = bytes[opcodeIndex + 1];
        int mod = modrm >> 6;
        int displacement = mod == 0 && (modrm & 7) == 6 ? 2 : mod == 1 ? 1 : mod == 2 ? 2 : 0;
        return bytes[opcodeIndex + 2 + displacement];
    }

    private sealed class SingleStep80286FactAttribute : FactAttribute
    {
        public SingleStep80286FactAttribute()
        {
            if (Sst286Vectors.Locate() is null)
                Skip = "Brak wektorów SingleStepTests 80286: ustaw WPFAPP_SST286 na katalog z *.MOO.gz (poza repo).";
        }
    }

    private sealed class TestBus : IBus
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
        public byte In(ushort port) => 0xFF;
        public void Out(ushort port, byte value) { }
    }
}

/// <summary>Wektory SingleStepTests 80286 (MOO) leżą poza repozytorium; katalog podajemy zmienną WPFAPP_SST286.
/// Brak zmiennej lub katalogu = testy są pomijane.</summary>
internal static class Sst286Vectors
{
    public static string? Locate()
    {
        var dir = Environment.GetEnvironmentVariable("WPFAPP_SST286");
        return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : null;
    }
}
