using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class HomeViewModel : ViewModelBase
{
    private const string WorkspaceModuleId = "workspace";
    private const string SettingsModuleId = "settings";

    private readonly INavigationService _navigationService;
    private readonly ILocalizationService _localizationService;
    private readonly IModuleCatalog _moduleCatalog;

    public HomeViewModel(
        INavigationService navigationService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IModuleCatalog moduleCatalog,
        IOptions<AppOptions> options)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(options);

        _navigationService = navigationService;
        _localizationService = localizationService;
        _moduleCatalog = moduleCatalog;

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

    public bool IsWorkspaceAvailable => GetModuleViewModelType(WorkspaceModuleId) is not null;

    public bool IsSettingsAvailable => GetModuleViewModelType(SettingsModuleId) is not null;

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

    [RelayCommand(CanExecute = nameof(CanOpenWorkspace))]
    private async Task OpenWorkspaceAsync()
    {
        if (GetModuleViewModelType(WorkspaceModuleId) is { } viewModelType)
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
    }

    private bool CanOpenWorkspace() => IsWorkspaceAvailable;

    [RelayCommand(CanExecute = nameof(CanOpenSettings))]
    private async Task OpenSettingsAsync()
    {
        if (GetModuleViewModelType(SettingsModuleId) is { } viewModelType)
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
    }

    private bool CanOpenSettings() => IsSettingsAvailable;

    private Type? GetModuleViewModelType(string moduleId)
    {
        if (!_moduleCatalog.IsModuleLoaded(moduleId))
        {
            return null;
        }

        IAppModule? module = _moduleCatalog.GetModule(moduleId);
        if (module is null)
        {
            return null;
        }

        IReadOnlyList<ModuleNavigationDescriptor> navigationItems = module.GetNavigationItems();
        return navigationItems.Count > 0 ? navigationItems[0].ViewModelType : null;
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ClickCountText));
    }
}
