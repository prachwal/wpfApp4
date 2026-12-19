using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.Atom.Services;
using WpfApp4.Modules.Atom.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Atom.Tests;

public sealed class AtomModuleTests
{
    [Fact]
    public void ModuleMetadata_And_DiRegistrations_AreCorrect()
    {
        AtomModule module = new();
        Assert.Equal("atom", AtomModule.ModuleId);
        Assert.Equal("atom", module.Presentation.Id);
        Assert.Equal("Acorn Atom", module.Name);
        Assert.Equal(77, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("ATOM", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_Atom", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorProfileSelector profileSelector = scope.ServiceProvider.GetRequiredService<IEmulatorProfileSelector>();
        AtomViewModel vm = scope.ServiceProvider.GetRequiredService<AtomViewModel>();
        AtomEmulatorSession session = scope.ServiceProvider.GetRequiredService<AtomEmulatorSession>();

        Assert.Equal("atom", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, profileSelector);
        Assert.Equal("MOS 6502", vm.CpuArchitecture);
        Assert.Equal(".atomstate", vm.StateFileExtension);
        Assert.NotNull(session.MonitorDefinition);
    }

    [Fact]
    public void ViewModel_ProfileSwitching_And_Cartridge_WorkCorrectly()
    {
        using AtomEmulatorSession session = new(new StubLocalization());
        using AtomViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.Equal("atom", session.SelectedProfileId);
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.True(vm.SelectProfile("atom-2k"));
        Assert.Equal("atom-2k", vm.SelectedProfileId);
        Assert.Equal("atom-2k", session.SelectedProfileId);
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.False(vm.SelectProfile("unknown"));
        Assert.True(vm.SelectProfile("atom"));
        Assert.Equal("atom", session.SelectedProfileId);

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.rom"));

        string romPath = Path.Combine(Path.GetTempPath(), $"atom-test-{Guid.NewGuid():N}.rom");
        string binPath = Path.Combine(Path.GetTempPath(), $"atom-test-{Guid.NewGuid():N}.bin");
        string atmPath = Path.Combine(Path.GetTempPath(), $"atom-test-{Guid.NewGuid():N}.atm");
        try
        {
            byte[] rom =
            [
                0xA9, 0x42, // LDA #$42
                0xEA        // NOP
            ];
            File.WriteAllBytes(romPath, rom);
            File.WriteAllBytes(binPath, rom);
            File.WriteAllBytes(atmPath, rom);

            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(romPath), vm.CartridgeName);
            Assert.Equal(0xA9, session.ReadMemory(0x1000, 1)[0]);

            Assert.True(vm.InsertCartridge(binPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(binPath), vm.CartridgeName);

            Assert.True(vm.InsertCartridge(atmPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(atmPath), vm.CartridgeName);

            Assert.True(vm.EjectCartridge());
            Assert.False(vm.IsCartridgeInserted);
        }
        finally
        {
            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }

            if (File.Exists(binPath))
            {
                File.Delete(binPath);
            }

            if (File.Exists(atmPath))
            {
                File.Delete(atmPath);
            }
        }
    }

    [Fact]
    public void SaveState_RoundTrips_Session_And_Rejects_Invalid_Data()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"atom-state-{Guid.NewGuid():N}.rom");
        try
        {
            byte[] rom =
            [
                0xA9, 0x42, // LDA #$42
                0xEA        // NOP
            ];
            File.WriteAllBytes(romPath, rom);

            using AtomEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(romPath));
            Assert.Equal(0xA9, session.ReadMemory(0x1000, 1)[0]);

            Assert.True(session.SelectProfile("atom-2k"));
            session.StepInstruction();

            uint expectedPc = session.ReadRegisters().Single(r => r.Name == "PC").Value;
            uint expectedSp = session.ReadRegisters().Single(r => r.Name == "SP").Value;
            byte[] state = session.SaveState();

            Assert.True(session.SelectProfile("atom"));
            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.Equal("atom-2k", session.SelectedProfileId);
            Assert.Equal(256, session.FrameWidth);
            Assert.Equal(192, session.FrameHeight);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(romPath, session.CartridgePath);
            Assert.Equal(expectedPc, session.ReadRegisters().Single(r => r.Name == "PC").Value);
            Assert.Equal(expectedSp, session.ReadRegisters().Single(r => r.Name == "SP").Value);

            Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
        }
        finally
        {
            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }
        }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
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
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(AppTheme.System);
            return Task.FromResult(Current);
        }
    }
}
