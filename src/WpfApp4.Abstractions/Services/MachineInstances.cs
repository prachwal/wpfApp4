using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.ViewModels;

namespace WpfApp4.Services;

/// <summary>
/// The copy a machine's scope belongs to, for what must differ between copies, such as a folder on disk. A module that
/// needs it registers it as scoped; <see cref="MachineInstances"/> sets the number before it creates the machine.
/// </summary>
public sealed class MachineCopy
{
    public int Number { get; set; } = 1;
}

/// <summary>One machine the user added to the start page: its own DI scope, so its own session, state and media.</summary>
public sealed class MachineInstance
{
    internal MachineInstance(ModuleNavigationDescriptor machine, int number, string? profileId)
    {
        Machine = machine;
        Number = number;
        ProfileId = profileId;
    }

    public ModuleNavigationDescriptor Machine { get; }

    public string ModuleId => Machine.Id;

    /// <summary>1 for the first copy of a machine.</summary>
    public int Number { get; }

    /// <summary>"vic20", "vic20-2".</summary>
    public string Key => WithNumber(ModuleId);

    public string? ProfileId { get; internal set; }

    /// <summary>The copy's own attached devices, as saved.</summary>
    public string? Expansions { get; internal set; }

    /// <summary>The copy's board configuration as compact JSON, as saved; kept as text even when it cannot be read now.</summary>
    public string? Configuration { get; internal set; }

    /// <summary>False until the copy is first opened; then its default media were offered once (see <see cref="IEmulatorFirstUseMedia"/>).</summary>
    public bool FirstUseDone { get; internal set; }

    /// <summary>The machine; null until it is first used, so that listing machines never creates one.</summary>
    public ViewModelBase? ViewModel { get; internal set; }

    internal IServiceScope? Scope { get; set; }

    /// <summary>Appends this copy's number to a name or an id of the machine; the first copy stays as it is.</summary>
    public string WithNumber(string id, string separator = "-") =>
        Number == 1 ? id : string.Create(CultureInfo.InvariantCulture, $"{id}{separator}{Number}");
}

/// <summary>
/// The machines on the start page. Machine modules register their session and view model as scoped, and every machine
/// here gets a scope of its own: resolving a machine from the root provider would create one that nothing shows.
/// </summary>
public sealed partial class MachineInstances : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IModuleCatalog _modules;
    private readonly IUserSettingsService _settings;
    private readonly ILogger _logger;
    private readonly Dictionary<string, CancellationTokenSource> _pendingDisplaySaves = new(StringComparer.OrdinalIgnoreCase);
    private List<MachineInstance>? _items;

    /// <summary>A slider drag changes the picture many times a second; the copy's options are written once it settles.</summary>
    private static readonly TimeSpan DisplaySaveDelay = TimeSpan.FromMilliseconds(500);

    public MachineInstances(IServiceScopeFactory scopes, IModuleCatalog modules, IUserSettingsService settings, ILogger<MachineInstances>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(settings);

        _scopes = scopes;
        _modules = modules;
        _settings = settings;
        _logger = logger ?? NullLogger<MachineInstances>.Instance;
    }

    /// <summary>Raised after a machine was added or removed.</summary>
    public event Action? Changed;

    /// <summary>Every machine that can be added: the loaded modules whose page controls an emulator.</summary>
    public IReadOnlyList<ModuleNavigationDescriptor> Available =>
    [
        .. _modules.LoadedModules
            .SelectMany(module => module.GetNavigationItems())
            .Where(item => typeof(IEmulatorRuntimeController).IsAssignableFrom(item.ViewModelType))
            .OrderBy(item => item.Order)
    ];

    /// <summary>In the order the user added them. Read from the settings on first use, after they were loaded.</summary>
    public IReadOnlyList<MachineInstance> Items => Load();

    public bool IsMachine(Type viewModelType) => Available.Any(item => item.ViewModelType == viewModelType);

    public MachineInstance Add(string moduleId)
    {
        ModuleNavigationDescriptor machine = Available.FirstOrDefault(item => item.Id == moduleId)
            ?? throw new ArgumentException($"'{moduleId}' is not a loaded machine.", nameof(moduleId));
        List<MachineInstance> items = Load();
        int number = 1;
        while (items.Any(item => item.ModuleId == moduleId && item.Number == number))
        {
            number++;
        }

        MachineInstance added = new(machine, number, profileId: null);
        items.Add(added);
        Save();
        Changed?.Invoke();
        return added;
    }

    /// <summary>The oldest copy of the machine with this view model type; adds one when there is none.</summary>
    public MachineInstance FirstOrAdd(Type viewModelType) =>
        Load().Where(item => item.Machine.ViewModelType == viewModelType).MinBy(item => item.Number)
        ?? Add(Available.First(item => item.ViewModelType == viewModelType).Id);

    public bool Remove(MachineInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!Load().Remove(instance))
        {
            return false;
        }

        // Power off first: it is where a machine saves what must survive.
        (instance.ViewModel as IEmulatorRuntimeController)?.PowerOff();
        Release(instance);
        ForgetDisplay(instance.Key);
        ForgetFirmware(instance.Key);
        Save();
        Changed?.Invoke();
        return true;
    }

    /// <summary>The machine's view model, created on the first call.</summary>
    public ViewModelBase Open(MachineInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (instance.ViewModel is { } existing)
        {
            return existing;
        }

        if (!Load().Contains(instance))
        {
            throw new InvalidOperationException($"Machine '{instance.Key}' was removed.");
        }

        IServiceScope scope = _scopes.CreateScope();
        if (scope.ServiceProvider.GetService<MachineCopy>() is { } copy)
        {
            copy.Number = instance.Number;
        }

        ViewModelBase viewModel = (ViewModelBase)scope.ServiceProvider.GetRequiredService(instance.Machine.ViewModelType);
        instance.Scope = scope;
        instance.ViewModel = viewModel;
        if (viewModel is MachineViewModelBase machine)
        {
            machine.CopySuffix = instance.WithNumber(string.Empty, " #");
        }

        // The shared settings remember one profile per machine type, so each copy restores its own.
        if (viewModel is IEmulatorProfileSelector selector && instance.ProfileId is { } saved && saved != selector.SelectedProfileId)
        {
            if (!selector.SelectProfile(saved))
            {
                // E.g. an id from an older version: the copy stays on its default profile, and the user is told instead of it changing silently.
                LogProfileNotRestored(instance.Key, saved, selector.SelectedProfileId);
                NotifyProfileNotRestored(scope.ServiceProvider, instance.Key, saved, selector.SelectedProfileId);
            }
        }

        // After the profile (a profile may replace the configuration), before the devices. Text that cannot be read stays saved until the next change.
        if (viewModel is IEmulatorConfigurationController configurable && instance.Configuration is { } savedConfiguration)
        {
            try
            {
                _ = configurable.SetConfiguration(ConfigurationFile.Parse(savedConfiguration));
            }
            catch (ConfigurationFileException exception)
            {
                LogConfigurationUnreadable(instance.Key, exception.Message);
            }
        }

        // After the profile: it decides which devices fit. One that cannot be attached now stays saved.
        if (viewModel is IEmulatorCopyExpansions expansions && instance.Expansions is { } attached)
        {
            foreach (string id in attached.Split(','))
            {
                _ = expansions.SetExpansionAttached(id, true);
            }
        }

        // A copy that never had a profile of its own keeps the one it started with.
        if (viewModel is IEmulatorProfileSelector started && instance.ProfileId != started.SelectedProfileId)
        {
            instance.ProfileId = started.SelectedProfileId;
            Save();
        }

        // Only the first open of a new copy: its default media (e.g. an AT's disk image) is offered once, so a later choice is never overwritten.
        if (viewModel is IEmulatorFirstUseMedia firstUse && !instance.FirstUseDone)
        {
            instance.FirstUseDone = true;
            Save();
            firstUse.MountFirstUseMedia();
        }

        // Before the observer is attached: restoring the picture must not write it back.
        if (viewModel is IEmulatorDisplayOptions display && _settings.Current.MachineDisplays.TryGetValue(instance.Key, out MachineDisplaySetting? picture))
        {
            ApplyDisplay(display, picture);
        }

        viewModel.PropertyChanged += OnMachinePropertyChanged;
        return viewModel;
    }

    public void Dispose()
    {
        foreach (MachineInstance instance in _items ?? [])
        {
            Release(instance);
        }
    }

    private List<MachineInstance> Load()
    {
        if (_items is not null)
        {
            return _items;
        }

        _items = [];
        IReadOnlyList<ModuleNavigationDescriptor> available = Available;
        foreach (MachineSetting saved in _settings.Current.Machines)
        {
            // A module that is not loaded now keeps its tiles in the settings (see Save).
            if (available.FirstOrDefault(item => item.Id == saved.ModuleId) is { } machine
                && !_items.Any(item => item.ModuleId == saved.ModuleId && item.Number == saved.Number))
            {
                _items.Add(new MachineInstance(machine, saved.Number, saved.ProfileId) { Expansions = saved.Expansions, FirstUseDone = saved.FirstUseDone, Configuration = saved.Configuration });
            }
        }

        return _items;
    }

    private void Release(MachineInstance instance)
    {
        if (instance.ViewModel is { } viewModel)
        {
            viewModel.PropertyChanged -= OnMachinePropertyChanged;
        }

        instance.Scope?.Dispose();
        instance.Scope = null;
        instance.ViewModel = null;
    }

    private void OnMachinePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_items?.FirstOrDefault(item => ReferenceEquals(item.ViewModel, sender)) is not { } instance)
        {
            return;
        }

        if (sender is IEmulatorDisplayOptions display && IsDisplayProperty(e.PropertyName))
        {
            SaveDisplayLater(instance.Key, new MachineDisplaySetting(
                display.ShowScanlines, display.EnableFrameBlending, display.PhosphorMode, display.CrtStrength, display.ColorBleed, display.Saturation, display.ScalingMode, display.PhosphorDecay, display.CrtCurvature, display.CrtGlow));
        }

        // Each machine names its profile property differently; all of them start with "Selected".
        if (e.PropertyName?.StartsWith("Selected", StringComparison.Ordinal) == true
            && sender is IEmulatorProfileSelector selector
            && instance.ProfileId != selector.SelectedProfileId)
        {
            instance.ProfileId = selector.SelectedProfileId;
            Save();
        }

        if (e.PropertyName == nameof(IEmulatorConfigurationController.Configuration) && sender is IEmulatorConfigurationController configurable)
        {
            string text = ConfigurationFile.Serialize(configurable.Configuration);
            if (instance.Configuration != text)
            {
                instance.Configuration = text;
                Save();
            }
        }

        if (e.PropertyName == nameof(IEmulatorExpansionController.Expansions) && sender is IEmulatorCopyExpansions expansions)
        {
            string joined = string.Join(',', expansions.Expansions
                .Where(item => item.IsAttached && expansions.CopyExpansionIds.Contains(item.Id))
                .Select(item => item.Id));
            string? attached = joined.Length == 0 ? null : joined;
            if (instance.Expansions != attached)
            {
                instance.Expansions = attached;
                Save();
            }
        }
    }

    private static bool IsDisplayProperty(string? name) =>
        name is nameof(IEmulatorDisplayOptions.ShowScanlines) or nameof(IEmulatorDisplayOptions.EnableFrameBlending)
            or nameof(IEmulatorDisplayOptions.PhosphorMode) or nameof(IEmulatorDisplayOptions.CrtStrength)
            or nameof(IEmulatorDisplayOptions.ColorBleed) or nameof(IEmulatorDisplayOptions.Saturation)
            or nameof(IEmulatorDisplayOptions.ScalingMode) or nameof(IEmulatorDisplayOptions.PhosphorDecay)
            or nameof(IEmulatorDisplayOptions.CrtCurvature) or nameof(IEmulatorDisplayOptions.CrtGlow);

    private static void ApplyDisplay(IEmulatorDisplayOptions display, MachineDisplaySetting picture)
    {
        display.ShowScanlines = picture.ShowScanlines;
        display.EnableFrameBlending = picture.EnableFrameBlending;
        display.PhosphorMode = picture.PhosphorMode;
        display.CrtStrength = picture.CrtStrength;
        display.ColorBleed = picture.ColorBleed;
        display.Saturation = picture.Saturation;
        display.ScalingMode = picture.ScalingMode;
        display.PhosphorDecay = picture.PhosphorDecay;
        display.CrtCurvature = picture.CrtCurvature;
        display.CrtGlow = picture.CrtGlow;
    }

    /// <summary>UI thread only. The newest picture replaces a pending write for the same copy.</summary>
    private void SaveDisplayLater(string key, MachineDisplaySetting picture)
    {
        if (_pendingDisplaySaves.Remove(key, out CancellationTokenSource? pending))
        {
            pending.Cancel();
        }

        if (_settings.Current.MachineDisplays.TryGetValue(key, out MachineDisplaySetting? saved) && saved == picture)
        {
            return;
        }

        CancellationTokenSource next = new();
        _pendingDisplaySaves[key] = next;
        _ = SaveDisplayAsync(key, picture, next.Token);
    }

    private async Task SaveDisplayAsync(string key, MachineDisplaySetting picture, CancellationToken token)
    {
        try
        {
            await Task.Delay(DisplaySaveDelay, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // The token is checked again inside the update: a copy removed meanwhile must not come back.
        await WriteDisplaysAsync(settings => token.IsCancellationRequested
            ? settings
            : settings with { MachineDisplays = WithDisplay(settings.MachineDisplays, key, picture) }).ConfigureAwait(false);
    }

    /// <summary>UI thread only. A copy that is removed loses its picture, so the next copy with this number starts fresh.</summary>
    private void ForgetDisplay(string key)
    {
        if (_pendingDisplaySaves.Remove(key, out CancellationTokenSource? pending))
        {
            pending.Cancel();
        }

        if (_settings.Current.MachineDisplays.ContainsKey(key))
        {
            _ = WriteDisplaysAsync(settings => settings with { MachineDisplays = WithoutDisplay(settings.MachineDisplays, key) });
        }
    }

    private void ForgetFirmware(string key)
    {
        if (_settings.Current.MachineFirmwares.ContainsKey(key))
        {
            _ = WriteFirmwareAsync(settings => settings with
            {
                MachineFirmwares = WithoutFirmware(settings.MachineFirmwares, key)
            });
        }
    }

    private static Dictionary<string, MachineDisplaySetting> WithDisplay(Dictionary<string, MachineDisplaySetting> displays, string key, MachineDisplaySetting picture)
    {
        Dictionary<string, MachineDisplaySetting> copy = new(displays, StringComparer.OrdinalIgnoreCase) { [key] = picture };
        return copy;
    }

    private static Dictionary<string, MachineDisplaySetting> WithoutDisplay(Dictionary<string, MachineDisplaySetting> displays, string key)
    {
        Dictionary<string, MachineDisplaySetting> copy = new(displays, StringComparer.OrdinalIgnoreCase);
        _ = copy.Remove(key);
        return copy;
    }

    private static Dictionary<string, MachineFirmwareSetting> WithoutFirmware(Dictionary<string, MachineFirmwareSetting> firmwares, string key)
    {
        Dictionary<string, MachineFirmwareSetting> copy = new(firmwares, StringComparer.OrdinalIgnoreCase);
        _ = copy.Remove(key);
        return copy;
    }

    private async Task WriteDisplaysAsync(Func<UserSettings, UserSettings> updater)
    {
        try
        {
            _ = await _settings.UpdateAsync(updater).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            System.Diagnostics.Trace.TraceWarning($"The machine picture was not saved: {exception.Message}");
        }
    }

    private async Task WriteFirmwareAsync(Func<UserSettings, UserSettings> updater)
    {
        try
        {
            _ = await _settings.UpdateAsync(updater).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            System.Diagnostics.Trace.TraceWarning($"The machine firmware settings were not cleared: {exception.Message}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The saved profile '{ProfileId}' of machine {Key} cannot be used; it starts with '{Fallback}'")]
    private partial void LogProfileNotRestored(string key, string profileId, string fallback);

    private static void NotifyProfileNotRestored(IServiceProvider services, string key, string profileId, string fallback)
    {
        if (services.GetService<INotificationService>() is { } notifications && services.GetService<ILocalizationService>() is { } localization)
        {
            _ = notifications.ShowWarning(localization.GetString("Machine_ProfileFallbackTitle"), localization.Format("Machine_ProfileFallback", key, profileId, fallback));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The saved configuration of machine {Key} cannot be read and is kept as it is: {Reason}")]
    private partial void LogConfigurationUnreadable(string key, string reason);

    private void Save() => _ = SaveAsync();

    private async Task SaveAsync()
    {
        HashSet<string> loadable = [.. Available.Select(item => item.Id)];
        MachineSetting[] current = [.. Load().Select(item => new MachineSetting(item.ModuleId, item.Number, item.ProfileId, item.Expansions, item.FirstUseDone, item.Configuration))];
        try
        {
            _ = await _settings.UpdateAsync(
                settings => settings with { Machines = [.. current, .. settings.Machines.Where(item => !loadable.Contains(item.ModuleId))] })
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            System.Diagnostics.Trace.TraceWarning($"The machine list was not saved: {exception.Message}");
        }
    }
}
