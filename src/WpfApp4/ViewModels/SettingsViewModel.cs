using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly IThemeService _themeService;
    private bool _isSyncingTheme;

    public SettingsViewModel(
        IThemeService themeService,
        IAppVersionProvider versionProvider,
        IOptions<AppOptions> options)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(options);

        _themeService = themeService;
        ApplicationTitle = options.Value.ApplicationTitle;
        ApplicationVersion = versionProvider.InformationalVersion;
        FrameworkDescription = RuntimeInformation.FrameworkDescription;
        BaseDirectory = AppContext.BaseDirectory;

        AvailableThemes = [AppTheme.System, AppTheme.Light, AppTheme.Dark];

        _isSyncingTheme = true;
        SelectedTheme = _themeService.CurrentTheme;
        _isSyncingTheme = false;

        _themeService.ThemeChanged += OnThemeChanged;
    }

    public override string Title => "Ustawienia";

    public IReadOnlyList<AppTheme> AvailableThemes { get; }

    public string ApplicationTitle { get; }

    public string ApplicationVersion { get; }

    public string FrameworkDescription { get; }

    public string BaseDirectory { get; }

    [ObservableProperty]
    public partial AppTheme SelectedTheme { get; set; }

    partial void OnSelectedThemeChanged(AppTheme value)
    {
        if (_isSyncingTheme)
        {
            return;
        }

        _themeService.ApplyTheme(value);
    }

    private void OnThemeChanged(object? sender, AppTheme theme)
    {
        if (SelectedTheme == theme)
        {
            return;
        }

        _isSyncingTheme = true;
        try
        {
            SelectedTheme = theme;
        }
        finally
        {
            _isSyncingTheme = false;
        }
    }
}
