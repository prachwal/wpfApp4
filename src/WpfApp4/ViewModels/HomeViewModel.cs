using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class HomeViewModel : ViewModelBase
{
    private readonly INavigationService _navigationService;
    private readonly ILocalizationService _localizationService;

    public HomeViewModel(
        INavigationService navigationService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IOptions<AppOptions> options)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(options);

        _navigationService = navigationService;
        _localizationService = localizationService;

        ApplicationTitle = options.Value.ApplicationTitle;
        ApplicationVersion = versionProvider.InformationalVersion;
        FrameworkDescription = RuntimeInformation.FrameworkDescription;
        OperatingSystemDescription = RuntimeInformation.OSDescription;

        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Home_Title");

    public string ApplicationTitle { get; }

    public string ApplicationVersion { get; }

    public string FrameworkDescription { get; }

    public string OperatingSystemDescription { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    [NotifyPropertyChangedFor(nameof(ClickCountText))]
    public partial int ClickCount { get; set; }

    public string ClickCountText => _localizationService.Format("Home_ClickCountFormat", ClickCount);

    [RelayCommand]
    private void Increment()
    {
        ClickCount++;
    }

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset()
    {
        ClickCount = 0;
    }

    private bool CanReset() => ClickCount > 0;

    [RelayCommand]
    private void OpenWorkspace()
    {
        _navigationService.NavigateTo<WorkspaceViewModel>();
    }

    [RelayCommand]
    private void OpenSettings()
    {
        _navigationService.NavigateTo<SettingsViewModel>();
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ClickCountText));
    }
}
