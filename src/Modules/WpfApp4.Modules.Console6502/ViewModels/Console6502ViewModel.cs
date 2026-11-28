using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Machines.Console6502;
using WpfApp4.Modules.Console6502.Behaviors;
using WpfApp4.Modules.Console6502.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Console 6502 screen: transport, display options, raw program loading, states and the 6502 debugger.</summary>
public sealed partial class Console6502ViewModel :
    ViewModelBase,
    IConsoleKeyboardSink,
    IEmulatorRuntimeController,
    IEmulatorCaptureController,
    IEmulatorDisplayOptions,
    IEmulatorSpeedController,
    IEmulatorProfileSelector,
    IEmulatorStateController,
    IEmulatorDebuggerController,
    IEmulatorProgramController,
    IDisposable
{
    public const string SpeedRealtime = "100%";
    public const string SpeedUnlimited = "Unlimited";

    private readonly Console6502EmulatorSession _session;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly DispatcherTimer? _presentTimer;
    private readonly FrameBlender _frameBlender = new();
    private readonly uint[] _frame = new uint[Console6502EmulatorSession.FrameWidth * Console6502EmulatorSession.FrameHeight];
    private WriteableBitmap? _bitmap;
    private CancellationTokenSource? _loopCancellation;
    private Thread? _loopThread;
    private byte[]? _quickSaveSlot;
    private long _renderedVersion = -1;
    private int _refreshDivider;
    private volatile bool _isRunningFlag;
    private volatile bool _isUnlimitedFlag;
    private bool _isSyncingProfile;
    private bool _disposed;

    public Console6502ViewModel(
        Console6502EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(localizationService);

        _session = session;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        Debugger = new Mos6502DebuggerViewModel(
            title: localizationService.GetString("Nav_Console6502") + " · MOS 6502",
            localizationService: localizationService,
            isAvailable: () => IsPoweredOn,
            readRegisters: ReadRegisters,
            readMemory: ReadMemory,
            disassembleAt: DisassembleAt,
            stepInstruction: StepInstruction,
            stepFrame: StepSingleFrame,
            toggleBreakpoint: ToggleBreakpoint,
            clearBreakpoints: ClearBreakpoints,
            getBreakpoints: GetBreakpoints,
            defaultMemoryAddressHex: "0200");

        if (userSettingsService.Current.MachineProfiles.TryGetValue(MachineId, out string? savedId)
            && Console6502Profile.FindById(savedId) is { } saved && saved != session.SelectedProfile)
        {
            session.Reconfigure(saved);
        }

        _isSyncingProfile = true;
        SelectedProfile = session.SelectedProfile;
        _isSyncingProfile = false;
        UpdateTelemetry(0);
        localizationService.LanguageChanged += OnLanguageChanged;

        // Tylko dispatcher aplikacji: dispatcher przypadkowego wątku testowego uruchomiłby drugi wątek emulacji.
        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null)
        {
            _presentTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, OnPresentTick, dispatcher);
            _presentTimer.Stop();
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Nav_Console6502");

    public string MachineId => "console6502";

    public string CpuArchitecture => "MOS 6502";

    public string StateFileExtension => ".c65state";

    public Mos6502DebuggerViewModel Debugger { get; }

    public IReadOnlyList<Console6502Profile> AvailableProfiles { get; } = Console6502Profile.All;

    public IReadOnlyList<string> AvailableProfileIds { get; } = [.. Console6502Profile.All.Select(p => p.Id)];

    public IReadOnlyList<string> AvailableSpeedModes { get; } = [SpeedRealtime, SpeedUnlimited];

    public IReadOnlyList<MonitorPhosphorMode> AvailablePhosphorModes { get; } = Enum.GetValues<MonitorPhosphorMode>();

    public string SelectedProfileId => SelectedProfile.Id;

    [ObservableProperty]
    public partial Console6502Profile SelectedProfile { get; set; } = Console6502Profile.All[0];

    [ObservableProperty]
    public partial ImageSource? ScreenImage { get; set; }

    [ObservableProperty]
    public partial bool IsPoweredOn { get; set; } = true;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool ShowScanlines { get; set; }

    [ObservableProperty]
    public partial bool EnableFrameBlending { get; set; } = true;

    [ObservableProperty]
    public partial MonitorPhosphorMode PhosphorMode { get; set; } = MonitorPhosphorMode.Color;

    [ObservableProperty]
    public partial string SelectedSpeedMode { get; set; } = SpeedRealtime;

    [ObservableProperty]
    public partial bool ShowDebugger { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QuickLoadCommand))]
    public partial bool HasQuickSave { get; set; }

    [ObservableProperty]
    public partial string CommandInputText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadAddressHex { get; set; } = "0200";

    [ObservableProperty]
    public partial string StartAddressHex { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TelemetryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public bool IsUnlimitedSpeed
    {
        get => SelectedSpeedMode == SpeedUnlimited;
        set => SelectedSpeedMode = value ? SpeedUnlimited : SpeedRealtime;
    }

    public bool IsDebuggerOpen
    {
        get => ShowDebugger;
        set => ShowDebugger = value;
    }

    public string? ProgramError { get; private set; }

    public bool IsRecordingWav => false;

    public override void OnNavigatedTo()
    {
        if (IsPoweredOn)
        {
            _ = Start();
        }
    }

    public override void OnNavigatedFrom()
    {
        _presentTimer?.Stop();
        StopLoop();
        IsRunning = false;
    }

    public bool PowerOn()
    {
        _session.Reset();
        _frameBlender.Reset();
        IsPoweredOn = true;
        _bitmap = null;
        _renderedVersion = -1;
        return Start();
    }

    public bool PowerOff()
    {
        _presentTimer?.Stop();
        StopLoop();
        IsPoweredOn = false;
        IsRunning = false;
        ScreenImage = null;
        _bitmap = null;
        _frameBlender.Reset();
        return true;
    }

    public bool Start()
    {
        if (!IsPoweredOn)
        {
            return PowerOn();
        }

        IsRunning = true;
        _isRunningFlag = true;
        Present();

        // Without a dispatcher (unit tests) the machine is stepped explicitly with StepSingleFrame.
        if (_presentTimer is not null)
        {
            StartLoop();
            _presentTimer.Start();
        }

        return true;
    }

    public bool Stop()
    {
        IsRunning = false;
        _isRunningFlag = false;
        return true;
    }

    public bool Reset()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        _session.Reset();
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    public bool InsertDisk(string filePath, int driveIndex = 0) => false;

    public bool EjectDisk(int driveIndex = 0) => false;

    public bool LoadTape(string filePath) => false;

    public bool TapeControl(string action) => false;

    public bool SendText(string text) => IsPoweredOn && !string.IsNullOrEmpty(text) && _session.TypeText(text);

    public void TypeText(string text) => _ = SendText(text);

    public EmulatorRuntimeStatus GetStatus() => new(
        MachineId, SelectedProfile.DisplayName, IsRunning, null, null, null, _session.ReadScreenText(), IsPoweredOn);

    public bool SelectProfile(string profileId)
    {
        if (Console6502Profile.FindById(profileId) is not { } profile)
        {
            return false;
        }

        SelectedProfile = profile;
        return true;
    }

    public bool LoadProgram(string filePath, ushort loadAddress, ushort? startAddress = null)
    {
        ProgramError = null;
        if (!IsPoweredOn)
        {
            return FailProgram(_localizationService.GetString("Machine_PoweredOffBanner"));
        }

        try
        {
            // The file cannot be larger than RAM; check before reading it into memory.
            long length = new FileInfo(filePath).Length;
            if (length is < 1 or > Console6502Machine.RamLength)
            {
                return FailProgram(_localizationService.GetString("Console6502_ProgramDoesNotFit"));
            }

            _session.LoadProgram(File.ReadAllBytes(filePath), loadAddress, startAddress);
            StatusMessage = _localizationService.Format("Console6502_ProgramLoadedFormat", Path.GetFileName(filePath), loadAddress.ToString("X4", CultureInfo.InvariantCulture));
            Present();
            return true;
        }
        catch (ArgumentException)
        {
            return FailProgram(_localizationService.GetString("Console6502_ProgramDoesNotFit"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return FailProgram(_localizationService.Format("Console6502_FileErrorFormat", Path.GetFileName(filePath)));
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters() => _session.ReadRegisters();

    public byte[] ReadMemory(ushort address, int length) => _session.ReadMemory(address, length);

    public string DisassembleAt(ushort address, int instructionCount) => _session.DisassembleAt(address, instructionCount);

    public void StepInstruction()
    {
        _session.StepInstruction();
        Present();
        RefreshDebugger();
    }

    /// <summary>Runs one frame outside the emulation thread (debugger "frame" button and tests).</summary>
    public void StepSingleFrame()
    {
        if (!IsPoweredOn)
        {
            return;
        }

        if (_session.StepFrame())
        {
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }

        Present();
        RefreshDebugger();
    }

    public bool ToggleBreakpoint(ushort address)
    {
        bool added = _session.ToggleBreakpoint(address);
        RefreshDebugger();
        return added;
    }

    public void ClearBreakpoints()
    {
        _session.ClearBreakpoints();
        RefreshDebugger();
    }

    public IReadOnlyList<ushort> GetBreakpoints() => _session.GetBreakpoints();

    bool IEmulatorStateController.QuickSave()
    {
        if (!IsPoweredOn)
        {
            return false;
        }

        _quickSaveSlot = _session.SaveState();
        HasQuickSave = true;
        StatusMessage = _localizationService.GetString("Emulator_QuickSavedStatus");
        return true;
    }

    bool IEmulatorStateController.QuickLoad()
    {
        if (!IsPoweredOn || _quickSaveSlot is null)
        {
            return false;
        }

        _session.LoadState(_quickSaveSlot);
        AfterMachineReplaced();
        StatusMessage = _localizationService.GetString("Emulator_QuickLoadedStatus");
        return true;
    }

    public bool SaveStateToFile(string filePath)
    {
        if (!IsPoweredOn || string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            File.WriteAllBytes(filePath, _session.SaveState());
            StatusMessage = _localizationService.Format("Emulator_StateSavedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusMessage = _localizationService.Format("Console6502_FileErrorFormat", Path.GetFileName(filePath));
            return false;
        }
    }

    public bool LoadStateFromFile(string filePath)
    {
        if (!IsPoweredOn || !File.Exists(filePath))
        {
            return false;
        }

        try
        {
            _session.LoadState(File.ReadAllBytes(filePath));
            AfterMachineReplaced();
            StatusMessage = _localizationService.Format("Emulator_StateLoadedFormat", Path.GetFileName(filePath));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusMessage = _localizationService.Format("Console6502_FileErrorFormat", Path.GetFileName(filePath));
            return false;
        }
    }

    public bool SaveScreenshotToFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !IsPoweredOn)
        {
            return false;
        }

        uint[] pixels = new uint[_frame.Length];
        long version = -1;
        _ = _session.TryRender(ref version, pixels);
        PngFrameExporter.ApplyPhosphorFilter(pixels, PhosphorMode);
        try
        {
            return PngFrameExporter.SaveBgra32(filePath, pixels, Console6502EmulatorSession.FrameWidth, Console6502EmulatorSession.FrameHeight);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusMessage = _localizationService.Format("Console6502_FileErrorFormat", Path.GetFileName(filePath));
            return false;
        }
    }

    // The machine has no sound hardware.
    public bool StartWavRecording(string filePath) => false;

    public string? StopWavRecording() => null;

    partial void OnSelectedProfileChanged(Console6502Profile value)
    {
        OnPropertyChanged(nameof(SelectedProfileId));
        if (_isSyncingProfile || value is null)
        {
            return;
        }

        _session.Reconfigure(value);
        AfterMachineReplaced();
        _ = _userSettingsService.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [MachineId] = value.Id,
            },
        });
    }

    partial void OnSelectedSpeedModeChanged(string value) => _isUnlimitedFlag = value == SpeedUnlimited;

    partial void OnPhosphorModeChanged(MonitorPhosphorMode value) => Redraw();

    partial void OnEnableFrameBlendingChanged(bool value) => Redraw();

    partial void OnShowDebuggerChanged(bool value) => RefreshDebugger();

    [RelayCommand]
    private void TogglePower() => _ = IsPoweredOn ? PowerOff() : PowerOn();

    [RelayCommand]
    private void ToggleRunPause() => _ = IsPoweredOn && IsRunning ? Stop() : Start();

    [RelayCommand]
    private void ResetMachine() => _ = Reset();

    [RelayCommand]
    private void SendCommandText()
    {
        _ = SendText(CommandInputText + "\r");
        CommandInputText = string.Empty;
    }

    [RelayCommand]
    private void LoadProgramFile()
    {
        if (!TryParseAddress(LoadAddressHex, out ushort load)
            || (!string.IsNullOrWhiteSpace(StartAddressHex) && !TryParseAddress(StartAddressHex, out _)))
        {
            StatusMessage = _localizationService.GetString("Console6502_BadAddress");
            return;
        }

        ushort? start = TryParseAddress(StartAddressHex, out ushort parsed) ? parsed : null;
        OpenFileDialog dialog = new() { Filter = _localizationService.GetString("Console6502_ProgramFilter") };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadProgram(dialog.FileName, load, start);
        }
    }

    [RelayCommand]
    private void QuickSave() => _ = ((IEmulatorStateController)this).QuickSave();

    [RelayCommand(CanExecute = nameof(HasQuickSave))]
    private void QuickLoad() => _ = ((IEmulatorStateController)this).QuickLoad();

    [RelayCommand]
    private void SaveStateFile()
    {
        SaveFileDialog dialog = new() { Filter = StateFilter, FileName = $"{MachineId}{StateFileExtension}" };
        if (dialog.ShowDialog() == true)
        {
            _ = SaveStateToFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void LoadStateFile()
    {
        OpenFileDialog dialog = new() { Filter = StateFilter };
        if (dialog.ShowDialog() == true)
        {
            _ = LoadStateFromFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void CaptureScreenshot()
    {
        SaveFileDialog dialog = new() { Filter = "PNG (*.png)|*.png", FileName = $"{MachineId}.png" };
        if (dialog.ShowDialog() == true)
        {
            _ = SaveScreenshotToFile(dialog.FileName);
        }
    }

    private string StateFilter => $"{Title} (*{StateFileExtension})|*{StateFileExtension}";

    internal static bool TryParseAddress(string text, out ushort address) =>
        ushort.TryParse(text.AsSpan().Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);

    private bool FailProgram(string message)
    {
        ProgramError = message;
        StatusMessage = message;
        return false;
    }

    private void AfterMachineReplaced()
    {
        _isSyncingProfile = true;
        SelectedProfile = _session.SelectedProfile;
        _isSyncingProfile = false;
        _frameBlender.Reset();
        UpdateTelemetry(0);
        Redraw();
        RefreshDebugger();
    }

    private void RefreshDebugger()
    {
        if (ShowDebugger)
        {
            Debugger.Refresh();
        }
    }

    private void Redraw()
    {
        _renderedVersion = -1;
        Present();
    }

    private void Present()
    {
        if (!IsPoweredOn || !_session.TryRender(ref _renderedVersion, _frame))
        {
            return;
        }

        uint[] output = new uint[_frame.Length];
        _frameBlender.Push(_frame, _renderedVersion);
        _frameBlender.Compose(EnableFrameBlending, output);
        PngFrameExporter.ApplyPhosphorFilter(output, PhosphorMode);

        if (_bitmap is null)
        {
            // 640x400 shown with a 4:3 aspect ratio, like the CRT it imitates.
            double dpiY = 96.0 * (Console6502EmulatorSession.FrameHeight * 4.0) / (Console6502EmulatorSession.FrameWidth * 3.0);
            _bitmap = new WriteableBitmap(Console6502EmulatorSession.FrameWidth, Console6502EmulatorSession.FrameHeight, 96.0, dpiY, PixelFormats.Bgra32, null);
            ScreenImage = _bitmap;
        }

        _bitmap.WritePixels(
            new Int32Rect(0, 0, Console6502EmulatorSession.FrameWidth, Console6502EmulatorSession.FrameHeight),
            output, Console6502EmulatorSession.FrameWidth * 4, 0);
    }

    private void OnPresentTick(object? sender, EventArgs e)
    {
        Present();
        if (++_refreshDivider % 30 != 0)
        {
            return;
        }

        if (_session.BreakpointHit)
        {
            IsRunning = false;
            ShowDebugger = true;
            StatusMessage = _localizationService.GetString("Emulator_BreakpointHitStatus");
        }

        UpdateTelemetry(_session.TotalCycles);
        RefreshDebugger();
    }

    private void UpdateTelemetry(long cycles) => TelemetryText = string.Create(
        CultureInfo.InvariantCulture, $"{SelectedProfile.ClockHz / 1_000_000} MHz • {cycles / 1_000_000.0:F1}M cyc");

    private void StartLoop()
    {
        if (_loopThread is not null)
        {
            return;
        }

        CancellationTokenSource cancellation = new();
        _loopCancellation = cancellation;
        CancellationToken token = cancellation.Token;
        _loopThread = new Thread(() => RunLoop(token)) { Name = "Console6502-EmulatorLoop", IsBackground = true };
        _loopThread.Start();
    }

    private void StopLoop()
    {
        _isRunningFlag = false;
        _loopCancellation?.Cancel();
        _ = _loopThread?.Join(millisecondsTimeout: 400);
        _loopCancellation?.Dispose();
        _loopCancellation = null;
        _loopThread = null;
    }

    private void RunLoop(CancellationToken token)
    {
        long period = Stopwatch.Frequency / Console6502EmulatorSession.FramesPerSecond;
        long next = Stopwatch.GetTimestamp();
        while (!token.IsCancellationRequested)
        {
            if (!_isRunningFlag)
            {
                _ = token.WaitHandle.WaitOne(16);
                next = Stopwatch.GetTimestamp();
                continue;
            }

            if (_session.StepFrame())
            {
                // The present timer sees BreakpointHit and updates the UI.
                _isRunningFlag = false;
                continue;
            }

            if (_isUnlimitedFlag)
            {
                next = Stopwatch.GetTimestamp();
                continue;
            }

            next += period;
            long remaining = next - Stopwatch.GetTimestamp();
            if (remaining > 0)
            {
                _ = token.WaitHandle.WaitOne(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency));
            }
            else if (remaining < -period * 4)
            {
                next = Stopwatch.GetTimestamp();
            }
        }
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _presentTimer?.Stop();
        StopLoop();
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
