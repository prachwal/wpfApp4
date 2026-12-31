using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Services.Modules;
using Xunit;

namespace WpfApp4.Tests;

/// <summary>Keeps the declarative expansion catalog (<see cref="ExpansionInfo"/> from each module) in step with the live machines.</summary>
public sealed class ExpansionCatalogTests
{
    private static ServiceProvider BuildProvider()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true"
            })
            .Build();
        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);

        ServiceCollection services = new();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IUserSettingsService, JsonUserSettingsService>();
        services.AddSingleton(Options.Create(new AppOptions()));
        services.AddLogging();
        foreach (IAppModule module in catalog.LoadedModules)
        {
            module.RegisterServices(services, configuration);
        }

        return services.BuildServiceProvider();
    }

    private static ILookup<string, ExpansionInfo> Catalog(IServiceProvider provider) =>
        provider.GetServices<ExpansionInfo>().ToLookup(info => info.MachineId, StringComparer.Ordinal);

    [Fact]
    public void Catalog_MatchesLiveExpansions()
    {
        using ServiceProvider provider = BuildProvider();
        ILookup<string, ExpansionInfo> catalog = Catalog(provider);
        Dictionary<string, string> live = [];
        foreach (IEmulatorRuntimeController emulator in provider.GetServices<IEmulatorRuntimeController>())
        {
            // Machines without declared devices are not part of the catalog yet.
            if (!catalog.Contains(emulator.MachineId)) continue;
            IEmulatorExpansionController expansions = Assert.IsAssignableFrom<IEmulatorExpansionController>(emulator);
            // CoCo/Dragon 32 split their expansions by active profile; verify both profiles together.
            if (emulator is IEmulatorProfileSelector profiles && emulator.MachineId == "coco")
            {
                string original = profiles.SelectedProfileId;
                HashSet<string> ids = [];
                foreach (string profile in profiles.AvailableProfileIds)
                {
                    profiles.SelectProfile(profile);
                    foreach (EmulatorExpansion e in expansions.Expansions) ids.Add(e.Id);
                }
                profiles.SelectProfile(original);
                live[emulator.MachineId] = Join(ids);
                continue;
            }
            live[emulator.MachineId] = Join(expansions.Expansions.Select(e => e.Id));
        }

        Dictionary<string, string> documented = catalog.ToDictionary(
            group => group.Key,
            group => Join(group.Select(info => info.Id)),
            StringComparer.Ordinal);

        // One "machine: ids" line per machine so a failure shows exactly what to fix.
        Assert.Equal(Describe(documented), Describe(live));
    }

    [Fact]
    public void Catalog_CopyIdsMatchScope()
    {
        using ServiceProvider provider = BuildProvider();
        ILookup<string, ExpansionInfo> catalog = Catalog(provider);
        foreach (IEmulatorRuntimeController emulator in provider.GetServices<IEmulatorRuntimeController>())
        {
            if (!catalog.Contains(emulator.MachineId)) continue;
            IEmulatorCopyExpansions copies = Assert.IsAssignableFrom<IEmulatorCopyExpansions>(emulator);
            string[] expected = [.. catalog[emulator.MachineId].Where(i => i.Scope == ExpansionScope.Copy).Select(i => i.Id).Order(StringComparer.Ordinal)];
            if (emulator is IEmulatorProfileSelector profiles && emulator.MachineId == "coco")
            {
                string original = profiles.SelectedProfileId;
                HashSet<string> actualIds = [];
                foreach (string profile in profiles.AvailableProfileIds)
                {
                    profiles.SelectProfile(profile);
                    foreach (string id in copies.CopyExpansionIds) actualIds.Add(id);
                }
                profiles.SelectProfile(original);
                Assert.Equal(expected, actualIds.Order(StringComparer.Ordinal));
                continue;
            }
            Assert.Equal(expected, copies.CopyExpansionIds.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Catalog_IdsAreUniqueAndKebabCase()
    {
        using ServiceProvider provider = BuildProvider();
        List<ExpansionInfo> all = [.. provider.GetServices<ExpansionInfo>()];

        Assert.NotEmpty(all);
        Assert.All(all, info => Assert.Matches(new Regex("^[a-z0-9-]+$"), info.Id));
        Assert.Equal(all.Count, all.Select(info => (info.MachineId, info.Id)).Distinct().Count());
    }

    [Fact]
    public void Catalog_NameKeysExistInBothResx()
    {
        using ServiceProvider provider = BuildProvider();
        string[] nameKeys = [.. provider.GetServices<ExpansionInfo>().Select(i => i.NameKey).OfType<string>()];
        string resources = Path.Combine(FindRepository(), "src", "WpfApp4", "Resources");

        foreach (string file in new[] { "Strings.resx", "Strings.pl.resx" })
        {
            HashSet<string> keys = XDocument.Load(Path.Combine(resources, file)).Descendants("data")
                .Select(d => (string?)d.Attribute("name")).OfType<string>().ToHashSet(StringComparer.Ordinal);
            Assert.Empty(nameKeys.Where(key => !keys.Contains(key)).Select(key => $"{file}: {key}"));
        }
    }

    private static string Join(IEnumerable<string> ids) => string.Join(", ", ids.Order(StringComparer.Ordinal));

    private static string Describe(Dictionary<string, string> machines) =>
        string.Join('\n', machines.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => $"{m.Key}: {m.Value}"));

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
