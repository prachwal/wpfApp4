using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>Checks the local, single-profile JSON files produced by tools/profile-verify.</summary>
public sealed class PcProfileVerificationService(string directory) : IProfileVerificationService
{
    private static readonly string[] Supported = ["ibm-pc-5160", "ibm-ps2-30", "ibm-pc-5170"];
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public ProfileVerification Inspect(ConfigurationCatalog catalog, MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(configuration);
        if (catalog.MachineId != "pc") return new("unsupported");

        MachineConfiguration? preset = catalog.Presets.FirstOrDefault(p =>
            Supported.Contains(p.Id, StringComparer.Ordinal) && SameHardware(p, configuration));
        if (preset is null) return new("unmatched");

        string path = Path.Combine(directory, preset.Id + ".json");
        try
        {
            if (!File.Exists(path)) return new("no-report", preset.Id);
            if (new FileInfo(path).Length > 65536) return new("incomplete", preset.Id);
            Report? report = JsonSerializer.Deserialize<Report>(File.ReadAllText(path), Options);
            PcMapping mapping = PcHardwareMapper.Map(catalog, preset);
            int ram = mapping.Xt?.RamKb ?? mapping.At!.RamBytes / 1024;
            int bus = mapping.Cpu == "8088" ? 8 : 16;
            string timing = (mapping.Xt?.ExactTiming ?? mapping.At!.ExactTiming) ? "exact" : "fast";
            if (report is null || report.Id != preset.Id || report.Board != mapping.Board.Key ||
                report.Cpu != mapping.Cpu || report.ClockHz != mapping.ClockHz || report.RamKb != ram ||
                report.BusBits != bus || report.Timing != timing ||
                report.ConfigurationSha256 != PcProfileFingerprint.Compute(preset) ||
                report.L0 != "pass" || report.L2 != "pass" ||
                report.Benchmarks is not { Length: 2 } benchmarks ||
                !HasBenchmark(benchmarks, "Dhrystone") || !HasBenchmark(benchmarks, "Landmark") ||
                report.Inputs is null || !ValidHash(report.Inputs.BiosSha256) ||
                !ValidHash(report.Inputs.VideoSha256) || !ValidHash(report.Inputs.FloppySha256))
                return new("incomplete", preset.Id);
            return new("verified", preset.Id, report.Timing);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or PcMappingException)
        {
            return new("incomplete", preset.Id);
        }
    }

    private static bool SameHardware(MachineConfiguration preset, MachineConfiguration configuration)
    {
        MachineConfiguration normalized = configuration with
        {
            Id = preset.Id, Name = preset.Name, BuiltIn = preset.BuiltIn, Schema = preset.Schema
        };
        return JsonNode.DeepEquals(JsonNode.Parse(ConfigurationFile.Serialize(preset)),
            JsonNode.Parse(ConfigurationFile.Serialize(normalized)));
    }

    private static bool HasBenchmark(Benchmark[] benchmarks, string name) =>
        benchmarks.Count(b => b is not null && b.Name == name && !string.IsNullOrWhiteSpace(b.Result) &&
            double.IsFinite(b.Score) && b.Score > 0) == 1;

    private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private sealed record Report(string? Id, string? Timing, string? L0, string? Board, string? Cpu, int BusBits,
        long ClockHz, int RamKb, string? L2, Benchmark[]? Benchmarks, Inputs? Inputs, string? ConfigurationSha256);
    private sealed record Benchmark(string? Name, string? Result, double Score);
    private sealed record Inputs(string? BiosSha256, string? VideoSha256, string? FloppySha256);
}
