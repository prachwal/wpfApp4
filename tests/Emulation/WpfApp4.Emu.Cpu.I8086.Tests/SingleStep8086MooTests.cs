using System.Text.Json;
using WpfApp4.Emu.Cpu.I8086;

namespace WpfApp4.Emu.Cpu.I8086.Tests;

public sealed partial class SingleStep8086Tests
{
    private static readonly JsonSerializerOptions ReportOptions = new() { WriteIndented = true };

    [Moo8086Fact]
    [Trait("Category", "Conformance")]
    public void Moo8086_ReportFunctionalAndBusDifferences()
    {
        var root = Environment.GetEnvironmentVariable("WPFAPP_SST8086_MOO")!;
        var files = Directory.GetFiles(root, "*.MOO.gz").Order(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(files);
        var revoked = Moo8086Reader.ReadRevocations(File.ReadLines(Path.Combine(root, "revocation_list.txt")));
        var bus = new TestBus();
        var cpu = new Cpu8086(bus, new TestPorts(), is8088: false, exactTimingEnabled: true);
        var results = new List<object>();
        var total = 0;
        var revokedCount = 0;
        var functionalFailures = 0;
        var executionFailures = 0;
        foreach (var file in files)
        {
            var vectors = Moo8086Reader.Read(file);
            var functional = 0;
            var cycle = 0;
            var busMismatch = 0;
            var busTimingOnly = 0;
            var busSequenceMismatch = 0;
            var bheCompared = 0;
            var bheMismatch = 0;
            var queueMismatch = 0;
            var queueCompared = 0;
            var emptyQueue = 0;
            var executionErrors = 0;
            var absoluteCycleError = 0L;
            var signedCycleError = 0L;
            var functionalSamples = new List<object>();
            var samples = new List<object>();
            foreach (var vector in vectors)
            {
                if (vector.Hash is null) throw new InvalidDataException("MOO test has no hash.");
                if (revoked.Contains(vector.Hash))
                {
                    revokedCount++;
                    continue;
                }
                total++;
                bus.Clear();
                foreach (var (address, value) in vector.Initial.Ram) bus.Write(address, value);
                cpu.Reset();
                foreach (var (register, value) in vector.Initial.Registers) cpu.SetRegister(register, value);
                cpu.LoadPrefetchQueue(vector.Initial.Queue);
                try
                {
                    cpu.Step();
                }
                catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentException)
                {
                    executionErrors++;
                    executionFailures++;
                    if (samples.Count < 5) samples.Add(new { vector.Name, error = exception.Message });
                    continue;
                }

                var differences = new List<string>();
                foreach (var (register, initialValue) in vector.Initial.Registers)
                {
                    var expected = vector.Final.Registers.GetValueOrDefault(register, initialValue);
                    var mask = vector.Final.Masks.GetValueOrDefault(register, ushort.MaxValue);
                    var actual = (ushort)cpu.GetRegister(register);
                    if ((actual & mask) != (expected & mask))
                        differences.Add($"{register}: expected {expected:X4}, actual {actual:X4}, mask {mask:X4}");
                }
                foreach (var (address, expected) in vector.Final.Ram)
                    if (bus.Read(address) != expected)
                        differences.Add($"RAM {address:X5}: expected {expected:X2}, actual {bus.Read(address):X2}");
                if (differences.Count != 0)
                {
                    functional++;
                    functionalFailures++;
                    if (functionalSamples.Count < 5)
                        functionalSamples.Add(new { vector.Name, bytes = Convert.ToHexString(vector.Bytes),
                            initial = vector.Initial.Registers, differences = differences.ToArray() });
                }

                // An empty queue needs a separate loader/BIU starting phase. Do not compare
                // its timing against a trace beginning at the hardware's first-byte boundary.
                var comparable = vector.Initial.Queue.Length != 0;
                var delta = cpu.LastStepCycles - vector.Cycles;
                var actualBus = cpu.LastStepBusTrace.Where(s => s.Contains(":T1:", StringComparison.Ordinal) &&
                    (s.Contains(":CODE:", StringComparison.Ordinal) || s.Contains(":MEMR:", StringComparison.Ordinal) ||
                     s.Contains(":MEMW:", StringComparison.Ordinal))).ToArray();
                var expectedBus = vector.BusStarts.Select(s => $"{s.Cycle}:{s.Status}:T1:{s.Address:X5}:").ToArray();
                var busDiff = !actualBus.SequenceEqual(expectedBus);
                var starts = cpu.LastStepBusStarts.ToArray();
                var queueDiff = vector.Final.HasQueue && !cpu.CopyPrefetchQueue().SequenceEqual(vector.Final.Queue);
                if (!comparable) emptyQueue++;
                else
                {
                    for (var i = 0; i < Math.Min(starts.Length, vector.BusStarts.Length); i++)
                    {
                        var actual = starts[i];
                        var expected = vector.BusStarts[i];
                        if (actual.Status != expected.Status || actual.Address != expected.Address) continue;
                        bheCompared++;
                        if (actual.Bhe != expected.Bhe) bheMismatch++;
                    }
                    if (delta != 0) cycle++;
                    absoluteCycleError += Math.Abs(delta);
                    signedCycleError += delta;
                    if (busDiff)
                    {
                        busMismatch++;
                        var actualSequence = actualBus.Select(s => s[(s.IndexOf(':') + 1)..]);
                        var expectedSequence = expectedBus.Select(s => s[(s.IndexOf(':') + 1)..]);
                        if (actualSequence.SequenceEqual(expectedSequence)) busTimingOnly++;
                        else busSequenceMismatch++;
                    }
                    if (vector.Final.HasQueue) queueCompared++;
                    if (queueDiff) queueMismatch++;
                }
                if ((differences.Count != 0 || comparable && (delta != 0 || busDiff || queueDiff)) && samples.Count < 5)
                {
                    var firstBus = Enumerable.Range(0, Math.Max(actualBus.Length, expectedBus.Length))
                        .FirstOrDefault(i => i >= actualBus.Length || i >= expectedBus.Length || actualBus[i] != expectedBus[i], -1);
                    samples.Add(new
                    {
                        vector.Name, initialQueue = Convert.ToHexString(vector.Initial.Queue),
                        comparable, expectedCycles = vector.Cycles, actualCycles = cpu.LastStepCycles,
                        differences = differences.Take(5).ToArray(),
                        expectedBus = firstBus >= 0 && firstBus < expectedBus.Length ? expectedBus[firstBus] : null,
                        expectedBhe = firstBus >= 0 && firstBus < vector.BusStarts.Length ? (byte?)vector.BusStarts[firstBus].Bhe : null,
                        actualBus = firstBus >= 0 && firstBus < actualBus.Length ? actualBus[firstBus] : null,
                        expectedQueue = vector.Final.HasQueue ? Convert.ToHexString(vector.Final.Queue) : null,
                        actualQueue = vector.Final.HasQueue ? Convert.ToHexString(cpu.CopyPrefetchQueue()) : null
                    });
                }
            }
            results.Add(new { file = Path.GetFileName(file), count = vectors.Count, functional, executionErrors, emptyQueue,
                cycleMismatch = cycle, absoluteCycleError, signedCycleError, busMismatch, busTimingOnly,
                busSequenceMismatch, bheCompared, bheMismatch, queueCompared, queueMismatch,
                functionalSamples, samples });
        }
        Assert.True(total > 0);
        var report = new { cpu = "8086", busWidth = 16, format = "MOO 1.2", total, revokedCount,
            scope = "T1 status/address and BHE on positionally matching transfers; empty queues excluded from timing.",
            results };
        var json = JsonSerializer.Serialize(report, ReportOptions);
        var path = Environment.GetEnvironmentVariable("WPFAPP_SST8086_MOO_REPORT");
        if (!string.IsNullOrWhiteSpace(path)) File.WriteAllText(path, json);
        Console.WriteLine(json);
        Assert.True(functionalFailures == 0 && executionFailures == 0,
            $"8086 MOO: {functionalFailures} functional differences, {executionFailures} execution errors.");
    }

    private sealed class Moo8086FactAttribute : FactAttribute
    {
        public Moo8086FactAttribute()
        {
            var root = Environment.GetEnvironmentVariable("WPFAPP_SST8086_MOO");
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                Skip = "Set WPFAPP_SST8086_MOO to a directory of 8086 MOO 1.2 vectors.";
        }
    }
}
