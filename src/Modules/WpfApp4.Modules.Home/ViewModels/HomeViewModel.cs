using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed class HomeTabItem : ObservableObject
{
    private readonly ILocalizationService _localizationService;
    private readonly Func<ViewModelBase?>? _contentFactory;
    private ViewModelBase? _content;

    public HomeTabItem(
        string id,
        string labelKey,
        bool isOverview,
        ILocalizationService localizationService,
        Func<ViewModelBase?>? contentFactory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(labelKey);
        ArgumentNullException.ThrowIfNull(localizationService);

        Id = id;
        LabelKey = labelKey;
        IsOverview = isOverview;
        _localizationService = localizationService;
        _contentFactory = contentFactory;
    }

    public string Id { get; }

    public string LabelKey { get; }

    public string Header => _localizationService.GetString(LabelKey);

    public bool IsOverview { get; }

    public ViewModelBase? Content
    {
        get => _content;
        private set => SetProperty(ref _content, value);
    }

    public ViewModelBase? EnsureContent()
    {
        if (IsOverview || _content is not null || _contentFactory is null)
        {
            return _content;
        }

        Content = _contentFactory();
        return _content;
    }

    public void RefreshHeader()
    {
        OnPropertyChanged(nameof(Header));
    }
}

public sealed partial class HomeLaunchTile(string moduleId, string glyph, string title, bool isEmulator) : ObservableObject
{
    public string ModuleId { get; } = moduleId;

    public string Glyph { get; } = glyph;

    public string Title { get; } = title;

    public bool IsEmulator { get; } = isEmulator;

    /// <summary>The view model of the machine behind an emulator tile.</summary>
    public Type? MachineType { get; init; }

    /// <summary>Colour of the status dot.</summary>
    [ObservableProperty]
    public partial MachineActivity Activity { get; set; }

    /// <summary>The same state in words: the dot's tooltip and the tile's help text, so colour is not the only cue.</summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>True while the machine runs or keeps its state: only then can it be reset or switched off.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>Label of the menu item that runs, pauses or resumes the machine.</summary>
    [ObservableProperty]
    public partial string ToggleRunText { get; set; } = string.Empty;

    public string OpenText { get; init; } = string.Empty;

    public string ResetText { get; init; } = string.Empty;

    public string PowerOffText { get; init; } = string.Empty;

    // The context menu is not part of the visual tree, so its commands live on the tile.
    public ICommand? OpenCommand { get; init; }

    public ICommand? ToggleRunCommand { get; init; }

    public ICommand? ResetCommand { get; init; }

    public ICommand? PowerOffCommand { get; init; }
}

public sealed partial class HomeViewModel : ViewModelBase
{
    private const string OverviewTabId = "overview";
    private const string WorkspaceModuleId = "workspace";
    private const string SettingsModuleId = "settings";

    private static readonly string[] EmulatorModuleIds =
    [
        "emulator",
        "amstrad",
        "msx",
        "zxspectrum",
        "kaypro",
        "atari800",
        "console6502",
        "apple1",
        "cpm",
        "trs80",
        "vic20",
        "plus4",
        "pet"
    ];

    private static readonly string[] ToolModuleIds =
    [
        "media",
        "music",
        "diagnostics",
        "settings"
    ];

    private readonly INavigationService _navigationService;
    private readonly ILocalizationService _localizationService;
    private readonly IModuleCatalog _moduleCatalog;
    private readonly IServiceProvider? _serviceProvider;
    private bool _isActive;

    public HomeViewModel(
        INavigationService navigationService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IModuleCatalog moduleCatalog,
        IOptions<AppOptions> options,
        IServiceProvider? serviceProvider = null,
        IEnumerable<HomeTabDescriptor>? tabDescriptors = null)
    {
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(options);

        _navigationService = navigationService;
        _localizationService = localizationService;
        _moduleCatalog = moduleCatalog;
        _serviceProvider = serviceProvider;

        ApplicationTitle = options.Value.ApplicationTitle;
        ApplicationVersion = versionProvider.InformationalVersion;
        FrameworkDescription = RuntimeInformation.FrameworkDescription;
        OperatingSystemDescription = RuntimeInformation.OSDescription;

        Tabs =
        [
            new HomeTabItem(OverviewTabId, "Home_TabOverview", isOverview: true, _localizationService)
        ];

        if (tabDescriptors is not null)
        {
            foreach (HomeTabDescriptor descriptor in tabDescriptors.OrderBy(d => d.Order))
            {
                Func<ViewModelBase?>? factory = serviceProvider is not null
                    ? () => serviceProvider.GetService(descriptor.ViewModelType) as ViewModelBase
                    : null;

                Tabs.Add(new HomeTabItem(
                    descriptor.Id,
                    descriptor.LabelKey,
                    isOverview: false,
                    _localizationService,
                    factory));
            }
        }

        SelectedTab = Tabs[0];

        EmulatorTiles = [];
        ToolTiles = [];
        RefreshLaunchTiles();

        _localizationService.LanguageChanged += OnLanguageChanged;
        MachineViewModelBase.ActivityChanged += RefreshMachineStates; // both live as long as the application
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Home_Title");

    public string ApplicationTitle { get; }

    public string ApplicationVersion { get; }

    public string FrameworkDescription { get; }

    public string OperatingSystemDescription { get; }

    public ObservableCollection<HomeTabItem> Tabs { get; }

    [ObservableProperty]
    public partial HomeTabItem? SelectedTab { get; set; }

    public ObservableCollection<HomeLaunchTile> EmulatorTiles { get; }

    public ObservableCollection<HomeLaunchTile> ToolTiles { get; }

    public bool IsWorkspaceAvailable =>
        Tabs.Any(t => string.Equals(t.Id, WorkspaceModuleId, StringComparison.OrdinalIgnoreCase))
        || GetModuleViewModelType(WorkspaceModuleId) is not null;

    public bool IsSettingsAvailable => GetModuleViewModelType(SettingsModuleId) is not null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    [NotifyPropertyChangedFor(nameof(ClickCountText))]
    public partial int ClickCount { get; set; }

    public string ClickCountText => _localizationService.Format("Home_ClickCountFormat", ClickCount);

    public override void OnNavigatedTo(object? parameter)
    {
        _isActive = true;

        if (parameter is string tabId && !string.IsNullOrWhiteSpace(tabId))
        {
            HomeTabItem? targetTab = Tabs.FirstOrDefault(t => string.Equals(t.Id, tabId, StringComparison.OrdinalIgnoreCase));
            if (targetTab is not null && !ReferenceEquals(SelectedTab, targetTab))
            {
                SelectedTab = targetTab;
                return;
            }
        }

        SelectedTab?.EnsureContent()?.OnNavigatedTo();
    }

    public override void OnNavigatedFrom()
    {
        _isActive = false;
        SelectedTab?.Content?.OnNavigatedFrom();
    }

    partial void OnSelectedTabChanged(HomeTabItem? oldValue, HomeTabItem? newValue)
    {
        if (!_isActive)
        {
            return;
        }

        oldValue?.Content?.OnNavigatedFrom();
        newValue?.EnsureContent()?.OnNavigatedTo();
    }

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
    private async Task OpenModuleAsync(string? moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return;
        }

        HomeTabItem? tab = Tabs.FirstOrDefault(t => string.Equals(t.Id, moduleId, StringComparison.OrdinalIgnoreCase));
        if (tab is not null)
        {
            SelectedTab = tab;
            return;
        }

        if (GetModuleViewModelType(moduleId) is { } viewModelType)
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenWorkspace))]
    private async Task OpenWorkspaceAsync()
    {
        HomeTabItem? workspaceTab = Tabs.FirstOrDefault(t => string.Equals(t.Id, WorkspaceModuleId, StringComparison.OrdinalIgnoreCase));
        if (workspaceTab is not null)
        {
            SelectedTab = workspaceTab;
            return;
        }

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

    private void RefreshLaunchTiles()
    {
        PopulateLaunchTiles(EmulatorTiles, EmulatorModuleIds, isEmulator: true);
        PopulateLaunchTiles(ToolTiles, ToolModuleIds, isEmulator: false);
    }

    private void PopulateLaunchTiles(ObservableCollection<HomeLaunchTile> target, string[] moduleIds, bool isEmulator)
    {
        target.Clear();

        foreach (string moduleId in moduleIds)
        {
            if (!_moduleCatalog.IsModuleLoaded(moduleId))
            {
                continue;
            }

            IAppModule? module = _moduleCatalog.GetModule(moduleId);
            if (module is null)
            {
                continue;
            }

            IReadOnlyList<ModuleNavigationDescriptor> navItems = module.GetNavigationItems();
            ModuleNavigationDescriptor? nav = navItems.Count > 0 ? navItems[0] : null;
            string glyph = nav?.Glyph ?? "\uE80F";
            string title = nav is not null ? _localizationService.GetString(nav.LabelKey) : module.Name;
            Type? machineType = isEmulator ? nav?.ViewModelType : null;
            string id = module.Id;
            HomeLaunchTile tile = new(id, glyph, title, isEmulator)
            {
                MachineType = machineType,
                OpenText = _localizationService.GetString("Home_LaunchButton"),
                ResetText = _localizationService.GetString("Home_MenuReset"),
                PowerOffText = _localizationService.GetString("Home_MenuPowerOff"),
                OpenCommand = new AsyncRelayCommand(() => OpenModuleAsync(id)),
                ToggleRunCommand = new RelayCommand(() => WithMachine(machineType, machine =>
                    MachineViewModelBase.ActivityOf(machineType!) == MachineActivity.Running ? machine.Stop() : machine.Start())),
                ResetCommand = new RelayCommand(() => WithMachine(machineType, machine => machine.Reset())),
                PowerOffCommand = new RelayCommand(() => WithMachine(machineType, machine => machine.PowerOff())),
            };
            RefreshMachineState(tile);
            target.Add(tile);
        }
    }

    /// <summary>The only place the start page creates a machine: when the user asks the menu to do something with it.</summary>
    private void WithMachine(Type? machineType, Func<IEmulatorRuntimeController, bool> action)
    {
        if (machineType is not null && _serviceProvider?.GetService(machineType) is IEmulatorRuntimeController machine)
        {
            _ = action(machine);
        }
    }

    private void RefreshMachineStates()
    {
        foreach (HomeLaunchTile tile in EmulatorTiles.ToArray())
        {
            RefreshMachineState(tile);
        }
    }

    private void RefreshMachineState(HomeLaunchTile tile)
    {
        if (tile.MachineType is not { } machineType)
        {
            return;
        }

        tile.Activity = MachineViewModelBase.ActivityOf(machineType);
        tile.StatusText = _localizationService.GetString($"Home_Machine{tile.Activity}");
        tile.IsActive = tile.Activity != MachineActivity.Off;
        tile.ToggleRunText = _localizationService.GetString(tile.Activity switch
        {
            MachineActivity.Running => "Home_MenuPause",
            MachineActivity.Paused => "Home_MenuResume",
            _ => "Home_MenuRunInBackground",
        });
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ClickCountText));

        foreach (HomeTabItem tab in Tabs)
        {
            tab.RefreshHeader();
        }

        RefreshLaunchTiles();
    }
}
