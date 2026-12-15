using System.Text.Json.Nodes;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Golden-trace suite replaying every fixture cycle by cycle.</summary>
public sealed class GoldenTraceTests
{
    /// <summary>Gets the fixture names used by the theory.</summary>
    public static IEnumerable<object[]> Fixtures =>
        GoldenTraceHarness.FixtureNames.Select(name => new object[] { name });

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_replays_every_cycle_transfer_and_final_state(string name)
    {
        var fixture = GoldenTraceHarness.Load(name);

        GoldenTraceHarness.AssertMatches(fixture);
    }

    [Fact]
    public void Fixture_inventory_matches_the_declared_set()
    {
        var onDisk = Directory.GetFiles(GoldenTraceHarness.FixtureDirectory, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            GoldenTraceHarness.FixtureNames.Order(StringComparer.Ordinal).ToArray(),
            onDisk);
    }

    [Fact]
    public void Eight_clock_profile_differs_only_in_the_init_cycle()
    {
        var hardware = GoldenTraceHarness.Load("minimal-ldi-str-idl");
        var compatibility = GoldenTraceHarness.Load("minimal-ldi-str-idl-8t");

        var hardwareRun = GoldenTraceHarness.Run(hardware);
        var compatibilityRun = GoldenTraceHarness.Run(compatibility);

        GoldenTraceHarness.AssertMatches(hardware, hardwareRun);
        GoldenTraceHarness.AssertMatches(compatibility, compatibilityRun);
        Assert.Equal(hardware.Expected.TotalClocks - 1, compatibility.Expected.TotalClocks);
        Assert.Equal(hardwareRun.Trace.Entries.Length, compatibilityRun.Trace.Entries.Length);
        var expectedEntries = hardwareRun.Trace.Entries.ToArray();
        var actualEntries = compatibilityRun.Trace.Entries.ToArray();
        for (var index = 1; index < expectedEntries.Length; index++)
        {
            Assert.Equal(expectedEntries[index].Status, actualEntries[index].Status);
            Assert.Equal(expectedEntries[index].Cycle, actualEntries[index].Cycle);
            Assert.Equal(expectedEntries[index].Opcode, actualEntries[index].Opcode);
            Assert.Equal(expectedEntries[index].Transfers.ToArray(), actualEntries[index].Transfers.ToArray());
            Assert.Equal(expectedEntries[index].ClocksBefore - 1, actualEntries[index].ClocksBefore);
            Assert.Equal(expectedEntries[index].ClocksAfter - 1, actualEntries[index].ClocksAfter);
        }
    }

    [Fact]
    public void Trace_from_another_init_profile_is_not_silently_accepted()
    {
        var hardware = GoldenTraceHarness.Load("minimal-ldi-str-idl");
        var compatibility = GoldenTraceHarness.Load("minimal-ldi-str-idl-8t");

        var errors = GoldenTraceHarness.Compare(hardware, GoldenTraceHarness.Run(compatibility));

        Assert.Contains(errors, error => error.Contains("profile", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("clocks", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_expected_opcode_is_detected()
    {
        var fixture = Mutate("minimal-ldi-str-idl", root => root["expectedCycles"]![2]!["opcode"] = "F9");

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("opcode", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_cycle_clock_is_detected()
    {
        var fixture = Mutate("minimal-ldi-str-idl", root =>
        {
            var cycles = root["expectedCycles"]!.AsArray();
            var second = cycles[2]!.AsObject();
            second["status"] = "Paused";
            second["clocksAfter"] = second["clocksBefore"]!.GetValue<long>();
            for (var index = 3; index < cycles.Count; index++)
            {
                var cycle = cycles[index]!.AsObject();
                cycle["clocksBefore"] = cycle["clocksBefore"]!.GetValue<long>() - 8;
                cycle["clocksAfter"] = cycle["clocksAfter"]!.GetValue<long>() - 8;
            }

            root["expected"]!["totalClocks"] = 49;
        });

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("clocks", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_transfer_value_is_detected()
    {
        var fixture = Mutate("minimal-ldi-str-idl", root => root["expectedCycles"]![4]!["transfers"]![0]!["value"] = "43");

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("transfer", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_stage_is_detected()
    {
        var fixture = Mutate("alu-branch-skip", root =>
        {
            var secondStage = root["expectedCycles"]!.AsArray()
                .Select(node => node!.AsObject())
                .First(cycle => cycle["stage"]!.GetValue<string>() == "1");
            secondStage["stage"] = "0";
        });

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("stage", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_port_state_is_detected()
    {
        var fixture = Mutate("io-inp-out", root => root["expected"]!["io"]!["1"] = "98");

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("port 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_transfer_is_detected()
    {
        var fixture = Mutate("minimal-ldi-str-idl", root => root["expectedCycles"]![2]!["transfers"] = new JsonArray());

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("transfers", StringComparison.Ordinal));
    }

    [Fact]
    public void Changed_final_register_and_memory_are_detected()
    {
        var fixture = Mutate("minimal-ldi-str-idl", root =>
        {
            root["expected"]!["d"] = "41";
            root["expected"]!["memory"]!["value"] = "41";
        });

        var errors = GoldenTraceHarness.Compare(fixture, GoldenTraceHarness.Run(fixture));

        Assert.Contains(errors, error => error.Contains("D is", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("M[0100]", StringComparison.Ordinal));
    }

    private static GoldenTraceFixture Mutate(string name, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(GoldenTraceHarness.ReadFixture(name))!.AsObject();
        mutate(root);
        var errors = new List<string>();
        var fixture = GoldenTraceFixture.Parse(root.ToJsonString(), errors);
        Assert.True(fixture is not null && errors.Count == 0, string.Join("; ", errors));
        return fixture!;
    }
}
