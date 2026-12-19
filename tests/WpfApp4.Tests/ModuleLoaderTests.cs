using System.IO;
using System.Reflection;
using System.Runtime.Loader;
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

public sealed class ModuleLoaderTests : IDisposable
{
    private static readonly (string Id, string Name, string RelativeAssemblyPath, int Order, string? NavLabelKey, string? Glyph, string? ViewModelFullName, string? ResourcePackUri, string? CommandId)[] ExpectedModules =
    [
        ("home", "Home", @"WpfApp4.Modules.Home\WpfApp4.Modules.Home.dll", 0, "Nav_Home", "\uE80F", "WpfApp4.ViewModels.HomeViewModel", "pack://application:,,,/WpfApp4.Modules.Home;component/Views/HomeTemplates.xaml", "nav.home"),
        ("workspace", "Workspace", @"WpfApp4.Modules.Workspace\WpfApp4.Modules.Workspace.dll", 10, null, null, "WpfApp4.ViewModels.WorkspaceViewModel", "pack://application:,,,/WpfApp4.Modules.Workspace;component/Views/WorkspaceTemplates.xaml", "nav.workspace"),
        ("diagnostics", "Diagnostics", @"WpfApp4.Modules.Diagnostics\WpfApp4.Modules.Diagnostics.dll", 50, "Nav_Diagnostics", "\uE9D9", "WpfApp4.ViewModels.DiagnosticsViewModel", "pack://application:,,,/WpfApp4.Modules.Diagnostics;component/Views/DiagnosticsTemplates.xaml", "nav.diagnostics"),
        ("emulator", "Commodore 64", @"WpfApp4.Modules.Emulator\WpfApp4.Modules.Emulator.dll", 55, "Nav_Emulator", "\uE765", "WpfApp4.ViewModels.EmulatorViewModel", "pack://application:,,,/WpfApp4.Modules.Emulator;component/Views/EmulatorTemplates.xaml", "nav.emulator"),
        ("amstrad", "Amstrad CPC", @"WpfApp4.Modules.Amstrad\WpfApp4.Modules.Amstrad.dll", 58, "Nav_Amstrad", "\uE7F4", "WpfApp4.ViewModels.AmstradViewModel", "pack://application:,,,/WpfApp4.Modules.Amstrad;component/Views/AmstradTemplates.xaml", "nav.amstrad"),
        ("msx", "MSX", @"WpfApp4.Modules.Msx\WpfApp4.Modules.Msx.dll", 59, "Nav_Msx", "\uE7F4", "WpfApp4.ViewModels.MsxViewModel", "pack://application:,,,/WpfApp4.Modules.Msx;component/Views/MsxTemplates.xaml", "nav.msx"),
        ("msx2", "MSX2", @"WpfApp4.Modules.Msx2\WpfApp4.Modules.Msx2.dll", 59, "Nav_Msx2", "\uE7F4", "WpfApp4.ViewModels.MsxViewModel", "pack://application:,,,/WpfApp4.Modules.Msx2;component/Views/MsxTemplates.xaml", "nav.msx2"),
        ("raster-display", "Raster Display", @"WpfApp4.Modules.RasterDisplay\WpfApp4.Modules.RasterDisplay.dll", 60, null, null, "WpfApp4.ViewModels.RasterDisplayViewModel", "pack://application:,,,/WpfApp4.Modules.RasterDisplay;component/Views/RasterDisplayTemplates.xaml", "nav.raster-display"),
        ("zxspectrum", "ZX Spectrum", @"WpfApp4.Modules.ZxSpectrum\WpfApp4.Modules.ZxSpectrum.dll", 60, "Nav_ZxSpectrum", "\uE7F4", "WpfApp4.ViewModels.ZxSpectrumViewModel", "pack://application:,,,/WpfApp4.Modules.ZxSpectrum;component/Resources/ZxSpectrumTemplates.xaml", "nav.zxspectrum"),
        ("kaypro", "Kaypro II / 4", @"WpfApp4.Modules.Kaypro\WpfApp4.Modules.Kaypro.dll", 61, "Nav_Kaypro", "\uE7F8", "WpfApp4.ViewModels.KayproViewModel", "pack://application:,,,/WpfApp4.Modules.Kaypro;component/Resources/KayproTemplates.xaml", "nav.kaypro"),
        ("zx80", "Sinclair ZX80", @"WpfApp4.Modules.Zx80\WpfApp4.Modules.Zx80.dll", 61, "Nav_Zx80", "\uE7F4", "WpfApp4.Modules.Zx80.ViewModels.Zx80ViewModel", "pack://application:,,,/WpfApp4.Modules.Zx80;component/Resources/Zx80Templates.xaml", "nav.zx80"),
        ("atari800", "Atari 800 / 800XL", @"WpfApp4.Modules.Atari800\WpfApp4.Modules.Atari800.dll", 62, "Nav_Atari800", "\uE7F4", "WpfApp4.ViewModels.Atari800ViewModel", "pack://application:,,,/WpfApp4.Modules.Atari800;component/Resources/Atari800Templates.xaml", "nav.atari800"),
        ("zx81", "Sinclair ZX81", @"WpfApp4.Modules.Zx81\WpfApp4.Modules.Zx81.dll", 62, "Nav_Zx81", "\uE7F4", "WpfApp4.Modules.Zx81.ViewModels.Zx81ViewModel", "pack://application:,,,/WpfApp4.Modules.Zx81;component/Resources/Zx81Templates.xaml", "nav.zx81"),
        ("console1802", "CDP1802 Console", @"WpfApp4.Modules.Console1802\WpfApp4.Modules.Console1802.dll", 63, "Nav_Console1802", "\uEEA1", "WpfApp4.ViewModels.Console1802ViewModel", "pack://application:,,,/WpfApp4.Modules.Console1802;component/Resources/Console1802Templates.xaml", "nav.console1802"),
        ("console6502", "6502 Console", @"WpfApp4.Modules.Console6502\WpfApp4.Modules.Console6502.dll", 63, "Nav_Console6502", "\uEEA1", "WpfApp4.ViewModels.Console6502ViewModel", "pack://application:,,,/WpfApp4.Modules.Console6502;component/Resources/Console6502Templates.xaml", "nav.console6502"),
        ("console68000", "68000 Console", @"WpfApp4.Modules.Console68000\WpfApp4.Modules.Console68000.dll", 63, "Nav_Console68000", "\uEEA1", "WpfApp4.ViewModels.Console68000ViewModel", "pack://application:,,,/WpfApp4.Modules.Console68000;component/Resources/Console68000Templates.xaml", "nav.console68000"),
        ("apple1", "Apple I", @"WpfApp4.Modules.Apple1\WpfApp4.Modules.Apple1.dll", 64, "Nav_Apple1", "\uEEA1", "WpfApp4.ViewModels.Apple1ViewModel", "pack://application:,,,/WpfApp4.Modules.Apple1;component/Resources/Apple1Templates.xaml", "nav.apple1"),
        ("apple2", "Apple II", @"WpfApp4.Modules.Apple2\WpfApp4.Modules.Apple2.dll", 64, "Nav_Apple2", "\uE765", "WpfApp4.ViewModels.Apple2ViewModel", "pack://application:,,,/WpfApp4.Modules.Apple2;component/Resources/Apple2Templates.xaml", "nav.apple2"),
        ("atarist", "Atari ST", @"WpfApp4.Modules.AtariSt\WpfApp4.Modules.AtariSt.dll", 64, "Nav_AtariSt", "\uE7FB", "WpfApp4.Modules.AtariSt.AtariStViewModel", "pack://application:,,,/WpfApp4.Modules.AtariSt;component/Resources/AtariStTemplates.xaml", "nav.atarist"),
        ("sinclairql", "Sinclair QL", @"WpfApp4.Modules.SinclairQl\WpfApp4.Modules.SinclairQl.dll", 64, "Nav_SinclairQl", "\uE765", "WpfApp4.Modules.SinclairQl.SinclairQlViewModel", "pack://application:,,,/WpfApp4.Modules.SinclairQl;component/Resources/SinclairQlTemplates.xaml", "nav.sinclairql"),
        ("apple2e", "Apple IIe", @"WpfApp4.Modules.Apple2e\WpfApp4.Modules.Apple2e.dll", 65, "Nav_Apple2e", "\uE765", "WpfApp4.ViewModels.Apple2eViewModel", "pack://application:,,,/WpfApp4.Modules.Apple2e;component/Resources/Apple2eTemplates.xaml", "nav.apple2e"),
        ("cpm", "CP/M", @"WpfApp4.Modules.Cpm\WpfApp4.Modules.Cpm.dll", 65, "Nav_Cpm", "\uE756", "WpfApp4.ViewModels.CpmViewModel", "pack://application:,,,/WpfApp4.Modules.Cpm;component/Resources/CpmTemplates.xaml", "nav.cpm"),
        ("macintosh", "Macintosh Classic", @"WpfApp4.Modules.Macintosh\WpfApp4.Modules.Macintosh.dll", 65, "Nav_Macintosh", "\uE7FB", "WpfApp4.Modules.Macintosh.MacintoshViewModel", "pack://application:,,,/WpfApp4.Modules.Macintosh;component/Resources/MacintoshTemplates.xaml", "nav.macintosh"),
        ("trs80", "TRS-80 Model I", @"WpfApp4.Modules.Trs80\WpfApp4.Modules.Trs80.dll", 66, "Nav_Trs80", "\uE765", "WpfApp4.ViewModels.Trs80ViewModel", "pack://application:,,,/WpfApp4.Modules.Trs80;component/Resources/Trs80Templates.xaml", "nav.trs80"),
        ("megadrive", "Sega Mega Drive", @"WpfApp4.Modules.MegaDrive\WpfApp4.Modules.MegaDrive.dll", 67, "Nav_MegaDrive", "\uE7FC", "WpfApp4.Modules.MegaDrive.MegaDriveViewModel", "pack://application:,,,/WpfApp4.Modules.MegaDrive;component/Resources/MegaDriveTemplates.xaml", "nav.megadrive"),
        ("vic20", "VIC-20", @"WpfApp4.Modules.Vic20\WpfApp4.Modules.Vic20.dll", 67, "Nav_Vic20", "\uE765", "WpfApp4.ViewModels.Vic20ViewModel", "pack://application:,,,/WpfApp4.Modules.Vic20;component/Resources/Vic20Templates.xaml", "nav.vic20"),
        ("applelisa", "Apple Lisa", @"WpfApp4.Modules.AppleLisa\WpfApp4.Modules.AppleLisa.dll", 68, "Nav_AppleLisa", "\uE7FB", "WpfApp4.Modules.AppleLisa.AppleLisaViewModel", "pack://application:,,,/WpfApp4.Modules.AppleLisa;component/Resources/AppleLisaTemplates.xaml", "nav.applelisa"),
        ("plus4", "Commodore Plus/4", @"WpfApp4.Modules.Plus4\WpfApp4.Modules.Plus4.dll", 68, "Nav_Plus4", "\uE765", "WpfApp4.ViewModels.Plus4ViewModel", "pack://application:,,,/WpfApp4.Modules.Plus4;component/Resources/Plus4Templates.xaml", "nav.plus4"),
        ("amiga", "Commodore Amiga 500", @"WpfApp4.Modules.Amiga\WpfApp4.Modules.Amiga.dll", 69, "Nav_Amiga", "\uE7FB", "WpfApp4.Modules.Amiga.AmigaViewModel", "pack://application:,,,/WpfApp4.Modules.Amiga;component/Resources/AmigaTemplates.xaml", "nav.amiga"),
        ("c128", "Commodore 128", @"WpfApp4.Modules.C128\WpfApp4.Modules.C128.dll", 69, "Nav_C128", "\uE765", "WpfApp4.Modules.C128.ViewModels.C128ViewModel", "pack://application:,,,/WpfApp4.Modules.C128;component/Resources/C128Templates.xaml", "nav.c128"),
        ("gameboy", "Nintendo Game Boy", @"WpfApp4.Modules.GameBoy\WpfApp4.Modules.GameBoy.dll", 69, "Nav_GameBoy", "\uE7F7", "WpfApp4.Modules.GameBoy.GameBoyViewModel", "pack://application:,,,/WpfApp4.Modules.GameBoy;component/Resources/GameBoyTemplates.xaml", "nav.gameboy"),
        ("nes", "Nintendo Entertainment System", @"WpfApp4.Modules.Nes\WpfApp4.Modules.Nes.dll", 69, "Nav_Nes", "\uE7FC", "WpfApp4.Modules.Nes.NesViewModel", "pack://application:,,,/WpfApp4.Modules.Nes;component/Resources/NesTemplates.xaml", "nav.nes"),
        ("pet", "Commodore PET", @"WpfApp4.Modules.Pet\WpfApp4.Modules.Pet.dll", 69, "Nav_Pet", "\uE7FB", "WpfApp4.ViewModels.PetViewModel", "pack://application:,,,/WpfApp4.Modules.Pet;component/Resources/PetTemplates.xaml", "nav.pet"),
        ("media", "Media Explorer", @"WpfApp4.Modules.Media\WpfApp4.Modules.Media.dll", 70, "Nav_Media", "\uEDA2", "WpfApp4.ViewModels.MediaViewModel", "pack://application:,,,/WpfApp4.Modules.Media;component/Views/MediaTemplates.xaml", "nav.media"),
        ("terminal", "VT100 Terminal", @"WpfApp4.Modules.Terminal\WpfApp4.Modules.Terminal.dll", 70, null, null, "WpfApp4.Modules.Terminal.ViewModels.TerminalViewModel", "pack://application:,,,/WpfApp4.Modules.Terminal;component/Views/TerminalTemplates.xaml", "nav.terminal"),
        ("x68000", "Sharp X68000", @"WpfApp4.Modules.X68000\WpfApp4.Modules.X68000.dll", 70, "Nav_X68000", "\uE7FB", "WpfApp4.Modules.X68000.X68000ViewModel", "pack://application:,,,/WpfApp4.Modules.X68000;component/Resources/X68000Templates.xaml", "nav.x68000"),
        ("colecovision", "ColecoVision", @"WpfApp4.Modules.ColecoVision\WpfApp4.Modules.ColecoVision.dll", 71, "Nav_ColecoVision", "\uE7FC", "WpfApp4.Modules.ColecoVision.ColecoVisionViewModel", "pack://application:,,,/WpfApp4.Modules.ColecoVision;component/Resources/ColecoVisionTemplates.xaml", "nav.colecovision"),
        ("pc", "IBM PC", @"WpfApp4.Modules.Pc\WpfApp4.Modules.Pc.dll", 71, "Nav_Pc", "\uE7FB", "WpfApp4.ViewModels.PcViewModel", "pack://application:,,,/WpfApp4.Modules.Pc;component/Resources/PcTemplates.xaml", "nav.pc"),
        ("chipdemos", "Chip demos", @"WpfApp4.Modules.ChipDemos\WpfApp4.Modules.ChipDemos.dll", 72, null, null, "WpfApp4.Modules.ChipDemos.ViewModels.ChipDemosViewModel", "pack://application:,,,/WpfApp4.Modules.ChipDemos;component/Views/ChipDemosTemplates.xaml", "nav.chipdemos"),
        ("sg1000", "Sega SG-1000 / SC-3000", @"WpfApp4.Modules.Sg1000\WpfApp4.Modules.Sg1000.dll", 72, "Nav_Sg1000", "\uE7FC", "WpfApp4.Modules.Sg1000.ViewModels.Sg1000ViewModel", "pack://application:,,,/WpfApp4.Modules.Sg1000;component/Resources/Sg1000Templates.xaml", "nav.sg1000"),
        ("atari5200", "Atari 5200", @"WpfApp4.Modules.Atari5200\WpfApp4.Modules.Atari5200.dll", 73, "Nav_Atari5200", "\uE7FC", "WpfApp4.Modules.Atari5200.Atari5200ViewModel", "pack://application:,,,/WpfApp4.Modules.Atari5200;component/Resources/Atari5200Templates.xaml", "nav.atari5200"),
        ("configurator", "Configurator", @"WpfApp4.Modules.Configurator\WpfApp4.Modules.Configurator.dll", 73, null, null, "WpfApp4.Modules.Configurator.ViewModels.ConfiguratorViewModel", "pack://application:,,,/WpfApp4.Modules.Configurator;component/Views/ConfiguratorTemplates.xaml", "nav.configurator"),
        ("cosmacvip", "COSMAC VIP", @"WpfApp4.Modules.CosmacVip\WpfApp4.Modules.CosmacVip.dll", 74, "Nav_CosmacVip", "\uEEA1", "WpfApp4.Modules.CosmacVip.CosmacVipViewModel", "pack://application:,,,/WpfApp4.Modules.CosmacVip;component/Resources/CosmacVipTemplates.xaml", "nav.cosmacvip"),
        ("cpuworkbench", "CPU Workbench", @"WpfApp4.Modules.CpuWorkbench\WpfApp4.Modules.CpuWorkbench.dll", 74, "Nav_CpuWorkbench", "\uE950", "WpfApp4.Modules.CpuWorkbench.CpuWorkbenchViewModel", "pack://application:,,,/WpfApp4.Modules.CpuWorkbench;component/Resources/CpuWorkbenchTemplates.xaml", "nav.cpuworkbench"),
        ("mastersystem", "Sega Master System / Game Gear", @"WpfApp4.Modules.MasterSystem\WpfApp4.Modules.MasterSystem.dll", 75, "Nav_MasterSystem", "\uE7FC", "WpfApp4.Modules.MasterSystem.MasterSystemViewModel", "pack://application:,,,/WpfApp4.Modules.MasterSystem;component/Resources/MasterSystemTemplates.xaml", "nav.mastersystem"),
        ("music", "Music Player", @"WpfApp4.Modules.Music\WpfApp4.Modules.Music.dll", 75, "Nav_Music", "\uE8D6", "WpfApp4.ViewModels.MusicViewModel", "pack://application:,,,/WpfApp4.Modules.Music;component/Views/MusicTemplates.xaml", "nav.music"),
        ("coco", "TRS-80 CoCo / Dragon 32", @"WpfApp4.Modules.CoCo\WpfApp4.Modules.CoCo.dll", 76, "Nav_CoCo", "\uE765", "WpfApp4.Modules.CoCo.CoCoViewModel", "pack://application:,,,/WpfApp4.Modules.CoCo;component/Resources/CoCoTemplates.xaml", "nav.coco"),
        ("svi", "Spectravideo SVI", @"WpfApp4.Modules.Svi\WpfApp4.Modules.Svi.dll", 76, "Nav_Svi", "\uE7FC", "WpfApp4.Modules.Svi.ViewModels.SviViewModel", "pack://application:,,,/WpfApp4.Modules.Svi;component/Resources/SviTemplates.xaml", "nav.svi"),
        ("atom", "Acorn Atom", @"WpfApp4.Modules.Atom\WpfApp4.Modules.Atom.dll", 77, "Nav_Atom", "\uE7FC", "WpfApp4.Modules.Atom.ViewModels.AtomViewModel", "pack://application:,,,/WpfApp4.Modules.Atom;component/Resources/AtomTemplates.xaml", "nav.atom"),
        ("creativision", "VTech CreatiVision", @"WpfApp4.Modules.CreatiVision\WpfApp4.Modules.CreatiVision.dll", 78, "Nav_CreatiVision", "\uE7FC", "WpfApp4.Modules.CreatiVision.ViewModels.CreatiVisionViewModel", "pack://application:,,,/WpfApp4.Modules.CreatiVision;component/Resources/CreatiVisionTemplates.xaml", "nav.creativision"),
        ("sordm5", "Sord M5", @"WpfApp4.Modules.SordM5\WpfApp4.Modules.SordM5.dll", 79, "Nav_SordM5", "\uE7FC", "WpfApp4.Modules.SordM5.ViewModels.SordM5ViewModel", "pack://application:,,,/WpfApp4.Modules.SordM5;component/Resources/SordM5Templates.xaml", "nav.sordm5"),
        ("einstein", "Tatung Einstein", @"WpfApp4.Modules.Einstein\WpfApp4.Modules.Einstein.dll", 80, "Nav_Einstein", "\uE7FC", "WpfApp4.Modules.Einstein.ViewModels.EinsteinViewModel", "pack://application:,,,/WpfApp4.Modules.Einstein;component/Resources/EinsteinTemplates.xaml", "nav.einstein"),
        ("mtx", "Memotech MTX 500 / 512", @"WpfApp4.Modules.Mtx\WpfApp4.Modules.Mtx.dll", 81, "Nav_Mtx", "\uE7FC", "WpfApp4.Modules.Mtx.ViewModels.MtxViewModel", "pack://application:,,,/WpfApp4.Modules.Mtx;component/Resources/MtxTemplates.xaml", "nav.mtx"),
        ("bbcmicro", "Acorn BBC Micro", @"WpfApp4.Modules.BbcMicro\WpfApp4.Modules.BbcMicro.dll", 82, "Nav_BbcMicro", "\uE765", "WpfApp4.Modules.BbcMicro.ViewModels.BbcMicroViewModel", "pack://application:,,,/WpfApp4.Modules.BbcMicro;component/Resources/BbcMicroTemplates.xaml", "nav.bbcmicro"),
        ("oric", "Tangerine Oric", @"WpfApp4.Modules.Oric\WpfApp4.Modules.Oric.dll", 83, "Nav_Oric", "\uE765", "WpfApp4.Modules.Oric.ViewModels.OricViewModel", "pack://application:,,,/WpfApp4.Modules.Oric;component/Resources/OricTemplates.xaml", "nav.oric"),
        ("serial-devices", "RS-232 devices", @"WpfApp4.Modules.SerialDevices\WpfApp4.Modules.SerialDevices.dll", 90, null, null, null, null, null),
        ("settings", "Settings", @"WpfApp4.Modules.Settings\WpfApp4.Modules.Settings.dll", 100, "Nav_Settings", "\uE713", "WpfApp4.ViewModels.SettingsViewModel", "pack://application:,,,/WpfApp4.Modules.Settings;component/Views/SettingsTemplates.xaml", "nav.settings")
    ];

    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4ModuleTests_{Guid.NewGuid():N}");

    // Module resource URIs use pack://, which the running application registers. Without this the result depended on
    // whether another test had touched the scheme first.
    static ModuleLoaderTests() => _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

    [Fact]
    public void NesNavigationLabel_IsAvailableInEnglishAndPolish()
    {
        LocalizationService localization = new();

        localization.SetLanguage("en-US");
        Assert.Equal("Nintendo Entertainment System", localization.GetString("Nav_Nes"));

        localization.SetLanguage("pl-PL");
        Assert.Equal("Nintendo Entertainment System", localization.GetString("Nav_Nes"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private static string GetModuleAssemblyPath(string relativeAssemblyPath)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Modules", relativeAssemblyPath);
        Assert.True(File.Exists(path), $"Expected module DLL at '{path}'.");
        return path;
    }

    private static Dictionary<string, string?> BuildEntriesConfig(bool enableAutoDiscovery, string? disabledModuleId = null)
    {
        Dictionary<string, string?> values = new(StringComparer.Ordinal)
        {
            ["App:Modules:Directory"] = "Modules",
            ["App:Modules:EnableAutoDiscovery"] = enableAutoDiscovery ? "true" : "false"
        };

        for (int i = 0; i < ExpectedModules.Length; i++)
        {
            var spec = ExpectedModules[i];
            bool enabled = !string.Equals(spec.Id, disabledModuleId, StringComparison.OrdinalIgnoreCase);
            values[$"App:Modules:Entries:{i}:Id"] = spec.Id;
            values[$"App:Modules:Entries:{i}:Assembly"] = spec.RelativeAssemblyPath;
            values[$"App:Modules:Entries:{i}:Enabled"] = enabled ? "true" : "false";
        }

        return values;
    }

    [Fact]
    public void ModulesThatShipTheEmulationAbstractions_ResolveTheHostCopy()
    {
        // A module folder with its own copy of WpfApp4.Emu.Abstractions must still share the host's copy: the host's
        // types appear in the public signatures of WpfApp4.Abstractions.
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(BuildEntriesConfig(enableAutoDiscovery: false))
            .Build();

        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);
        Assembly host = typeof(WpfApp4.Emu.Abstractions.Serial.SerialLineSettings).Assembly;

        List<IAppModule> shipping = [];
        foreach (IAppModule module in catalog.LoadedModules)
        {
            LoadedModuleInfo info = Assert.Single(catalog.Entries, e => e.Id == module.Id);
            string folder = Path.GetDirectoryName(info.AssemblyPath)!;
            if (File.Exists(Path.Combine(folder, "WpfApp4.Emu.Abstractions.dll"))) shipping.Add(module);
        }

        Assert.Contains(shipping, m => m.Id == "plus4");
        Assert.Contains(shipping, m => m.Id == "pet");
        Assert.Contains(shipping, m => m.Id == "vic20");
        Assert.Contains(shipping, m => m.Id == "emulator");
        Assert.Contains(shipping, m => m.Id == "kaypro");

        foreach (IAppModule module in shipping)
        {
            AssemblyLoadContext context = AssemblyLoadContext.GetLoadContext(module.GetType().Assembly)!;
            Assembly resolved = context.LoadFromAssemblyName(new AssemblyName("WpfApp4.Emu.Abstractions"));
            Assert.Same(host, resolved);
        }
    }

    [Fact]
    public void LoadModules_WhenConfiguredModulesEnabled_LoadsAllInOrderAndRegistersServicesNavigationResourcesAndCommands()
    {
        foreach (var spec in ExpectedModules)
        {
            _ = GetModuleAssemblyPath(spec.RelativeAssemblyPath);
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(BuildEntriesConfig(enableAutoDiscovery: false))
            .Build();

        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);

        Assert.Equal(ExpectedModules.Length, catalog.LoadedModules.Count);
        Assert.Equal(ExpectedModules.Length, catalog.Entries.Count);
        Assert.Equal(ExpectedModules.Select(m => m.Id), catalog.LoadedModules.Select(m => m.Id));

        ServiceCollection services = new();
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IAppVersionProvider, AppVersionProvider>();
        services.AddSingleton<IUserSettingsService, JsonUserSettingsService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IShellService, WindowsShellService>();
        services.AddSingleton<IClipboardService, WpfClipboardService>();
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<ILogReaderService, FileLogReaderService>();
        services.AddSingleton<ICommandRegistry, CommandRegistry>();
        services.AddSingleton<IModuleCatalog>(catalog);
        services.AddSingleton(Options.Create(new AppOptions()));
        services.AddLogging();

        foreach (IAppModule module in catalog.LoadedModules)
        {
            module.RegisterServices(services, configuration);
        }

        using ServiceProvider provider = services.BuildServiceProvider();
        ICommandRegistry commandRegistry = provider.GetRequiredService<ICommandRegistry>();

        for (int i = 0; i < ExpectedModules.Length; i++)
        {
            var spec = ExpectedModules[i];
            IAppModule module = catalog.LoadedModules[i];

            Assert.True(catalog.IsModuleLoaded(spec.Id));
            Assert.Same(module, catalog.GetModule(spec.Id));
            Assert.Equal(spec.Id, module.Id);
            Assert.Equal(spec.Name, module.Name);
            Assert.Equal(spec.Order, module.Order);

            LoadedModuleInfo info = Assert.Single(catalog.Entries, e => e.Id == spec.Id);
            Assert.True(info.IsLoaded);
            Assert.Null(info.ErrorMessage);
            Assert.Equal(Path.GetFullPath(GetModuleAssemblyPath(spec.RelativeAssemblyPath)), info.AssemblyPath);

            // A module may only add services, like the serial devices: no screen, no resources, no command.
            if (spec.ViewModelFullName is null)
            {
                Assert.Empty(module.GetNavigationItems());
                Assert.Empty(module.GetResourceDictionaryUris());
                continue;
            }

            Type viewModelType;
            if (spec.NavLabelKey is not null)
            {
                // A module may offer more than one page (Music: the player and the AdLib tester); the spec's id names the main one.
                ModuleNavigationDescriptor nav = Assert.Single(module.GetNavigationItems(), item => item.Id == spec.Id);
                Assert.Equal(spec.Id, nav.Id);
                Assert.Equal(spec.NavLabelKey, nav.LabelKey);
                Assert.Equal(spec.Glyph, nav.Glyph);
                Assert.Equal(spec.Order, nav.Order);
                Assert.Equal(spec.ViewModelFullName, nav.ViewModelType.FullName);
                viewModelType = nav.ViewModelType;
            }
            else
            {
                Assert.Empty(module.GetNavigationItems());
                HomeTabDescriptor tab = Assert.Single(provider.GetServices<HomeTabDescriptor>(), t => t.Id == spec.Id);
                Assert.Equal(spec.ViewModelFullName, tab.ViewModelType.FullName);
                viewModelType = tab.ViewModelType;
            }

            Uri resourceUri = Assert.Single(module.GetResourceDictionaryUris());
            Assert.Equal(spec.ResourcePackUri, resourceUri.ToString());

            object viewModel = provider.GetRequiredService(viewModelType);
            Assert.NotNull(viewModel);
            if (spec.Id == "workspace")
            {
                Assert.Contains(viewModel, provider.GetServices<IAutoSaveParticipant>());
            }

            module.RegisterCommands(commandRegistry, provider);
            Assert.Contains(commandRegistry.Commands, cmd => cmd.Id == spec.CommandId);
        }
    }

    [Theory]
    [InlineData("home")]
    [InlineData("workspace")]
    [InlineData("diagnostics")]
    [InlineData("emulator")]
    [InlineData("amstrad")]
    [InlineData("raster-display")]
    [InlineData("media")]
    [InlineData("music")]
    [InlineData("settings")]
    public void LoadModules_WhenSingleModuleDisabled_SkipsDisabledModuleEvenWithAutoDiscoveryEnabled(string disabledModuleId)
    {
        foreach (var spec in ExpectedModules)
        {
            _ = GetModuleAssemblyPath(spec.RelativeAssemblyPath);
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(BuildEntriesConfig(enableAutoDiscovery: true, disabledModuleId))
            .Build();

        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);

        Assert.False(catalog.IsModuleLoaded(disabledModuleId));
        Assert.Null(catalog.GetModule(disabledModuleId));
        Assert.Equal(ExpectedModules.Length - 1, catalog.LoadedModules.Count);

        foreach (var spec in ExpectedModules)
        {
            if (spec.Id == disabledModuleId)
            {
                LoadedModuleInfo disabledEntry = Assert.Single(catalog.Entries, e => e.Id == spec.Id);
                Assert.False(disabledEntry.IsLoaded);
                Assert.Null(disabledEntry.ErrorMessage);
            }
            else
            {
                Assert.True(catalog.IsModuleLoaded(spec.Id));
            }
        }
    }

    [Fact]
    public void LoadModules_WhenAssemblyMissingOrInvalid_DoesNotThrowAndRecordsErrorInEntries()
    {
        string invalidDll = Path.Combine(_tempDirectory, "Modules", "Invalid", "Broken.Modules.Sample.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(invalidDll)!);
        File.WriteAllText(invalidDll, "not-a-valid-pe-assembly");

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "false",
                ["App:Modules:Entries:0:Id"] = "missing",
                ["App:Modules:Entries:0:Assembly"] = @"Missing\Missing.Modules.dll",
                ["App:Modules:Entries:0:Enabled"] = "true",
                ["App:Modules:Entries:1:Id"] = "broken",
                ["App:Modules:Entries:1:Assembly"] = @"Invalid\Broken.Modules.Sample.dll",
                ["App:Modules:Entries:1:Enabled"] = "true"
            })
            .Build();

        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, _tempDirectory);

        Assert.Empty(catalog.LoadedModules);
        Assert.Equal(2, catalog.Entries.Count);

        LoadedModuleInfo missingEntry = Assert.Single(catalog.Entries, e => e.Id == "missing");
        Assert.False(missingEntry.IsLoaded);
        Assert.False(string.IsNullOrWhiteSpace(missingEntry.ErrorMessage));

        LoadedModuleInfo brokenEntry = Assert.Single(catalog.Entries, e => e.Id == "broken");
        Assert.False(brokenEntry.IsLoaded);
        Assert.False(string.IsNullOrWhiteSpace(brokenEntry.ErrorMessage));
    }

    [Fact]
    public void LoadModules_WithAutoDiscovery_DiscoversAllPageModulesRecursively()
    {
        foreach (var spec in ExpectedModules)
        {
            _ = GetModuleAssemblyPath(spec.RelativeAssemblyPath);
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:Modules:Directory"] = "Modules",
                ["App:Modules:EnableAutoDiscovery"] = "true"
            })
            .Build();

        ModuleCatalog catalog = ModuleLoader.LoadModules(configuration, NullLogger.Instance, AppContext.BaseDirectory);

        Assert.Equal(ExpectedModules.Length, catalog.LoadedModules.Count);
        Assert.Equal(ExpectedModules.Select(m => m.Id), catalog.LoadedModules.Select(m => m.Id));
    }
}
