using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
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
public sealed class MachineInstances : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IModuleCatalog _modules;
    private readonly IUserSettingsService _settings;
    private List<MachineInstance>? _items;

    public MachineInstances(IServiceScopeFactory scopes, IModuleCatalog modules, IUserSettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(settings);

        _scopes = scopes;
        _modules = modules;
        _settings = settings;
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
            _ = selector.SelectProfile(saved);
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
                _items.Add(new MachineInstance(machine, saved.Number, saved.ProfileId) { Expansions = saved.Expansions });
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

        // Each machine names its profile property differently; all of them start with "Selected".
        if (e.PropertyName?.StartsWith("Selected", StringComparison.Ordinal) == true
            && sender is IEmulatorProfileSelector selector
            && instance.ProfileId != selector.SelectedProfileId)
        {
            instance.ProfileId = selector.SelectedProfileId;
            Save();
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

    private void Save() => _ = SaveAsync();

    private async Task SaveAsync()
    {
        HashSet<string> loadable = [.. Available.Select(item => item.Id)];
        MachineSetting[] current = [.. Load().Select(item => new MachineSetting(item.ModuleId, item.Number, item.ProfileId, item.Expansions))];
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
