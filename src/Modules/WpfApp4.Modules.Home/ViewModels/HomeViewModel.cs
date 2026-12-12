using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;
using WpfApp4.Views;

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

    /// <summary>The machine behind an emulator tile.</summary>
    public MachineInstance? Machine { get; init; }

    /// <summary>The automation id suffix: tells copies of one machine apart, which <see cref="ModuleId"/> does not.</summary>
    public string TileId { get; init; } = moduleId;

    /// <summary>The [+] tile, which opens the list of machines to add.</summary>
    public bool IsAddTile { get; init; }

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

    public string RemoveText { get; init; } = string.Empty;

    /// <summary>The machine's badge visual, or null when the machine has none.</summary>
    public object? Badge { get; init; }

    // The context menu is not part of the visual tree, so its commands live on the tile.
    public ICommand? OpenCommand { get; init; }

    public ICommand? ToggleRunCommand { get; init; }

    public ICommand? ResetCommand { get; init; }

    public ICommand? PowerOffCommand { get; init; }

    public ICommand? RemoveCommand { get; init; }
}

/// <summary>A row of the list that the [+] tile opens.</summary>
public sealed record MachineChoice(string ModuleId, string Title, object? Badge = null);

public sealed partial class HomeViewModel : ViewModelBase
{
    private const string OverviewTabId = "overview";
    private const string WorkspaceModuleId = "workspace";
    private const string SettingsModuleId = "settings";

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
    private readonly MachineInstances? _machines;
    private readonly IMachineCatalog? _machineProfiles;
    private readonly IDialogService? _dialogService;
    private bool _isActive;
    private object? _pendingTabParameter;

    public HomeViewModel(
        INavigationService navigationService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IModuleCatalog moduleCatalog,
        IOptions<AppOptions> options,
        IServiceProvider? serviceProvider = null,
        IEnumerable<HomeTabDescriptor>? tabDescriptors = null,
        MachineInstances? machines = null,
        IDialogService? dialogService = null,
        IMachineCatalog? machineCatalog = null)
    {
        _machines = machines;
        _dialogService = dialogService;
        _machineProfiles = machineCatalog;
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
        if (_machines is not null)
        {
            _machines.Changed += RefreshLaunchTiles;
        }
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

    public ObservableCollection<MachineChoice> AvailableMachines { get; } = [];

    /// <summary>True while the list of machines to add is shown over the page.</summary>
    [ObservableProperty]
    public partial bool IsAddMachineOpen { get; set; }

    [RelayCommand]
    private void ShowAddMachine()
    {
        AvailableMachines.Clear();
        foreach (ModuleNavigationDescriptor machine in _machines?.Available ?? [])
        {
            AvailableMachines.Add(new MachineChoice(machine.Id, _localizationService.GetString(machine.LabelKey), ResolveBadge(machine.Id)));
        }

        IsAddMachineOpen = true;
    }

    [RelayCommand]
    private void AddMachine(string? moduleId)
    {
        IsAddMachineOpen = false;
        if (_machines is not null && !string.IsNullOrWhiteSpace(moduleId))
        {
            _ = _machines.Add(moduleId);
        }
    }

    [RelayCommand]
    private void CancelAddMachine() => IsAddMachineOpen = false;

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

        (string? tabId, object? tabParameter) = parameter switch
        {
            HomeTabNavigationRequest request => (request.TabId, request.TabParameter),
            string text => (text, (object?)null),
            _ => (null, null),
        };

        if (!string.IsNullOrWhiteSpace(tabId))
        {
            HomeTabItem? targetTab = Tabs.FirstOrDefault(t => string.Equals(t.Id, tabId, StringComparison.OrdinalIgnoreCase));
            if (targetTab is not null)
            {
                if (!ReferenceEquals(SelectedTab, targetTab))
                {
                    _pendingTabParameter = tabParameter;
                    SelectedTab = targetTab;
                    return;
                }

                SelectedTab?.EnsureContent()?.OnNavigatedTo(tabParameter);
                return;
            }
        }

        SelectedTab?.EnsureContent()?.OnNavigatedTo(tabParameter);
    }

    public override void OnNavigatedFrom()
    {
        _isActive = false;
        _pendingTabParameter = null;
        IsAddMachineOpen = false;
        SelectedTab?.Content?.OnNavigatedFrom();
    }

    partial void OnSelectedTabChanged(HomeTabItem? oldValue, HomeTabItem? newValue)
    {
        if (!_isActive)
        {
            return;
        }

        object? parameter = _pendingTabParameter;
        _pendingTabParameter = null;
        oldValue?.Content?.OnNavigatedFrom();
        newValue?.EnsureContent()?.OnNavigatedTo(parameter);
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
        PopulateMachineTiles();
        PopulateToolTiles();
    }

    /// <summary>The machine's badge: the module presentation, or the legacy app resource for machines without one.</summary>
    private object? ResolveBadge(string moduleId)
    {
        MachinePresentation? presentation = _machineProfiles?.Find(moduleId);
        return presentation is null
            ? Application.Current?.TryFindResource($"MachineLogo.{moduleId}")
            : new MachineBadgeView { Presentation = presentation };
    }

    private void PopulateMachineTiles()
    {
        EmulatorTiles.Clear();
        if (_machines is null)
        {
            return;
        }

        foreach (MachineInstance machine in _machines.Items)
        {
            string title = machine.WithNumber(_localizationService.GetString(machine.Machine.LabelKey), " #");
            HomeLaunchTile tile = new(machine.ModuleId, machine.Machine.Glyph, title, isEmulator: true)
            {
                Machine = machine,
                TileId = machine.Key,
                Badge = ResolveBadge(machine.ModuleId),
                OpenText = _localizationService.GetString("Home_LaunchButton"),
                ResetText = _localizationService.GetString("Home_MenuReset"),
                PowerOffText = _localizationService.GetString("Home_MenuPowerOff"),
                RemoveText = _localizationService.GetString("Home_MenuRemove"),
                OpenCommand = new AsyncRelayCommand(() => _navigationService.NavigateToAsync(machine.Machine.ViewModelType, machine)),
                ToggleRunCommand = new RelayCommand(() => WithMachine(machine, controller =>
                    ActivityOf(machine) == MachineActivity.Running ? controller.Stop() : controller.Start())),
                ResetCommand = new RelayCommand(() => WithMachine(machine, controller => controller.Reset())),
                PowerOffCommand = new RelayCommand(() => WithMachine(machine, controller => controller.PowerOff())),
                RemoveCommand = new RelayCommand(() => RemoveMachine(machine, title)),
            };
            RefreshMachineState(tile);
            EmulatorTiles.Add(tile);
        }

        if (_machines.Available.Count > 0)
        {
            EmulatorTiles.Add(new HomeLaunchTile("add", "\uE710", _localizationService.GetString("Home_AddMachine"), isEmulator: false)
            {
                IsAddTile = true,
                OpenText = _localizationService.GetString("Home_AddButton"),
                OpenCommand = ShowAddMachineCommand,
            });
        }
    }

    private void PopulateToolTiles()
    {
        ToolTiles.Clear();

        foreach (string moduleId in ToolModuleIds)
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
            string id = module.Id;
            ToolTiles.Add(new HomeLaunchTile(id, glyph, title, isEmulator: false)
            {
                OpenText = _localizationService.GetString("Home_LaunchButton"),
                OpenCommand = new AsyncRelayCommand(() => OpenModuleAsync(id)),
            });
        }
    }

    /// <summary>With opening it, the only way the start page creates a machine: when the user asks the menu to do something with it.</summary>
    private void WithMachine(MachineInstance machine, Func<IEmulatorRuntimeController, bool> action)
    {
        if (_machines?.Open(machine) is IEmulatorRuntimeController controller)
        {
            _ = action(controller);
        }
    }

    private void RemoveMachine(MachineInstance machine, string title)
    {
        // A machine that is off holds nothing; any other loses its memory and unsaved media.
        if (ActivityOf(machine) != MachineActivity.Off
            && _dialogService?.ShowConfirm(
                _localizationService.GetString("Home_RemoveConfirmTitle"),
                _localizationService.Format("Home_RemoveConfirmFormat", title)) != DialogResult.Yes)
        {
            return;
        }

        _ = _machines?.Remove(machine);
    }

    private static MachineActivity ActivityOf(MachineInstance machine) =>
        (machine.ViewModel as MachineViewModelBase)?.Activity ?? MachineActivity.Off;

    private void RefreshMachineStates()
    {
        foreach (HomeLaunchTile tile in EmulatorTiles.ToArray())
        {
            RefreshMachineState(tile);
        }
    }

    private void RefreshMachineState(HomeLaunchTile tile)
    {
        if (tile.Machine is not { } machine)
        {
            return;
        }

        tile.Activity = ActivityOf(machine);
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
