using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly INavigationService _navigationService;
    private readonly IThemeService _themeService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private bool _isSyncingSelection;

    public MainWindowViewModel(
        INavigationService navigationService,
        IThemeService themeService,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IOptions<AppOptions> options)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(options);

        _navigationService = navigationService;
        _themeService = themeService;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;

        WindowTitle = options.Value.ApplicationTitle;
        RuntimeInfo = RuntimeInformation.FrameworkDescription;
        IsStatusBarVisible = _userSettingsService.Current.ShowStatusBar;

        NavigationItems =
        [
            new NavigationItem("Nav_Home", _localizationService.GetString("Nav_Home"), "\uE80F", typeof(HomeViewModel)),
            new NavigationItem("Nav_Workspace", _localizationService.GetString("Nav_Workspace"), "\uE8F1", typeof(WorkspaceViewModel)),
            new NavigationItem("Nav_Settings", _localizationService.GetString("Nav_Settings"), "\uE713", typeof(SettingsViewModel))
        ];

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _userSettingsService.SettingsChanged += OnSettingsChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;

        _navigationService.NavigateTo<HomeViewModel>();
        UpdateStatusMessage();
    }

    public ILocalizationService Loc => _localizationService;

    public string WindowTitle { get; }

    public string RuntimeInfo { get; }

    public IReadOnlyList<NavigationItem> NavigationItems { get; }

    [ObservableProperty]
    public partial NavigationItem? SelectedNavigationItem { get; set; }

    [ObservableProperty]
    public partial ViewModelBase? CurrentViewModel { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsStatusBarVisible { get; set; }

    partial void OnSelectedNavigationItemChanged(NavigationItem? value)
    {
        if (_isSyncingSelection || value is null)
        {
            return;
        }

        _navigationService.NavigateTo(value.ViewModelType);
    }

    private void OnCurrentViewModelChanged(object? sender, ViewModelBase viewModel)
    {
        CurrentViewModel = viewModel;

        _isSyncingSelection = true;
        try
        {
            SelectedNavigationItem = NavigationItems.FirstOrDefault(
                item => item.ViewModelType == viewModel.GetType());
        }
        finally
        {
            _isSyncingSelection = false;
        }

        UpdateStatusMessage();
    }

    private void OnThemeChanged(object? sender, AppTheme theme)
    {
        UpdateStatusMessage();
    }

    private void OnSettingsChanged(object? sender, UserSettings settings)
    {
        IsStatusBarVisible = settings.ShowStatusBar;
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        foreach (NavigationItem item in NavigationItems)
        {
            item.Label = _localizationService.GetString(item.LabelKey);
        }

        UpdateStatusMessage();
    }

    private void UpdateStatusMessage()
    {
        string activeView = CurrentViewModel?.Title ?? _localizationService.GetString("Nav_Home");
        string themeName = _localizationService.GetThemeDisplayName(_themeService.CurrentTheme);
        StatusMessage = _localizationService.Format("StatusBar_Format", activeView, themeName);
    }
}
