using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Tests;

public sealed class AmigaModuleTests
{
    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomDisablesGuestExecution()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new AmigaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AmigaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AmigaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        AmigaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AmigaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.Equal("amiga", controller.MachineId);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));

        AmigaEmulatorSession missingRomSession = new(new StubLocalization(), () => null);
        Assert.False(missingRomSession.HasRom);
        Assert.False(missingRomSession.StepFrame());
        Assert.Equal(0, missingRomSession.TotalCycles);
        byte[] save = missingRomSession.SaveState();
        missingRomSession.Reset(); missingRomSession.LoadState(save);
        Assert.Equal("a500-pal-512k", missingRomSession.SelectedProfileId);
    }
    [Fact]
    public void HostMouseAndButtonsReachThePort1Mouse()
    {
        AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        viewModel.HostMouseMove(3, 2); // two columns are one count; the half carries over
        viewModel.HostMouseMove(1, 1);
        viewModel.HostMouseButtons(true, true);

        using JsonDocument state = JsonDocument.Parse(session.SaveState());
        JsonElement bus = state.RootElement.GetProperty("Machine").GetProperty("Bus");
        Assert.Equal((3 << 8) | 2, bus.GetProperty("Custom").GetProperty("Mouse").GetInt32());
        Assert.Equal(0xBF, bus.GetProperty("CiaA").GetProperty("InputA").GetInt32());
    }

    [Theory]
    [InlineData(Key.A, 0x20)]
    [InlineData(Key.Q, 0x10)]
    [InlineData(Key.M, 0x37)]
    [InlineData(Key.D0, 0x0A)]
    [InlineData(Key.F10, 0x59)]
    [InlineData(Key.Escape, 0x45)]
    [InlineData(Key.PageUp, 0x66)]
    [InlineData(Key.F11, null)]
    public void HostKeysMapToRawCodes(Key key, int? code) => Assert.Equal(code, (int?)AmigaKeyMap.RawCode(key));

    [Theory]
    [InlineData('1', 0x01, false)]
    [InlineData('!', 0x01, true)]
    [InlineData('z', 0x31, false)]
    [InlineData('Z', 0x31, true)]
    [InlineData('/', 0x3A, false)]
    [InlineData('\r', 0x44, false)]
    public void CharactersMapToKeys(char character, int code, bool shift)
    {
        Assert.True(AmigaKeyMap.TryGetCharacter(character, out byte actual, out bool actualShift));
        Assert.Equal((code, shift), ((int)actual, actualShift));
    }

    [Fact]
    public void TextIsRefusedWholeWhenItCannotBeTyped()
    {
        string rom = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(rom, new byte[256 * 1024]);
        try
        {
            AmigaEmulatorSession session = new(new StubLocalization(), () => rom);
            Assert.True(session.TypeText("Ab 1\r"));
            Assert.False(session.TypeText("aą"));        // no key for it
            Assert.False(session.TypeText(new string('a', 200))); // longer than the keyboard can hold
        }
        finally
        {
            File.Delete(rom);
        }
    }

    private static readonly string[] ProfileIds = ["a500-pal-512k", "a500-pal-1m"];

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
        { Current=settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current=updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current=UserSettings.CreateDefault(AppTheme.System));
    }
}
