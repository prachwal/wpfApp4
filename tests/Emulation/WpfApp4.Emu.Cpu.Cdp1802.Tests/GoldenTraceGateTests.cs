using System.Text.Json;
using System.Text.Json.Nodes;

namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Gate that every golden-trace fixture keeps its metadata contract.</summary>
public sealed class GoldenTraceGateTests
{
    [Fact]
    public void Every_fixture_is_valid()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "fixtures");
        var fixtures = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories);
        Assert.NotEmpty(fixtures);

        foreach (var path in fixtures)
        {
            var errors = GoldenTraceFixtureValidator.Validate(File.ReadAllText(path));
            Assert.True(errors.Count == 0, $"{Path.GetFileName(path)}: {string.Join("; ", errors)}");
        }
    }

    [Theory]
    [InlineData("\"version\": 1,", "", "missing version")]
    [InlineData("\"kind\": \"hand-authored\",", "", "missing source.kind")]
    [InlineData("\"model\": \"CDP1802\",", "\"model\": \"OTHER\",", "model must be")]
    [InlineData("\"profile\": \"cdp1802-hardware/9T\",", "\"profile\": \"other/8T\",", "not a documented Embersail profile")]
    [InlineData("\"expected\": {", "\"expected\": 5, \"ignored\": {", "expected must be an object")]
    [InlineData("\"totalClocks\": 57", "\"totalClocks\": 99", "does not match")]
    [InlineData("\"expectedCycles\": [", "\"expectedCycles\": [], \"ignored\": [", "must not be empty")]
    public void Invalid_fixture_is_rejected(string fragment, string replacement, string message)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "minimal-ldi-str-idl.json"));
        Assert.Contains(fragment, json, StringComparison.Ordinal);
        var broken = json.Replace(fragment, replacement, StringComparison.Ordinal);

        var errors = GoldenTraceFixtureValidator.Validate(broken);

        Assert.Contains(errors, error => error.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Malformed_json_is_rejected()
    {
        Assert.NotEmpty(GoldenTraceFixtureValidator.Validate("{ not json"));
    }

    [Fact]
    public void Non_monotonic_clock_progression_is_rejected()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "minimal-ldi-str-idl.json"));
        var document = JsonDocument.Parse(json);
        var firstAfter = document.RootElement.GetProperty("expectedCycles")[1]
            .GetProperty("clocksAfter").GetInt64();
        var broken = json.Replace($"\"clocksBefore\": 9", $"\"clocksBefore\": {firstAfter + 1}", StringComparison.Ordinal);

        var errors = GoldenTraceFixtureValidator.Validate(broken);

        Assert.Contains(errors, error => error.Contains("clocksBefore", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_trust_or_reference_is_rejected()
    {
        var root = LoadMinimal();

        root["source"]!.AsObject().Remove("trust");

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("source.trust", StringComparison.Ordinal));
    }

    [Fact]
    public void An_external_fixture_requires_revision_and_license()
    {
        var root = LoadMinimal();
        root["source"]!["kind"] = "external";

        var errors = GoldenTraceFixtureValidator.Validate(root.ToJsonString());

        Assert.Contains(errors, error => error.Contains("source.revision", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("source.license", StringComparison.Ordinal));
    }

    [Fact]
    public void An_external_fixture_with_revision_and_license_is_accepted()
    {
        var root = LoadMinimal();
        root["source"]!["kind"] = "external";
        root["source"]!["revision"] = "FN1441 Rev. 3.00";
        root["source"]!["license"] = "Test fixture derived from the public datasheet tables.";

        Assert.Empty(GoldenTraceFixtureValidator.Validate(root.ToJsonString()));
    }

    [Fact]
    public void Expected_io_requires_a_program_port_bus()
    {
        var root = LoadMinimal();
        root["expected"]!["io"] = new JsonObject { ["1"] = "00" };

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("program.io", StringComparison.Ordinal));
    }

    [Fact]
    public void A_trace_truncated_before_idle_is_rejected()
    {
        var root = JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "alu-branch-skip.json")))!.AsObject();
        var cycles = root["expectedCycles"]!.AsArray();
        var last = cycles[^1]!.AsObject();
        cycles.RemoveAt(cycles.Count - 1);
        root["expected"]!["totalClocks"] = last["clocksBefore"]!.GetValue<long>();
        root["expected"]!["idle"] = false;

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("IDL", StringComparison.Ordinal));
    }

    [Fact]
    public void Unknown_keys_are_rejected()
    {
        var root = LoadMinimal();
        root["program"]!["segments"] = new JsonArray();

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("unknown program.segments", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_transfer_kind_is_rejected()
    {
        var root = LoadMinimal();
        root["expectedCycles"]![1]!["transfers"]![0]!["kind"] = "Dma";

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("kind", StringComparison.Ordinal));
    }

    [Fact]
    public void A_non_default_init_profile_requires_an_explicit_note()
    {
        var root = JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "minimal-ldi-str-idl-8t.json")))!.AsObject();

        root["source"]!.AsObject().Remove("profileNote");

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("profileNote", StringComparison.Ordinal));
    }

    [Fact]
    public void Init_duration_must_match_the_declared_profile()
    {
        var root = JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "minimal-ldi-str-idl-8t.json")))!.AsObject();
        root["profile"] = "cdp1802-hardware/9T";

        Assert.Contains(
            GoldenTraceFixtureValidator.Validate(root.ToJsonString()),
            error => error.Contains("INIT takes", StringComparison.Ordinal));
    }

    private static JsonObject LoadMinimal() =>
        JsonNode.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "minimal-ldi-str-idl.json")))!.AsObject();
}
