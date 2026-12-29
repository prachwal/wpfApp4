using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Tests;

public sealed class AmigaConfigurationCatalogTests
{
    [Fact]
    public void CatalogContainsBoardAndValidPresetForEveryProfile()
    {
        ConfigurationCatalog catalog = AmigaConfigurationCatalog.Catalog;
        ConfigurationValidator validator = new(catalog);

        Assert.Equal("amiga", catalog.MachineId);
        Assert.Equal(AmigaProfile.All.Count, catalog.Boards.Count);
        Assert.Equal(AmigaProfile.All.Count, catalog.Presets.Count);

        foreach (AmigaProfile profile in AmigaProfile.All)
        {
            BoardSpec? board = catalog.Board(profile.Id);
            Assert.NotNull(board);
            MachineConfiguration? preset = catalog.Presets.FirstOrDefault(p => p.Id == profile.Id);
            Assert.NotNull(preset);
            Assert.True(preset.BuiltIn);
            Assert.True(validator.Validate(preset).IsValid);

            // Verify grouped parameters exist
            HashSet<string> groups = [.. board.ParameterList.Select(p => p.Group ?? string.Empty)];
            Assert.Contains("general", groups);
            Assert.Contains("memory", groups);
            Assert.Contains("storage", groups);
            Assert.Contains("video", groups);
            Assert.Contains("ports", groups);
        }
    }

    [Fact]
    public void BuildConfigurationRoundTripsThroughToAmigaSettings()
    {
        AmigaProfile a500 = AmigaProfile.All.First(p => p.Id == "a500-pal-512k");
        MachineConfiguration a500Config = AmigaConfigurationCatalog.BuildConfiguration(
            a500,
            new AmigaMemoryConfiguration(AmigaTrapdoorModule.Slow512KWithRtc, AmigaZorroFastRamSize.Fast4M, AmigaPcmciaCard.None),
            externalFloppies: 2,
            AmigaParallelDevice.Printer,
            AmigaVideoOutputMode.Composite,
            defaultHdfPath: null);

        AmigaResolvedSettings a500Resolved = AmigaConfigurationCatalog.ToAmigaSettings(a500Config);
        Assert.Equal(a500.Id, a500Resolved.Profile.Id);
        Assert.Equal(AmigaTrapdoorModule.Slow512KWithRtc, a500Resolved.Memory.Trapdoor);
        Assert.Equal(AmigaZorroFastRamSize.Fast4M, a500Resolved.Memory.SideFastRam);
        Assert.Equal(AmigaPcmciaCard.None, a500Resolved.Memory.PcmciaCard);
        Assert.Equal(2, a500Resolved.ExternalFloppyDrives);
        Assert.Equal(AmigaParallelDevice.Printer, a500Resolved.ParallelDevice);
        Assert.Equal(AmigaVideoOutputMode.Composite, a500Resolved.VideoOutputMode);
        Assert.Null(a500Resolved.DefaultHdfPath);

        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m-hdd");
        MachineConfiguration a1200Config = AmigaConfigurationCatalog.BuildConfiguration(
            a1200,
            new AmigaMemoryConfiguration(AmigaTrapdoorModule.Fast4MWithRtc, AmigaZorroFastRamSize.None, AmigaPcmciaCard.Sram2M),
            externalFloppies: 3,
            AmigaParallelDevice.FourPlayerAdapter,
            AmigaVideoOutputMode.Rgb,
            AmigaConfigurationCatalog.DefaultWorkbenchHdfPath);

        AmigaResolvedSettings a1200Resolved = AmigaConfigurationCatalog.ToAmigaSettings(a1200Config);
        Assert.Equal(a1200.Id, a1200Resolved.Profile.Id);
        Assert.Equal(AmigaTrapdoorModule.Fast4MWithRtc, a1200Resolved.Memory.Trapdoor);
        Assert.Equal(AmigaZorroFastRamSize.None, a1200Resolved.Memory.SideFastRam);
        Assert.Equal(AmigaPcmciaCard.Sram2M, a1200Resolved.Memory.PcmciaCard);
        Assert.Equal(3, a1200Resolved.ExternalFloppyDrives);
        Assert.Equal(AmigaParallelDevice.FourPlayerAdapter, a1200Resolved.ParallelDevice);
        Assert.Equal(AmigaVideoOutputMode.Rgb, a1200Resolved.VideoOutputMode);
        Assert.Equal(AmigaConfigurationCatalog.DefaultWorkbenchHdfPath, a1200Resolved.DefaultHdfPath);
    }

    [Fact]
    public void ModuleRegistersConfigurationCatalogSingleton()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        services.AddLogging();
        new AmigaModule().RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        ConfigurationCatalog catalog = provider.GetRequiredService<ConfigurationCatalog>();
        Assert.Same(AmigaConfigurationCatalog.Catalog, catalog);
    }

    [Fact]
    public void SessionApplyAndExportConfigurationPersistHardwareAndPortSettings()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");
        MachineConfiguration config = AmigaConfigurationCatalog.BuildConfiguration(
            a1200,
            new AmigaMemoryConfiguration(AmigaTrapdoorModule.Fast4MWithRtc, AmigaZorroFastRamSize.None, AmigaPcmciaCard.Sram1M),
            externalFloppies: 2,
            AmigaParallelDevice.Printer,
            AmigaVideoOutputMode.Composite,
            defaultHdfPath: null);

        Assert.True(session.ApplyConfiguration(config));
        Assert.Equal("a1200-pal-2m", session.SelectedProfileId);
        Assert.Equal(AmigaTrapdoorModule.Fast4MWithRtc, session.TrapdoorModule);
        Assert.Equal(AmigaPcmciaCard.Sram1M, session.PcmciaCard);
        Assert.Equal(2, session.ExternalFloppyDriveCount);
        Assert.Equal(AmigaParallelDevice.Printer, session.ParallelDevice);
        Assert.Equal(AmigaVideoOutputMode.Composite, session.VideoOutputMode);

        MachineConfiguration exported = session.ExportConfiguration();
        Assert.Equal("a1200-pal-2m", exported.BoardKey);
        Assert.Equal("fast4mRtc", exported.Parameter(AmigaConfigurationCatalog.TrapdoorParam));
        Assert.Equal("1m", exported.Parameter(AmigaConfigurationCatalog.PcmciaParam));
        Assert.Equal("2", exported.Parameter(AmigaConfigurationCatalog.ExternalFloppiesParam));
        Assert.Equal("fx80", exported.Parameter(AmigaConfigurationCatalog.ParallelDeviceParam));
        Assert.Equal("composite", exported.Parameter(AmigaConfigurationCatalog.VideoOutputParam));

        MachineConfiguration invalid = config with { BoardKey = "unknown-amiga-board" };
        Assert.False(session.ApplyConfiguration(invalid));
    }

    [Fact]
    public void PrinterOptionsRoundTripAndLegacyPrinterMapsToFx80()
    {
        AmigaProfile a1200 = AmigaProfile.All.First(p => p.Id == "a1200-pal-2m");
        MachineConfiguration fx100Config = AmigaConfigurationCatalog.BuildConfiguration(
            a1200,
            new AmigaMemoryConfiguration(AmigaTrapdoorModule.None, AmigaZorroFastRamSize.None, AmigaPcmciaCard.None),
            externalFloppies: 0,
            AmigaParallelDevice.Printer,
            AmigaVideoOutputMode.Rgb,
            defaultHdfPath: null,
            printerProfileId: "fx100");
        Assert.Equal("fx100", fx100Config.Parameter(AmigaConfigurationCatalog.ParallelDeviceParam));
        AmigaResolvedSettings fx100Resolved = AmigaConfigurationCatalog.ToAmigaSettings(fx100Config);
        Assert.Equal(AmigaParallelDevice.Printer, fx100Resolved.ParallelDevice);
        Assert.Equal("fx100", fx100Resolved.PrinterProfileId);

        Dictionary<string, string> legacyParams = new(fx100Config.Parameters!, StringComparer.Ordinal)
        {
            [AmigaConfigurationCatalog.ParallelDeviceParam] = "printer"
        };
        MachineConfiguration legacyConfig = fx100Config with { Parameters = legacyParams };
        AmigaResolvedSettings legacyResolved = AmigaConfigurationCatalog.ToAmigaSettings(legacyConfig);
        Assert.Equal(AmigaParallelDevice.Printer, legacyResolved.ParallelDevice);
        Assert.Equal("fx80", legacyResolved.PrinterProfileId);
    }

    [Fact]
    public void ViewModelSidePanelPrinterUpdatesConfigurationAndRestoresWhenPoweredOff()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        List<string?> changedProps = [];
        viewModel.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        viewModel.SelectedParallelPortOption = "fx100";
        Assert.Equal("fx100", session.PrinterProfileId);
        Assert.Contains(nameof(AmigaViewModel.Configuration), changedProps);
        Assert.Equal("fx100", viewModel.Configuration.Parameter(AmigaConfigurationCatalog.ParallelDeviceParam));

        MachineConfiguration saved = viewModel.Configuration;
        using AmigaEmulatorSession session2 = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel2 = new(session2, new StubSettings(), new StubLocalization());
        Assert.True(viewModel2.SetConfiguration(saved));
        Assert.Equal("fx100", viewModel2.SelectedParallelPortOption);
        Assert.Equal("fx100", session2.PrinterProfileId);
    }

    [Fact]
    public void ViewModelAddAndRemoveExternalFloppyCommandsUpdateVisibilityAndBadges()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        Assert.False(viewModel.IsDf1Visible);
        Assert.True(viewModel.CanAddExternalFloppy);
        Assert.Equal("DF0", viewModel.DrivesSectionBadge);

        viewModel.AddExternalFloppyCommand.Execute(null);
        Assert.True(viewModel.IsDf1Visible);
        Assert.False(viewModel.IsDf2Visible);
        Assert.Equal("DF0–DF1", viewModel.DrivesSectionBadge);

        viewModel.AddExternalFloppyCommand.Execute(null);
        viewModel.AddExternalFloppyCommand.Execute(null);
        Assert.True(viewModel.IsDf3Visible);
        Assert.False(viewModel.CanAddExternalFloppy);
        Assert.Equal("DF0–DF3", viewModel.DrivesSectionBadge);

        viewModel.RemoveExternalFloppyCommand.Execute(2);
        Assert.True(viewModel.IsDf1Visible);
        Assert.False(viewModel.IsDf2Visible);
        Assert.True(viewModel.CanAddExternalFloppy);
        Assert.Equal("DF0–DF1", viewModel.DrivesSectionBadge);

        viewModel.RemoveExternalFloppyCommand.Execute(null);
        Assert.False(viewModel.IsDf1Visible);
        Assert.Equal("DF0", viewModel.DrivesSectionBadge);
    }

    [Fact]
    public void ViewModelExposesSummaryChipsSectionBadgesAndLocalizedChoices()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        Assert.Contains("68000", viewModel.HardwareChips);
        Assert.Contains("OCS", viewModel.HardwareChips);
        Assert.Contains("512 KiB Chip", viewModel.HardwareChips);
        Assert.Equal("512 KiB Chip", viewModel.MemorySectionBadge);
        Assert.NotEmpty(viewModel.TrapdoorChoices);
        Assert.NotEmpty(viewModel.FastRamChoices);
        Assert.NotEmpty(viewModel.ParallelDeviceChoices);
        Assert.NotEmpty(viewModel.VideoOutputChoices);
        Assert.False(viewModel.CanOpenInConfigurator);

        viewModel.SelectedParallelDevice = AmigaParallelDevice.Printer;
        viewModel.SelectedVideoOutputMode = AmigaVideoOutputMode.Composite;
        Assert.Contains("FX-80", viewModel.PortsSectionBadge, StringComparison.Ordinal);
        Assert.Contains("Amiga_Video_CompositeShort", viewModel.PortsSectionBadge, StringComparison.Ordinal);
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
