using System.IO;
using Microsoft.Extensions.Configuration;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class ConfiguredRomPathsTests
{
    [Fact]
    public void ExistingOverrideWinsAndMissingOverrideFallsBack()
    {
        string directory = Directory.CreateTempSubdirectory("wpf-rom-paths-").FullName;
        string rom = Path.Combine(directory, "custom.rom");
        try
        {
            File.WriteAllBytes(rom, [1]);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Emulation:RomDirectory"] = directory,
                ["Emulation:Apple1MonitorRomPath"] = "custom.rom"
            }).Build();
            var finder = ConfiguredRomPaths.CreateFinder(configuration,
                new Dictionary<string, string> { ["monitor.rom"] = "Apple1MonitorRomPath" }, _ => "local.rom");
            Assert.Equal(rom, finder("monitor.rom"));
            Assert.Equal("local.rom", finder("other.rom"));
            File.Delete(rom);
            Assert.Equal("local.rom", finder("monitor.rom"));
        }
        finally
        {
            File.Delete(rom);
            Directory.Delete(directory);
        }
    }
}
