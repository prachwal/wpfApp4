using System.Diagnostics;
using System.IO;
using System.Text.Json;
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

/// <summary>Guards docs/emulation/machine-capabilities-checklist.json against drifting from the emulator modules.</summary>
public sealed class EmulationChecklistTests
{
    private static ServiceProvider BuildEmulatorProvider()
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

    [Fact]
    public void Checklist_MachinesAndProfileIds_MatchLoadedEmulatorModules()
    {
        using ServiceProvider provider = BuildEmulatorProvider();
        Dictionary<string, string> actual = provider.GetServices<IEmulatorRuntimeController>().ToDictionary(
            c => c.MachineId,
            c => Join(Assert.IsAssignableFrom<IEmulatorProfileSelector>(c).AvailableProfileIds));

        using JsonDocument checklist = JsonDocument.Parse(File.ReadAllText(FindChecklist()));
        Dictionary<string, string> documented = checklist.RootElement.GetProperty("machines").EnumerateArray().ToDictionary(
            m => m.GetProperty("machineId").GetString()!,
            m => Join(m.GetProperty("models").EnumerateArray().Select(p => p.GetString()!)));

        // One "machine: ids" line per machine so a failure shows exactly what to fix.
        Assert.Equal(Describe(actual), Describe(documented));
    }

    [Fact]
    public void Checklist_JoystickStatusAndCartridgeFormats_MatchMcpContracts()
    {
        using ServiceProvider provider = BuildEmulatorProvider();
        using JsonDocument checklist = JsonDocument.Parse(File.ReadAllText(FindChecklist()));
        Dictionary<string, JsonElement> documented = checklist.RootElement.GetProperty("machines").EnumerateArray()
            .ToDictionary(m => m.GetProperty("machineId").GetString()!);

        foreach (IEmulatorRuntimeController emulator in provider.GetServices<IEmulatorRuntimeController>())
        {
            JsonElement machine = documented[emulator.MachineId];
            bool joystick = machine.GetProperty("checklist").GetProperty("gamepadJoystickMapping").GetString() == "implemented";
            bool cartridge = machine.GetProperty("mediaFormats").EnumerateArray()
                .Any(f => f.GetString() is ".crt" or ".car" or ".rom" or ".md" or ".gen" or ".gb" or ".gbc" or ".nes");

            Assert.Equal((emulator.MachineId, joystick), (emulator.MachineId, emulator is IEmulatorJoystickController));
            Assert.Equal((emulator.MachineId, cartridge), (emulator.MachineId, emulator is IEmulatorCartridgeController));
            Assert.True(emulator is IEmulatorSpeedController, $"{emulator.MachineId} must expose speed to MCP.");
        }
    }

    [Fact]
    public async Task Checklist_PassesScriptValidation()
    {
        string repository = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(FindChecklist())!, "..", ".."));
        ProcessStartInfo start = new("pwsh") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[] { "-NoProfile", "-File", Path.Combine(repository, "scripts", "emulation-checklist.ps1"), "validate" })
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.True(process.ExitCode == 0, output + await errors);
    }

    private static string Join(IEnumerable<string> ids) => string.Join(", ", ids.Order(StringComparer.Ordinal));

    private static string Describe(Dictionary<string, string> machines) =>
        string.Join('\n', machines.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => $"{m.Key}: {m.Value}"));

    private static string FindChecklist()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WpfApp4.slnx")))
            {
                return Path.Combine(dir.FullName, "docs", "emulation", "machine-capabilities-checklist.json");
            }
        }

        throw new FileNotFoundException("WpfApp4.slnx not found above the test output directory.");
    }
}
