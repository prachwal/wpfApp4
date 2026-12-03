using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Emu.ChipDemos;
using WpfApp4.Modules.ChipDemos.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.ChipDemos.ViewModels;

/// <summary>What the selected demo is doing: nothing, waiting for a run, or running its loop.</summary>
public enum ChipDemoSessionState
{
    Inactive,
    Active,
    Running,
}

/// <summary>
/// The chip demos page. Work on the engine is queued: every change of the selection, scenario or run waits for the
/// previous one. MCP calls the same members through <see cref="IChipDemosController"/> on the UI thread.
/// </summary>
public sealed partial class ChipDemosViewModel : ViewModelBase, IChipDemosController, IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _userSettings;
    private readonly ILogger<ChipDemosViewModel> _logger;
    private readonly ChipDemoRunner _runner = new(TimeProvider.System);
    private DispatcherTimer? _refreshTimer;
    private readonly Dictionary<string, string> _scenarioChoices;
    private Task _transition = Task.CompletedTask;
    private int _pendingTransitions;
    private bool _syncingScenario;
    private bool _disposed;
    // The scenarios of the selected demo, replaced together with the selection (see OnSelectedChanged).
    private IReadOnlyList<ChipScenario> _scenarios = [];

    [ObservableProperty]
    private ChipDemoItemViewModel? _selected;

    [ObservableProperty]
    private ChipScenario? _selectedScenario;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRunning))]
    private ChipDemoSessionState _state;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EventsNewestFirst))]
    private DemoSnapshot? _snapshot;

    [ObservableProperty]
    private IReadOnlyList<ChipDemoTraceInfo> _traces = [];

    [ObservableProperty]
    private string? _error;

    /// <summary>The picture frame of the selected demo as an image, or null when the demo has none.</summary>
    [ObservableProperty]
    private ImageSource? _frameImage;

    // The frame last turned into FrameImage: a live demo gets a new version per step, a picture demo keeps its version until it is re-rendered.
    private string? _frameShownFor;
    private long _frameShownVersion = -1;

    public ChipDemosViewModel(ILocalizationService localization, IUserSettingsService userSettings, ILogger<ChipDemosViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(userSettings);
        ArgumentNullException.ThrowIfNull(logger);
        _localization = localization;
        _userSettings = userSettings;
        _logger = logger;

        UserSettings settings = userSettings.Current;
        _scenarioChoices = new Dictionary<string, string>(settings.ChipDemoScenarios, StringComparer.Ordinal);
        DemoItems = new ObservableCollection<ChipDemoItemViewModel>(
            ChipDemoCatalog.CreateAll().Select(demo => new ChipDemoItemViewModel(demo, localization)));
        DemosView = CollectionViewSource.GetDefaultView(DemoItems);
        DemosView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ChipDemoItemViewModel.Group)));
        Catalog = DemoItems.Select(item => ChipDemoContractMapper.Describe(item.Demo)).ToArray();


        Selected = DemoItems.FirstOrDefault(item => item.Id == settings.ChipDemoSelected) ?? DemoItems.FirstOrDefault();
    }

    public override string Title => _localization.GetString("ChipDemos_Title");

    public ILocalizationService Loc => _localization;

    public ObservableCollection<ChipDemoItemViewModel> DemoItems { get; }

    /// <summary>The list, grouped by the engine's group (the platform or chip family).</summary>
    public ICollectionView DemosView { get; }

    public ObservableCollection<DemoParameterViewModel> Parameters { get; } = [];

    public IReadOnlyList<ChipDemoInfo> Catalog { get; }

    public IReadOnlyList<ChipScenario> Scenarios => _scenarios;

    public bool IsRunning => State == ChipDemoSessionState.Running;

    public bool IsBusy => _pendingTransitions > 0;

    public IReadOnlyList<DemoEvent> EventsNewestFirst => Snapshot?.Events.Reverse().ToArray() ?? [];

    public override void OnNavigatedTo()
    {
        _refreshTimer ??= CreateRefreshTimer();
        _refreshTimer.Start();
        Refresh(force: true);
    }

    public override void OnNavigatedFrom() => _refreshTimer?.Stop();

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync() => Enqueue(() => RunCoreAsync(verdictOnly: false));

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task StopAsync() => Enqueue(StopCoreAsync);

    [RelayCommand(CanExecute = nameof(CanCheck))]
    private Task CheckAsync() => Enqueue(() => RunCoreAsync(verdictOnly: true));

    [RelayCommand(CanExecute = nameof(CanRunAll))]
    private Task RunAllAsync() => Enqueue(RunAllCoreAsync);

    private bool CanStart() => Selected is not null && State != ChipDemoSessionState.Running && !IsBusy;

    private bool CanStop() => State == ChipDemoSessionState.Running;

    private bool CanCheck() => Selected is not null && !IsBusy;

    private bool CanRunAll() => !IsBusy;

    public ChipDemoStatusInfo GetStatus(int maxEvents)
    {
        Refresh(force: true);
        ChipDemoItemViewModel? selected = Selected;
        DemoSnapshot? snapshot = Snapshot;
        IReadOnlyDictionary<string, double> values = selected?.Demo.Values ?? new Dictionary<string, double>();
        ChipDemoValueInfo[] parameterValues = selected is null
            ? []
            : selected.Demo.Parameters.Select(parameter => new ChipDemoValueInfo(parameter.Key, values[parameter.Key])).ToArray();

        return new ChipDemoStatusInfo(
            selected?.Id,
            SelectedScenario?.Id,
            State.ToString(),
            IsRunning,
            Error,
            parameterValues,
            snapshot?.Registers.Select(ChipDemoContractMapper.Register).ToArray() ?? [],
            snapshot?.Leds.Select(ChipDemoContractMapper.Led).ToArray() ?? [],
            (snapshot?.Events ?? []).TakeLast(Math.Clamp(maxEvents, 0, 512)).Select(ChipDemoContractMapper.Event).ToArray(),
            Traces,
            snapshot?.Text,
            ChipDemoContractMapper.Verdict(selected?.LastVerdict));
    }

    public void Run(string demoId, string? scenarioId, string mode)
    {
        bool verdictOnly = ParseMode(mode);
        ChipDemoItemViewModel item = Find(demoId);
        ChipScenario? scenario = scenarioId is null ? null : ScenarioOf(item, scenarioId);
        if (!ReferenceEquals(Selected, item))
        {
            Selected = item;
        }

        if (scenario is not null && SelectedScenario?.Id != scenario.Id)
        {
            SelectedScenario = Scenarios.First(candidate => candidate.Id == scenario.Id);
        }

        _ = Enqueue(() => RunCoreAsync(verdictOnly));
    }

    public void StopRun() => _ = Enqueue(StopCoreAsync);

    public ChipDemoVerdictInfo? GetResult(string demoId) => ChipDemoContractMapper.Verdict(Find(demoId).LastVerdict);

    public ChipDemoFrameInfo? GetFrame(string demoId)
    {
        DemoFrame? frame = Find(demoId).Demo.Snapshot().Frame;
        if (frame is null)
        {
            return null;
        }

        (int resolutionWidth, int resolutionHeight) = frame.Resolution ?? (frame.Width, frame.Height);
        return new ChipDemoFrameInfo(frame.Width, frame.Height, resolutionWidth, resolutionHeight, frame.PixelAspect, frame.Version, frame.Pixels);
    }

    public void SetParameter(string demoId, string key, double value)
    {
        ChipDemoItemViewModel item = Find(demoId);
        item.Demo.SetParameter(key, value);
        if (ReferenceEquals(item, Selected))
        {
            SyncParameterViews(item);
            Refresh(force: true);
        }

        SaveSettings();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _refreshTimer?.Stop();
        SaveSettings();
        _runner.StopAsync().GetAwaiter().GetResult();
    }

    partial void OnSelectedChanged(ChipDemoItemViewModel? value)
    {
        Error = null;
        // The list goes first: the ComboBox matches SelectedScenario against its items (by Id), so an old list
        // would map the new scenario onto a same-id scenario of the previous demo and push that one back.
        _scenarios = value?.Demo.Scenarios ?? [];
        OnPropertyChanged(nameof(Scenarios));
        _syncingScenario = true;
        try
        {
            // ChipScenario equality is by Id, so setting a same-Id scenario of the new demo would be a no-op and keep
            // the previous demo's object (and its Description). Clear first so the new object is stored.
            SelectedScenario = null;
            SelectedScenario = value is null ? null : RememberedScenario(value);
        }
        finally
        {
            _syncingScenario = false;
        }

        Parameters.Clear();
        if (value is not null)
        {
            RestoreSavedParameters(value);
            BuildParameters(value);
        }

        SaveSettings();
        NotifyCommands();
        Refresh(force: true);
        _ = Enqueue(async () =>
        {
            await DeactivateCoreAsync();
            if (Selected is { } item)
            {
                ActivateCore(item);
            }
        });
    }

    partial void OnSelectedScenarioChanged(ChipScenario? value)
    {
        if (_syncingScenario || value is null || Selected is not { } item)
        {
            return;
        }

        _scenarioChoices[item.Id] = value.Id;
        if (item.LastVerdict is { ScenarioId: { } verdictScenario } && verdictScenario != value.Id)
        {
            item.LastVerdict = null;
        }

        BuildParameters(item);
        SaveSettings();
        NotifyCommands();
        _ = Enqueue(() => SwitchScenarioCoreAsync(item, value));
    }

    partial void OnStateChanged(ChipDemoSessionState value) => NotifyCommands();

    private void NotifyCommands()
    {
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        CheckCommand.NotifyCanExecuteChanged();
        RunAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Queues a transition behind the previous one. The work runs on the UI thread; a failure is shown, not rethrown.</summary>
    private Task Enqueue(Func<Task> work)
    {
        _pendingTransitions++;
        NotifyCommands();
        Task task = RunTransitionAsync(_transition, work);
        _transition = task;
        return task;
    }

    private async Task RunTransitionAsync(Task previous, Func<Task> work)
    {
        // The previous transition never faults: its failure is caught below and shown.
        await previous;
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            LogTransitionFailed(_logger, ex);
        }
        finally
        {
            _pendingTransitions--;
            NotifyCommands();
        }
    }

    private async Task DeactivateCoreAsync()
    {
        await _runner.StopAsync();
        State = ChipDemoSessionState.Inactive;
    }

    private void ActivateCore(ChipDemoItemViewModel item)
    {
        if (SelectedScenario is { } scenario && ReferenceEquals(item, Selected))
        {
            item.Demo.SelectScenario(scenario.Id);
        }
        else
        {
            item.Demo.Reset();
        }

        SyncParameterViews(item);
        State = ChipDemoSessionState.Active;
        Refresh(force: true);
    }

    private async Task StopCoreAsync()
    {
        if (State != ChipDemoSessionState.Running)
        {
            return;
        }

        await _runner.StopAsync();
        State = ChipDemoSessionState.Active;
        Refresh(force: true);
    }

    /// <summary>
    /// Verdict-only runs the checks once. Otherwise a scenario demo gets its verdict first, then it runs
    /// interactively from its scenario start (sound demos run at once).
    /// </summary>
    private async Task RunCoreAsync(bool verdictOnly)
    {
        if (Selected is not { } item || State == ChipDemoSessionState.Inactive)
        {
            return;
        }

        ChipDemo demo = item.Demo;
        Error = null;
        if (verdictOnly || demo.Family == DemoFamily.Scenario)
        {
            await _runner.StopAsync();
            State = ChipDemoSessionState.Active;
            item.LastVerdict = await RunVerdictAsync(demo);
            if (verdictOnly)
            {
                Refresh(force: true);
                return;
            }

            if (demo.ScenarioId is { } scenarioId)
            {
                demo.SelectScenario(scenarioId);
                SyncParameterViews(item);
            }
        }

        await _runner.StartInteractiveAsync(demo);
        State = ChipDemoSessionState.Running;
        Refresh(force: true);
    }

    private async Task SwitchScenarioCoreAsync(ChipDemoItemViewModel item, ChipScenario scenario)
    {
        if (State == ChipDemoSessionState.Inactive || !ReferenceEquals(Selected, item))
        {
            return;
        }

        bool wasRunning = State == ChipDemoSessionState.Running;
        if (wasRunning)
        {
            await StopCoreAsync();
        }

        item.Demo.SelectScenario(scenario.Id);
        SyncParameterViews(item);
        Refresh(force: true);
        if (wasRunning)
        {
            await RunCoreAsync(verdictOnly: false);
        }
    }

    private async Task RunAllCoreAsync()
    {
        await DeactivateCoreAsync();
        foreach (ChipDemoItemViewModel item in DemoItems)
        {
            item.LastVerdict = await _runner.RunAutoAsync(item.Demo, CancellationToken.None);
        }

        if (Selected is { } selected)
        {
            ActivateCore(selected);
        }

        Refresh(force: true);
    }

    private Task<DemoVerdict> RunVerdictAsync(ChipDemo demo) => demo.ScenarioId is { } scenarioId
        ? _runner.RunScenarioAsync(demo, scenarioId, CancellationToken.None)
        : _runner.RunAutoAsync(demo, CancellationToken.None);

    /// <summary>Publishes the demo's snapshot. A timer tick skips the work while nothing runs.</summary>
    private void Refresh(bool force)
    {
        if (Selected is null)
        {
            Snapshot = null;
            Traces = [];
            FrameImage = null;
            return;
        }

        if (!force && !IsRunning && Snapshot is not null)
        {
            return;
        }

        // The loop ended on its own (an exception in a step): the session falls back to Active and shows why.
        if (State == ChipDemoSessionState.Running && !_runner.IsRunning && !IsBusy)
        {
            State = ChipDemoSessionState.Active;
            Error = _runner.LastError?.Message;
        }

        DemoSnapshot snapshot = Selected.Demo.Snapshot();
        Snapshot = snapshot;
        ShowFrame(snapshot.Frame, Selected.Id);
        long clockHz = Selected.Demo.ClockHz;
        Traces = snapshot.Traces.Select(trace => ChipDemoContractMapper.Trace(trace, clockHz)).ToArray();
    }

    private void ShowFrame(DemoFrame? frame, string demoId)
    {
        if (frame is null)
        {
            FrameImage = null;
            _frameShownFor = null;
            return;
        }

        if (frame.Version == _frameShownVersion && demoId == _frameShownFor)
        {
            return;
        }

        _frameShownFor = demoId;
        _frameShownVersion = frame.Version;
        FrameImage = DemoFrameBitmap.Create(frame);
    }

    /// <summary>Created on the UI thread (when the page opens), because a DispatcherTimer belongs to the thread that makes it.</summary>
    private DispatcherTimer CreateRefreshTimer()
    {
        DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
        timer.Tick += (_, _) => Refresh(force: false);
        return timer;
    }

    private void BuildParameters(ChipDemoItemViewModel item)
    {
        Parameters.Clear();
        IReadOnlyList<string>? keys = SelectedScenario?.ParameterKeys;
        IReadOnlyDictionary<string, double> values = item.Demo.Values;
        foreach (DemoParameter parameter in item.Demo.Parameters)
        {
            if (keys is not null && !keys.Contains(parameter.Key))
            {
                continue;
            }

            DemoParameterViewModel viewModel = new(item.Demo, parameter);
            if (values.TryGetValue(parameter.Key, out double current))
            {
                viewModel.Reflect(current);
            }

            viewModel.ValueApplied += (_, _) =>
            {
                item.NotifyClockChanged();
                SaveSettings();
                Refresh(force: true);
            };
            Parameters.Add(viewModel);
        }
    }

    private void SyncParameterViews(ChipDemoItemViewModel item)
    {
        if (!ReferenceEquals(item, Selected))
        {
            return;
        }

        IReadOnlyDictionary<string, double> values = item.Demo.Values;
        foreach (DemoParameterViewModel viewModel in Parameters)
        {
            if (values.TryGetValue(viewModel.Parameter.Key, out double current) && viewModel.Value != current)
            {
                viewModel.Reflect(current);
            }
        }

        item.NotifyClockChanged();
    }

    private ChipScenario? RememberedScenario(ChipDemoItemViewModel item)
    {
        _scenarioChoices.TryGetValue(item.Id, out string? remembered);
        return _scenarios.FirstOrDefault(scenario => scenario.Id == remembered) ?? (_scenarios.Count > 0 ? _scenarios[0] : null);
    }

    /// <summary>Restores saved values before the parameter list is built. Actions are events, never restored.</summary>
    private void RestoreSavedParameters(ChipDemoItemViewModel item)
    {
        if (!_userSettings.Current.ChipDemoParameters.TryGetValue(item.Id, out Dictionary<string, double>? values))
        {
            return;
        }

        foreach (DemoParameter parameter in item.Demo.Parameters)
        {
            if (parameter.Kind == DemoParameterKind.Action || !values.TryGetValue(parameter.Key, out double saved))
            {
                continue;
            }

            try
            {
                item.Demo.SetParameter(parameter.Key, saved);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                LogSkippedParameter(_logger, parameter.Key, item.Id, ex);
            }
        }
    }

    private void SaveSettings()
    {
        Dictionary<string, string> scenarios = new(_scenarioChoices, StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, double>> parameters = new(StringComparer.Ordinal);
        foreach (ChipDemoItemViewModel item in DemoItems)
        {
            parameters[item.Id] = item.Demo.Values
                .Where(pair => !IsAction(item.Demo, pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }

        string? selectedId = Selected?.Id;
        _ = _userSettings.UpdateAsync(settings => settings with
        {
            ChipDemoSelected = selectedId,
            ChipDemoScenarios = scenarios,
            ChipDemoParameters = parameters,
        });
    }

    private static bool IsAction(ChipDemo demo, string key) =>
        demo.Parameters.Any(parameter => parameter.Key == key && parameter.Kind == DemoParameterKind.Action);

    private ChipDemoItemViewModel Find(string demoId) =>
        DemoItems.FirstOrDefault(item => item.Id == demoId)
        ?? throw new KeyNotFoundException($"Unknown chip demo: {demoId}.");

    private static ChipScenario ScenarioOf(ChipDemoItemViewModel item, string scenarioId) =>
        item.Demo.Scenarios.FirstOrDefault(scenario => scenario.Id == scenarioId)
        ?? throw new KeyNotFoundException($"Unknown scenario {scenarioId} of chip demo {item.Id}.");

    private static bool ParseMode(string mode) => mode.ToLowerInvariant() switch
    {
        "interactive" => false,
        "auto" => true,
        _ => throw new ArgumentException("Mode must be 'interactive' or 'auto'."),
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "A chip demo transition failed.")]
    private static partial void LogTransitionFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped the saved value of parameter {Parameter} of chip demo {Demo}: out of range.")]
    private static partial void LogSkippedParameter(ILogger logger, string parameter, string demo, Exception exception);
}
