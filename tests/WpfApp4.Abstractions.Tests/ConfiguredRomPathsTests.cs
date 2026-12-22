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
        string folder = Path.Combine(directory, "machine");
        string catalogRom = Path.Combine(folder, "monitor.rom");
        try
        {
            File.WriteAllBytes(rom, [1]);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(catalogRom, [2]);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Emulation:RomDirectory"] = directory,
                ["Emulation:Apple1MonitorRomPath"] = "custom.rom"
            }).Build();
            var finder = ConfiguredRomPaths.CreateFinder(configuration,
                new Dictionary<string, string> { ["monitor.rom"] = "Apple1MonitorRomPath" }, _ => "local.rom", "machine");
            Assert.Equal(rom, finder("monitor.rom"));
            Assert.Equal("local.rom", finder("other.rom"));
            File.Delete(rom);
            Assert.Equal(catalogRom, finder("monitor.rom"));
            File.Delete(catalogRom);
            Assert.Equal("local.rom", finder("monitor.rom"));
        }
        finally
        {
            File.Delete(rom);
            File.Delete(catalogRom);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            Directory.Delete(directory);
        }
    }
}
