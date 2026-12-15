using WpfApp4.Emu.Cpu.Cdp1802;
using WpfApp4.Emu.Cpu.Cdp1802.Trace;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Memory;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Loads, executes and compares golden-trace fixtures.</summary>
internal static class GoldenTraceHarness
{
    /// <summary>Gets the fixtures that the golden-trace suite must exercise.</summary>
    public static IReadOnlyList<string> FixtureNames { get; } =
    [
        "alu-branch-skip",
        "io-inp-out",
        "minimal-ldi-str-idl",
        "minimal-ldi-str-idl-8t",
        "stack-ret-context",
    ];

    /// <summary>Gets the directory containing the fixture files.</summary>
    public static string FixtureDirectory => Path.Combine(AppContext.BaseDirectory, "fixtures");

    /// <summary>Reads the raw JSON of one fixture.</summary>
    /// <param name="name">The fixture name without the extension.</param>
    /// <returns>The fixture document.</returns>
    public static string ReadFixture(string name) => File.ReadAllText(FixturePath(name));

    /// <summary>Loads and validates one fixture.</summary>
    /// <param name="name">The fixture name without the extension.</param>
    /// <returns>The parsed fixture.</returns>
    public static GoldenTraceFixture Load(string name)
    {
        var errors = new List<string>();
        var fixture = GoldenTraceFixture.Parse(ReadFixture(name), errors);
        if (fixture is null || errors.Count > 0)
        {
            throw new InvalidOperationException($"{name}: {string.Join("; ", errors)}");
        }

        return fixture;
    }

    /// <summary>Executes a fixture program up to its expected clock budget.</summary>
    /// <param name="fixture">The fixture to execute.</param>
    /// <returns>The observed trace, final state and I/O ports.</returns>
    public static GoldenTraceRun Run(GoldenTraceFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var memory = new MemoryMapBuilder().Ram(0, 0x10000).Build();
        foreach (var cell in fixture.Program.Memory ?? [])
        {
            memory.Write(cell.Address, cell.Value);
        }

        for (var index = 0; index < fixture.Program.Bytes.Length; index++)
        {
            memory.Write((ushort)(fixture.Program.Origin + index), fixture.Program.Bytes[index]);
        }

        var state = new CpuState();
        foreach (var register in fixture.Program.Registers ?? new SortedDictionary<int, ushort>())
        {
            state.Registers[register.Key] = register.Value;
        }

        var io = fixture.Program.Io is null ? null : new FixtureIoBus(fixture.Program.Io.Inputs);
        var profile = new Cdp1802Profile(fixture.Profile.Name, fixture.Profile.InitClocks);
        var observer = new CycleTraceObserver(memory, profile, io);
        var cpu = new Cpu(observer, state, profile, io: observer, observer: observer);

        var result = cpu.Run(fixture.Expected.TotalClocks);

        return new GoldenTraceRun(
            result.Status,
            cpu.State,
            observer.Capture(),
            memory,
            io?.Snapshot() ?? new Dictionary<byte, byte>());
    }

    /// <summary>Compares an observed run with every expectation in the fixture.</summary>
    /// <param name="fixture">The reference fixture.</param>
    /// <param name="run">The observed run.</param>
    /// <returns>An empty list when the run matches.</returns>
    public static IReadOnlyList<string> Compare(GoldenTraceFixture fixture, GoldenTraceRun run)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        ArgumentNullException.ThrowIfNull(run);
        var errors = new List<string>();

        if (!string.Equals(run.Trace.Model, fixture.Model, StringComparison.Ordinal))
        {
            errors.Add($"model '{run.Trace.Model}' does not match '{fixture.Model}'");
        }

        if (!string.Equals(run.Trace.Profile, fixture.Profile.Signature, StringComparison.Ordinal))
        {
            errors.Add($"profile '{run.Trace.Profile}' does not match '{fixture.Profile.Signature}'");
        }

        if (run.Trace.Clocks != fixture.Expected.TotalClocks)
        {
            errors.Add($"trace clocks {run.Trace.Clocks} do not match {fixture.Expected.TotalClocks}");
        }

        var actual = run.Trace.Entries.ToArray();
        if (actual.Length != fixture.Cycles.Count)
        {
            errors.Add($"recorded {actual.Length} cycles but the fixture expects {fixture.Cycles.Count}");
        }

        var count = Math.Min(actual.Length, fixture.Cycles.Count);
        for (var index = 0; index < count; index++)
        {
            CompareCycle(index, fixture.Cycles[index], actual[index], errors);
        }

        CompareState(fixture.Expected, run, errors);

        if (fixture.Expected.RunStatus != run.StopStatus)
        {
            errors.Add($"run stopped with {run.StopStatus} instead of {fixture.Expected.RunStatus}");
        }

        return errors;
    }

    /// <summary>Asserts that a fixture matches its reference trace.</summary>
    /// <param name="fixture">The fixture to replay.</param>
    /// <param name="run">The observed run.</param>
    public static void AssertMatches(GoldenTraceFixture fixture, GoldenTraceRun run)
    {
        var errors = Compare(fixture, run);
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    /// <summary>Asserts that a fixture loads, runs and matches its reference trace.</summary>
    /// <param name="fixture">The fixture to replay.</param>
    public static void AssertMatches(GoldenTraceFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        AssertMatches(fixture, Run(fixture));
    }

    private static void CompareCycle(int index, GoldenTraceCycle expected, TraceEntry actual, List<string> errors)
    {
        var prefix = $"cycle {index} (clock {expected.ClocksBefore})";
        if (actual.Status != expected.Status)
        {
            errors.Add($"{prefix}: status {actual.Status} instead of {expected.Status}");
        }

        if (actual.Cycle != expected.Cycle)
        {
            errors.Add($"{prefix}: machine cycle {actual.Cycle} instead of {expected.Cycle}");
        }

        if (actual.Opcode != expected.Opcode)
        {
            errors.Add($"{prefix}: opcode {actual.Opcode:X2} instead of {expected.Opcode:X2}");
        }

        if (expected.Stage is { } stage && actual.Stage != stage)
        {
            errors.Add($"{prefix}: stage {actual.Stage} instead of {stage}");
        }

        if (actual.ClocksBefore != expected.ClocksBefore || actual.ClocksAfter != expected.ClocksAfter)
        {
            errors.Add(
                $"{prefix}: clocks {actual.ClocksBefore}->{actual.ClocksAfter} instead of "
                + $"{expected.ClocksBefore}->{expected.ClocksAfter}");
        }

        var transfers = actual.Transfers.ToArray();
        if (transfers.Length != expected.Transfers.Count)
        {
            errors.Add($"{prefix}: {transfers.Length} transfers instead of {expected.Transfers.Count}");
        }

        var count = Math.Min(transfers.Length, expected.Transfers.Count);
        for (var transferIndex = 0; transferIndex < count; transferIndex++)
        {
            var expectedTransfer = expected.Transfers[transferIndex];
            var actualTransfer = transfers[transferIndex];
            if (actualTransfer.Kind != expectedTransfer.Kind
                || actualTransfer.Address != expectedTransfer.Address
                || actualTransfer.Value != expectedTransfer.Value)
            {
                errors.Add(
                    $"{prefix}: transfer {transferIndex} is "
                    + $"{actualTransfer.Kind} {actualTransfer.Address:X4}={actualTransfer.Value:X2} instead of "
                    + $"{expectedTransfer.Kind} {expectedTransfer.Address:X4}={expectedTransfer.Value:X2}");
            }
        }
    }

    private static void CompareState(GoldenTraceExpected expected, GoldenTraceRun run, List<string> errors)
    {
        if (run.State.D != expected.D)
        {
            errors.Add($"D is {run.State.D:X2} instead of {expected.D:X2}");
        }

        if (expected.DF is { } df && run.State.DF != df)
        {
            errors.Add($"DF is {run.State.DF} instead of {df}");
        }

        if (expected.Q is { } q && run.State.Q != q)
        {
            errors.Add($"Q is {run.State.Q} instead of {q}");
        }

        if (expected.IE is { } ie && run.State.IE != ie)
        {
            errors.Add($"IE is {run.State.IE} instead of {ie}");
        }

        if (expected.X is { } x && run.State.X != x)
        {
            errors.Add($"X is {run.State.X:X} instead of {x:X}");
        }

        if (expected.P is { } p && run.State.P != p)
        {
            errors.Add($"P is {run.State.P:X} instead of {p:X}");
        }

        if (run.State.Registers[0] != expected.R0)
        {
            errors.Add($"R0 is {run.State.Registers[0]:X4} instead of {expected.R0:X4}");
        }

        foreach (var register in expected.Registers ?? new SortedDictionary<int, ushort>())
        {
            if (run.State.Registers[register.Key] != register.Value)
            {
                errors.Add(
                    $"R{register.Key:X} is {run.State.Registers[register.Key]:X4} instead of {register.Value:X4}");
            }
        }

        if (run.State.TotalClocks != expected.TotalClocks)
        {
            errors.Add($"total clocks are {run.State.TotalClocks} instead of {expected.TotalClocks}");
        }

        if (run.State.IsIdle != expected.Idle)
        {
            errors.Add($"idle is {run.State.IsIdle} instead of {expected.Idle}");
        }

        foreach (var cell in expected.Memory ?? [])
        {
            var value = run.Memory.Read(cell.Address);
            if (value != cell.Value)
            {
                errors.Add($"M[{cell.Address:X4}] is {value:X2} instead of {cell.Value:X2}");
            }
        }

        foreach (var port in expected.Io ?? new SortedDictionary<byte, byte>())
        {
            var value = run.Ports.TryGetValue(port.Key, out var observed) ? observed : (byte)0;
            if (value != port.Value)
            {
                errors.Add($"port {port.Key:X} is {value:X2} instead of {port.Value:X2}");
            }
        }
    }

    private static string FixturePath(string name) => Path.Combine(FixtureDirectory, $"{name}.json");

    private sealed class FixtureIoBus : IPortBus
    {
        private readonly byte[] ports = new byte[256];

        public FixtureIoBus(IReadOnlyDictionary<byte, byte> inputs)
        {
            foreach (var input in inputs)
            {
                ports[input.Key] = input.Value;
            }
        }

        public byte In(ushort port) => ports[port];

        public void Out(ushort port, byte value) => ports[port] = value;

        public Dictionary<byte, byte> Snapshot() =>
            Enumerable.Range(1, 7).ToDictionary(port => (byte)port, port => ports[port]);
    }
}
