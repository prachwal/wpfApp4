using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcProfileVerificationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("wpfapp4-verification-test-");
    private readonly ConfigurationCatalog _catalog = PcModuleConfigurations.Catalog;
    private readonly PcProfileVerificationService _service;

    public PcProfileVerificationTests() => _service = new(_directory.FullName);

    [Theory]
    [InlineData("ibm-pc-5160")]
    [InlineData("ibm-ps2-30")]
    [InlineData("ibm-pc-5170")]
    public void CompleteReport_MatchesOnlyTheSameHardware(string id)
    {
        MachineConfiguration preset = PcPresets.All.Single(p => p.Id == id);
        Assert.Equal("no-report", _service.Inspect(_catalog, preset).State);
        WriteReport(preset);
        Assert.True(_service.Inspect(_catalog, preset with { Id = "my-profile", Name = "My profile" }).IsVerified);
        Assert.Equal("unmatched", _service.Inspect(_catalog, preset.WithNumberParameter(MachineConfiguration.ClockParameter, 123)).State);
    }

    [Theory]
    [InlineData("L0", "fail")]
    [InlineData("L2", "partial")]
    [InlineData("Timing", "unknown")]
    [InlineData("Cpu", "8088")]
    [InlineData("Id", "other")]
    [InlineData("ConfigurationSha256", "stale")]
    public void IncompleteOrMismatchedReport_IsNotVerified(string key, string value)
    {
        MachineConfiguration preset = PcPresets.All.Single(p => p.Id == "ibm-pc-5170");
        WriteReport(preset, report => report[key] = value);
        Assert.Equal("incomplete", _service.Inspect(_catalog, preset).State);
    }

    [Fact]
    public void MissingBenchmarkAndMalformedJson_AreNotVerified()
    {
        MachineConfiguration preset = PcPresets.All.Single(p => p.Id == "ibm-pc-5170");
        WriteReport(preset, report => report["Benchmarks"]!.AsArray().RemoveAt(1));
        Assert.False(_service.Inspect(_catalog, preset).IsVerified);
        File.WriteAllText(Path.Combine(_directory.FullName, preset.Id + ".json"), "{");
        Assert.False(_service.Inspect(_catalog, preset).IsVerified);
    }

    private void WriteReport(MachineConfiguration preset, Action<JsonObject>? edit = null)
    {
        PcMapping mapping = PcHardwareMapper.Map(_catalog, preset);
        string hash = new('a', 64);
        JsonObject report = JsonSerializer.SerializeToNode(new
        {
            preset.Id, Timing = (mapping.Xt?.ExactTiming ?? mapping.At!.ExactTiming) ? "exact" : "fast", L0 = "pass", Board = mapping.Board.Key, mapping.Cpu,
            BusBits = mapping.Cpu == "8088" ? 8 : 16, mapping.ClockHz,
            RamKb = mapping.Xt?.RamKb ?? mapping.At!.RamBytes / 1024, L2 = "pass",
            ConfigurationSha256 = PcProfileFingerprint.Compute(preset),
            Benchmarks = new[] { new { Name = "Dhrystone", Result = "DHRY", Score = 1.0 }, new { Name = "Landmark", Result = "CPU Clock", Score = 1.0 } },
            Inputs = new { BiosSha256 = hash, VideoSha256 = hash, FloppySha256 = hash }
        })!.AsObject();
        edit?.Invoke(report);
        File.WriteAllText(Path.Combine(_directory.FullName, preset.Id + ".json"), report.ToJsonString());
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
