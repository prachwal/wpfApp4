using System.Xml.Linq;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Configuration.Tests;

/// <summary>Wbudowane presety PC: zgodne z walidatorem, z nazwą w resx i stabilne przy zapisie i odczycie.</summary>
public sealed class PcPresetTests
{
    [Fact]
    public void EveryPreset_IsValidWithoutIssues()
    {
        Assert.Equal(21, PcPresets.All.Count);

        foreach (var preset in PcPresets.All)
        {
            var catalog = PcCatalogs.All.First(item => item.Boards.Any(board => board.Key == preset.BoardKey));
            var issues = new ConfigurationValidator(catalog).Validate(preset).Issues;

            Assert.True(issues.Count == 0, $"{preset.Id}: " + string.Join(", ", issues.Select(issue => issue.Code)));
        }
    }

    [Fact]
    public void EveryPreset_HasResxName()
    {
        string resources = Path.Combine(FindRepository(), "src", "WpfApp4", "Resources");
        foreach (string file in new[] { "Strings.resx", "Strings.pl.resx" })
        {
            HashSet<string> defined = XDocument.Load(Path.Combine(resources, file)).Descendants("data")
                .Select(data => (string?)data.Attribute("name")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            Assert.Empty(PcPresets.All.Select(preset => "PcPreset_" + preset.Id).Where(key => !defined.Contains(key)).Select(key => $"{file}: {key}"));
        }
    }

    [Fact]
    public void Preset5160_RoundTripsUnchanged()
    {
        var preset = PcPresets.All.Single(item => item.Id == "ibm-pc-5160");

        var text = ConfigurationFile.Serialize(preset);
        var parsed = ConfigurationFile.Parse(text);

        Assert.Equal(preset.Components.Count, parsed.Components.Count);
        Assert.Equal(text, ConfigurationFile.Serialize(parsed));
    }

    private static string FindRepository()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WpfApp4.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new FileNotFoundException("WpfApp4.slnx not found above the test output directory.");
    }
}
