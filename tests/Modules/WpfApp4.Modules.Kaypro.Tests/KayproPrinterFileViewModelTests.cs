using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Modules.Kaypro.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Kaypro.Tests;

public sealed class KayproPrinterFileViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => @"C:\Temp\settings.json";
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
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
    }

    [Fact]
    public void ThePrinterFileCanBeAttachedAndDetachedFromTheViewModel()
    {
        string file = Path.Combine(Path.GetTempPath(), $"kaypro-vm-printer-{Guid.NewGuid():N}.txt");
        using KayproEmulatorSession session = new();
        using KayproViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        try
        {
            Assert.Null(vm.PrinterOutputFile);
            Assert.Equal("Kaypro_PrinterFileNone", vm.PrinterOutputFileText);

            vm.SetPrinterOutputFile(file);

            Assert.Equal(Path.GetFullPath(file), vm.PrinterOutputFile);
            Assert.StartsWith("Kaypro_PrinterFileAttached:", vm.PrinterOutputFileText, StringComparison.Ordinal);

            vm.DetachPrinterFileCommand.Execute(null);

            Assert.Null(vm.PrinterOutputFile);
            Assert.Equal("Kaypro_PrinterFileNone", vm.PrinterOutputFileText);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }
}
