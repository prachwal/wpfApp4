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
    private bool _isSyncingSelection;

    public MainWindowViewModel(
        INavigationService navigationService,
        IThemeService themeService,
        IOptions<AppOptions> options)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(options);

        _navigationService = navigationService;
        _themeService = themeService;

        WindowTitle = options.Value.ApplicationTitle;
        RuntimeInfo = RuntimeInformation.FrameworkDescription;

        NavigationItems =
        [
            new NavigationItem("Start", "\uE80F", typeof(HomeViewModel)),
            new NavigationItem("Obszar roboczy", "\uE8F1", typeof(WorkspaceViewModel)),
            new NavigationItem("Ustawienia", "\uE713", typeof(SettingsViewModel))
        ];

        _navigationService.CurrentViewModelChanged += OnCurrentViewModelChanged;
        _themeService.ThemeChanged += OnThemeChanged;

        _navigationService.NavigateTo<HomeViewModel>();
        UpdateStatusMessage();
    }

    public string WindowTitle { get; }

    public string RuntimeInfo { get; }

    public IReadOnlyList<NavigationItem> NavigationItems { get; }

    [ObservableProperty]
    public partial NavigationItem? SelectedNavigationItem { get; set; }

    [ObservableProperty]
    public partial ViewModelBase? CurrentViewModel { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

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

    private void UpdateStatusMessage()
    {
        string activeView = CurrentViewModel?.Title ?? "Start";
        StatusMessage = $"Widok: {activeView}  •  Motyw: {_themeService.CurrentTheme}";
    }
}
