using System.IO;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amiga;

public sealed record AmigaPortDisplayItem(string Label, string Detail, bool IsAvailable);

public sealed record AmigaChoiceItem<T>(T Value, string Label);

public sealed partial class AmigaViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorDiskDrives, IEmulatorSerialHost,
    IEmulatorJoystickController, IEmulatorPrinterController, IEmulatorPrinterNotifications, IPrinterExpansionHost, IEmulatorExpansionController,
    IEmulatorPortsController
{
    private readonly AmigaEmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly ILocalizationService _localization;
    private readonly INavigationService? _navigationService;
    private readonly IModuleCatalog? _moduleCatalog;
    private string? _attemptedDiskPath;
    private string? _portsProfileId;
    private string? _portsCultureName;
    private AmigaUiStatusSnapshot? _uiStatus;
    private string? _uiStatusCultureName;
    private AmigaUiStatusSnapshot UiStatus => _uiStatus ??= _session.GetUiStatusSnapshot();
    private IReadOnlyList<AmigaPortDisplayItem> _rearPanelPorts = [];
    private IReadOnlyList<AmigaPortDisplayItem> _expansionSlots = [];
    private readonly WinMmPcmPlayer _audioPlayer;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;
    public override PrintoutPreviewViewModel Printout { get; }
    public override PrinterPanelViewModel PrinterPanel { get; }
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public event EventHandler? PrinterChanged;
    public IReadOnlyList<int> JoystickPorts { get; } = [1, 2];
    public AmigaViewModel(AmigaEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null,
        ConfigurationStore? configurationStore = null, INavigationService? navigationService = null, IModuleCatalog? moduleCatalog = null,
        IPrintoutFullScreenService? printoutFullScreenService = null, IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, "amiga", "Nav_Amiga", "724AA1", fullscreenService, configurationStore)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        _navigationService = navigationService;
        _moduleCatalog = moduleCatalog;
        _audioPlayer = new WinMmPcmPlayer(session.ReadStereoSamples, session.SampleRate, "Amiga-Audio", 2);
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
        Printout = new PrintoutPreviewViewModel(this, localization, printoutFullScreenService);
        PrinterPanel = new PrinterPanelViewModel(this, localization,
            [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(profile => new PrinterPanelChoice(profile.Id, profile.Name))],
            SelectPrinter, "Amiga_Printer", "amiga", showSelector: false, titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnSessionPrinterChanged;
        settings.SettingsChanged += (_, current) => _audioPlayer.UpdateSettings(
            current.AudioDeviceId,
            current.AudioVolumePercent,
            current.AudioMuted,
            current.AudioOutputChannelMode,
            sampleRate: _session.SampleRate,
            bufferMs: current.AudioOutputBufferMs);
        _audioPlayer.UpdateSettings(
            settings.Current.AudioDeviceId,
            settings.Current.AudioVolumePercent,
            settings.Current.AudioMuted,
            settings.Current.AudioOutputChannelMode,
            sampleRate: _session.SampleRate,
            bufferMs: settings.Current.AudioOutputBufferMs);
        if (gamepadInputService is not null)
        {
            _session.HostGamepadForPort = port => ReadGamepadPort(gamepadInputService, _settings.Current, port);
        }

        NotifyPorts();
    }
    public override string StateFileExtension => ".amigastate";
    protected override ConfigurationCatalog BuildCatalog() => AmigaConfigurationCatalog.Catalog;
    protected override bool ApplyMachineConfiguration(MachineConfiguration configuration)
    {
        bool applied = _session.ApplyConfiguration(configuration);
        if (applied)
        {
            NotifyDisks();
            NotifyMemory();
            NotifyPorts();
            NotifySummary();
        }
        return applied;
    }
    public override bool SetConfiguration(MachineConfiguration configuration)
    {
        bool stored = base.SetConfiguration(configuration);
        if (stored && Activity == MachineActivity.Off)
        {
            _ = ApplyMachineConfiguration(configuration);
        }
        return stored;
    }
    private void SyncConfigurationFromSession()
    {
        MachineConfiguration current = Configuration;
        MachineConfiguration exported = _session.ExportConfiguration() with
        {
            Id = current.Id,
            Name = current.Name,
            BuiltIn = current.BuiltIn
        };
        _ = base.SetConfiguration(exported);
    }
    public bool CanOpenInConfigurator => _navigationService is not null && _moduleCatalog is not null;
    [RelayCommand(CanExecute = nameof(CanOpenInConfigurator))]
    private void OpenInConfigurator()
    {
        if (_navigationService is null || _moduleCatalog is null) return;
        IReadOnlyList<ModuleNavigationDescriptor>? homeNav = _moduleCatalog.GetModule("home")?.GetNavigationItems();
        Type? homeType = homeNav is { Count: > 0 } ? homeNav[0].ViewModelType : null;
        if (homeType is null) return;
        string machineKey = string.IsNullOrEmpty(CopySuffix)
            ? MachineId
            : $"{MachineId}-{CopySuffix.TrimStart(' ', '#')}";
        _ = _navigationService.NavigateToAsync(homeType, new HomeTabNavigationRequest("configurator", machineKey));
    }
    // Match the exact PAL frame period (312 lines = 50.08 Hz non-interlaced, 312.5 avg lines = 50.00 Hz interlaced) so Paula stays 1:1 with WinMM.
    protected override double FramePeriodSeconds => _session.IsInterlaced
        ? 312.5 * AmigaProfile.CpuCyclesPerLine * _session.CurrentProfile.ClockMultiplier / _session.ClockHz
        : (double)_session.CurrentProfile.ProfileFrameCycles / _session.ClockHz;
    // Amiga demos sync music tightly to 50 Hz PAL frames; avoid 15.6 ms WaitOne jitter that causes audio slowdowns/speedups.
    protected override bool UsesPreciseTiming => true;
    public override string InputLabel => Loc.GetString("Amiga_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    protected override void OnDisposing()
    {
        _session.HostGamepadForPort = null;
        _session.PrinterChanged -= OnSessionPrinterChanged;
        PrinterPanel.Dispose();
        base.OnDisposing();
        _audioPlayer.Dispose();
        Serial.Dispose();
    }
    private void OnSessionPrinterChanged(object? sender, EventArgs e)
    {
        PrinterChanged?.Invoke(this, EventArgs.Empty);
        Printout.Refresh();
        OnPropertyChanged(nameof(SelectedParallelPortOption));
        OnPropertyChanged(nameof(SelectedParallelDevice));
        OnPropertyChanged(nameof(IsPrinterSelected));
        OnPropertyChanged(nameof(PrinterOutput));
        OnPropertyChanged(nameof(PortsSectionBadge));
        OnPropertyChanged(nameof(Expansions));
    }
    public IReadOnlyList<EmulatorExpansion> Expansions =>
        [.. PrinterProfiles.For(PrinterTransport.Centronics)
            .Select(p => new EmulatorExpansion($"printer-{p.Id}", p.Name, IsAvailable: true, IsAttached: string.Equals(_session.PrinterProfileId, p.Id, StringComparison.OrdinalIgnoreCase), UnavailableReason: null))];
    public bool SetExpansionAttached(string id, bool attached)
    {
        if (!id.StartsWith("printer-", StringComparison.OrdinalIgnoreCase)) return false;
        string profileId = id["printer-".Length..];
        return SetPrinter(profileId, attached);
    }
    public bool SetPrinter(string profileId, bool attached)
    {
        bool ok = attached
            ? _session.SetPrinter(profileId)
            : !string.Equals(_session.PrinterProfileId, profileId, StringComparison.OrdinalIgnoreCase) || _session.SetPrinter(null);
        if (ok) SyncConfigurationFromSession();
        return ok;
    }
    public bool SelectPrinter(string? profileId)
    {
        bool ok = _session.SetPrinter(string.IsNullOrEmpty(profileId) ? null : profileId);
        if (ok) SyncConfigurationFromSession();
        return ok;
    }
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public byte[] RawPrintout() => _session.RawPrintout();
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("Amiga_RomReady") : Loc.GetString("Amiga_RomMissing");
    public bool IsRomMissing => !_session.HasRom;
    public string ProfileTitle => Loc.GetString(_session.CurrentProfile.DisplayNameKey);
    public string ProfileOriginBadge
    {
        get
        {
            ProfileOrigin? origin = ResolvedProfiles
                .FirstOrDefault(r => string.Equals(r.Configuration.Id, SelectedProfileId, StringComparison.OrdinalIgnoreCase))
                ?.Origin;
            return origin switch
            {
                ProfileOrigin.Custom => Loc.GetString("Amiga_Origin_Custom"),
                ProfileOrigin.ModifiedBuiltIn => Loc.GetString("Amiga_Origin_Modified"),
                ProfileOrigin.BuiltIn => Loc.GetString("Amiga_Origin_BuiltIn"),
                _ => string.Empty
            };
        }
    }
    public bool HasProfileOriginBadge => !string.IsNullOrEmpty(ProfileOriginBadge);
    public IReadOnlyList<string> HardwareChips
    {
        get
        {
            List<string> chips =
            [
                _session.CurrentProfile.CpuModel switch
                {
                    M68kCpuModel.Mc68030 => "68030",
                    M68kCpuModel.Mc68ec030 => "68EC030",
                    M68kCpuModel.Mc68ec020 => "68EC020",
                    _ => "68000"
                },
                _session.CurrentProfile.Chipset switch
                {
                    AmigaChipset.Aga => "AGA",
                    AmigaChipset.Ecs => "ECS",
                    _ => "OCS"
                },
                $"{FormatRam(_session.ChipRamKiB)} Chip"
            ];
            if (_session.SlowRamKiB > 0) chips.Add($"{FormatRam(_session.SlowRamKiB)} Slow");
            if (_session.FastRamKiB > 0) chips.Add($"{FormatRam(_session.FastRamKiB)} Fast");
            if (_session.PcmciaRamKiB > 0) chips.Add($"{FormatRam(_session.PcmciaRamKiB)} PCMCIA");
            chips.Add(Loc.GetString(_session.HasRom ? "Amiga_Chip_RomOk" : "Amiga_Chip_RomMissing"));
            return chips;
        }
    }
    public string DrivesSectionBadge
    {
        get
        {
            int connected = _session.ConnectedFloppyDrives;
            string floppies = connected > 1 ? $"DF0–DF{connected - 1}" : "DF0";
            return _session.HdfPath is not null ? $"{floppies} · HDF" : floppies;
        }
    }
    public string MemorySectionBadge
    {
        get
        {
            List<string> parts = [$"{FormatRam(_session.ChipRamKiB)} Chip"];
            if (_session.SlowRamKiB > 0) parts.Add($"{FormatRam(_session.SlowRamKiB)} Slow");
            if (_session.FastRamKiB > 0) parts.Add($"{FormatRam(_session.FastRamKiB)} Fast");
            if (_session.PcmciaRamKiB > 0) parts.Add($"{FormatRam(_session.PcmciaRamKiB)} PCMCIA");
            return string.Join(" · ", parts);
        }
    }
    public string PortsSectionBadge
    {
        get
        {
            string video = _session.VideoOutputMode switch
            {
                AmigaVideoOutputMode.Composite => Loc.GetString("Amiga_Video_CompositeShort"),
                AmigaVideoOutputMode.Rtg => Loc.GetString("Amiga_Video_RtgShort"),
                _ => Loc.GetString("Amiga_Video_RgbShort")
            };
            return _session.ParallelDevice switch
            {
                AmigaParallelDevice.FourPlayerAdapter => $"{video} · 4P",
                AmigaParallelDevice.Printer => $"{video} · {(_session.PrinterProfileId == "fx100" ? "FX-100" : "FX-80")}",
                _ => video
            };
        }
    }
    private static string FormatRam(int kib) => kib >= 1024 && kib % 1024 == 0
        ? $"{kib / 1024} MiB"
        : $"{kib} KiB";
    public bool IsSideFastRamVisible => _session.IsSideFastRamSupported;
    public bool IsPcmciaSupported => _session.IsPcmciaSupported;
    public IReadOnlyList<AmigaTrapdoorModule> TrapdoorOptions =>
        [.. Enum.GetValues<AmigaTrapdoorModule>().Where(m => _session.CurrentProfile.IsTrapdoorModuleAllowed(m))];
    public IReadOnlyList<AmigaChoiceItem<AmigaTrapdoorModule>> TrapdoorChoices =>
        [.. TrapdoorOptions.Select(m => new AmigaChoiceItem<AmigaTrapdoorModule>(m, Loc.GetString(TrapdoorLabelKey(m))))];
    public IReadOnlyList<AmigaZorroFastRamSize> FastRamOptions { get; } =
        [AmigaZorroFastRamSize.None, AmigaZorroFastRamSize.Fast2M, AmigaZorroFastRamSize.Fast4M, AmigaZorroFastRamSize.Fast8M];
    public IReadOnlyList<AmigaChoiceItem<AmigaZorroFastRamSize>> FastRamChoices =>
        [.. FastRamOptions.Select(f => new AmigaChoiceItem<AmigaZorroFastRamSize>(f, Loc.GetString(FastRamLabelKey(f))))];
    public IReadOnlyList<AmigaPcmciaCard> PcmciaOptions =>
        [.. Enum.GetValues<AmigaPcmciaCard>().Where(c => _session.CurrentProfile.IsPcmciaCardAllowed(c))];
    public IReadOnlyList<AmigaChoiceItem<AmigaPcmciaCard>> PcmciaChoices =>
        [.. PcmciaOptions.Select(c => new AmigaChoiceItem<AmigaPcmciaCard>(c, Loc.GetString(PcmciaLabelKey(c))))];
    public AmigaTrapdoorModule SelectedTrapdoorModule
    {
        get => _session.TrapdoorModule;
        set
        {
            if (_session.TrapdoorModule == value) return;
            if (_session.SetMemoryConfiguration(value, _session.SideFastRam, _session.PcmciaCard))
                NotifyMemory();
        }
    }
    public AmigaZorroFastRamSize SelectedFastRamSize
    {
        get => _session.SideFastRam;
        set
        {
            if (_session.SideFastRam == value) return;
            if (_session.SetMemoryConfiguration(_session.TrapdoorModule, value, _session.PcmciaCard))
                NotifyMemory();
        }
    }
    public AmigaPcmciaCard SelectedPcmciaCard
    {
        get => _session.PcmciaCard;
        set
        {
            if (_session.PcmciaCard == value) return;
            if (_session.SetMemoryConfiguration(_session.TrapdoorModule, _session.SideFastRam, value))
                NotifyMemory();
        }
    }
    public bool IsPcmciaDisabledByFastRam => _session.IsPcmciaDisabledByFastRam;
    public string PcmciaStatus => _session.IsPcmciaDisabledByFastRam
        ? Loc.GetString("Amiga_PcmciaDisabledByFastRam")
        : _session.PcmciaRamKiB > 0
            ? Loc.Format("Amiga_PcmciaSramReady", _session.PcmciaRamKiB)
            : Loc.GetString("Amiga_PcmciaEmpty");
    public string MemorySummary => _session.PcmciaRamKiB > 0
        ? Loc.Format("Amiga_MemorySummaryWithPcmcia", _session.ChipRamKiB, _session.SlowRamKiB, _session.FastRamKiB, _session.PcmciaRamKiB)
        : Loc.Format("Amiga_MemorySummary", _session.ChipRamKiB, _session.SlowRamKiB, _session.FastRamKiB);
    private void NotifyMemory()
    {
        OnPropertyChanged(nameof(IsSideFastRamVisible));
        OnPropertyChanged(nameof(IsPcmciaSupported));
        OnPropertyChanged(nameof(TrapdoorOptions));
        OnPropertyChanged(nameof(TrapdoorChoices));
        OnPropertyChanged(nameof(FastRamChoices));
        OnPropertyChanged(nameof(PcmciaOptions));
        OnPropertyChanged(nameof(PcmciaChoices));
        OnPropertyChanged(nameof(SelectedTrapdoorModule));
        OnPropertyChanged(nameof(SelectedFastRamSize));
        OnPropertyChanged(nameof(SelectedPcmciaCard));
        OnPropertyChanged(nameof(IsPcmciaDisabledByFastRam));
        OnPropertyChanged(nameof(PcmciaStatus));
        OnPropertyChanged(nameof(MemorySummary));
        OnPropertyChanged(nameof(MemorySectionBadge));
        OnPropertyChanged(nameof(HardwareChips));
    }
    private void NotifySummary()
    {
        OnPropertyChanged(nameof(ProfileTitle));
        OnPropertyChanged(nameof(ProfileOriginBadge));
        OnPropertyChanged(nameof(HasProfileOriginBadge));
        OnPropertyChanged(nameof(FirmwareStatus));
        OnPropertyChanged(nameof(IsRomMissing));
        OnPropertyChanged(nameof(HardwareChips));
        OnPropertyChanged(nameof(PortsSectionBadge));
    }
    private static readonly IReadOnlyList<string> ParallelPortOptionIds = ["none", "fourPlayer", "fx80", "fx100"];
    public IReadOnlyList<AmigaChoiceItem<string>> ParallelPortChoices =>
        [.. ParallelPortOptionIds.Select(id => new AmigaChoiceItem<string>(id, Loc.GetString(ParallelPortOptionLabelKey(id))))];
    public string SelectedParallelPortOption
    {
        get => _session.ParallelDevice switch
        {
            AmigaParallelDevice.FourPlayerAdapter => "fourPlayer",
            AmigaParallelDevice.Printer => string.Equals(_session.PrinterProfileId, "fx100", StringComparison.OrdinalIgnoreCase) ? "fx100" : "fx80",
            _ => "none"
        };
        set
        {
            if (string.Equals(SelectedParallelPortOption, value, StringComparison.OrdinalIgnoreCase)) return;
            switch (value)
            {
                case "fx80":
                    _session.SetPrinter("fx80");
                    break;
                case "fx100":
                    _session.SetPrinter("fx100");
                    break;
                case "fourPlayer":
                    _session.SetParallelDevice(AmigaParallelDevice.FourPlayerAdapter);
                    break;
                default:
                    _session.SetParallelDevice(AmigaParallelDevice.None);
                    break;
            }
            OnPropertyChanged(nameof(SelectedParallelPortOption));
            OnPropertyChanged(nameof(SelectedParallelDevice));
            OnPropertyChanged(nameof(IsPrinterSelected));
            OnPropertyChanged(nameof(PrinterOutput));
            OnPropertyChanged(nameof(PortsSectionBadge));
            OnPropertyChanged(nameof(Expansions));
            SyncConfigurationFromSession();
        }
    }
    public IReadOnlyList<AmigaParallelDevice> ParallelDeviceOptions { get; } = Enum.GetValues<AmigaParallelDevice>();
    public IReadOnlyList<AmigaChoiceItem<AmigaParallelDevice>> ParallelDeviceChoices =>
        [.. ParallelDeviceOptions.Select(d => new AmigaChoiceItem<AmigaParallelDevice>(d, Loc.GetString(ParallelDeviceLabelKey(d))))];
    public AmigaParallelDevice SelectedParallelDevice
    {
        get => _session.ParallelDevice;
        set
        {
            if (_session.ParallelDevice == value) return;
            _session.SetParallelDevice(value);
            OnPropertyChanged(nameof(SelectedParallelDevice));
            OnPropertyChanged(nameof(SelectedParallelPortOption));
            OnPropertyChanged(nameof(IsPrinterSelected));
            OnPropertyChanged(nameof(PrinterOutput));
            OnPropertyChanged(nameof(PortsSectionBadge));
            OnPropertyChanged(nameof(Expansions));
            SyncConfigurationFromSession();
        }
    }
    public bool IsPrinterSelected => _session.ParallelDevice == AmigaParallelDevice.Printer;
    public string PrinterOutput => _session.PrinterOutput;
    [RelayCommand] private void ClearPrinterOutput()
    {
        _session.ClearPrinterOutput();
        OnPropertyChanged(nameof(PrinterOutput));
    }
    public IReadOnlyList<AmigaVideoOutputMode> VideoOutputOptions { get; } = Enum.GetValues<AmigaVideoOutputMode>();
    public IReadOnlyList<AmigaChoiceItem<AmigaVideoOutputMode>> VideoOutputChoices =>
        [.. VideoOutputOptions.Select(v => new AmigaChoiceItem<AmigaVideoOutputMode>(v, Loc.GetString(VideoOutputLabelKey(v))))];
    public AmigaVideoOutputMode SelectedVideoOutputMode
    {
        get => _session.VideoOutputMode;
        set
        {
            if (_session.VideoOutputMode == value) return;
            _session.SetVideoOutputMode(value);
            OnPropertyChanged(nameof(SelectedVideoOutputMode));
            OnPropertyChanged(nameof(PortsSectionBadge));
            SyncConfigurationFromSession();
        }
    }
    public IReadOnlyList<AmigaPortDisplayItem> RearPanelPorts => _rearPanelPorts;
    public IReadOnlyList<AmigaPortDisplayItem> ExpansionSlots => _expansionSlots;
    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
        [.. _rearPanelPorts.Select((p, i) => new MachinePortDescriptor($"rear-{i}", p.Label, MachinePortKind.Serial, MachinePortGroup.SerialParallel, p.Detail, p.IsAvailable))];
    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
        [.. _expansionSlots.Select((s, i) => new MachinePortDescriptor($"slot-{i}", s.Label, MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, s.Detail, s.IsAvailable))];
    protected override bool CanStepFrame => _session.HasRom;
    public IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives => _session.DiskDrives;
    public IReadOnlyList<int> ExternalFloppyDriveOptions => [.. Enumerable.Range(0, _session.MaxExternalFloppyDrives + 1)];
    public int SelectedExternalFloppyDrives
    {
        get => _session.ExternalFloppyDriveCount;
        set
        {
            if (_session.ExternalFloppyDriveCount == value) return;
            _ = _session.SetExternalFloppyDriveCount(value);
            NotifyDisks();
        }
    }
    public bool CanAddExternalFloppy => _session.ExternalFloppyDriveCount < _session.MaxExternalFloppyDrives;
    public string AddExternalFloppyButtonText => CanAddExternalFloppy
        ? Loc.Format("Amiga_AddExternalDrive", _session.ConnectedFloppyDrives)
        : string.Empty;
    [RelayCommand(CanExecute = nameof(CanAddExternalFloppy))]
    private void AddExternalFloppy()
    {
        if (!CanAddExternalFloppy) return;
        _ = _session.SetExternalFloppyDriveCount(_session.ExternalFloppyDriveCount + 1);
        NotifyDisks();
    }
    public bool IsDf1Removable => _session.CurrentProfile.BuiltInFloppyDrives < 2;
    [RelayCommand]
    private void RemoveExternalFloppy(int? driveIndex = null)
    {
        if (driveIndex is { } idx && idx < _session.CurrentProfile.BuiltInFloppyDrives) return;
        int current = _session.ExternalFloppyDriveCount;
        if (current <= 0) return;
        int target = driveIndex is { } idx2 && idx2 >= _session.CurrentProfile.BuiltInFloppyDrives
            ? Math.Min(current - 1, idx2 - _session.CurrentProfile.BuiltInFloppyDrives)
            : current - 1;
        _ = _session.SetExternalFloppyDriveCount(Math.Clamp(target, 0, _session.MaxExternalFloppyDrives));
        NotifyDisks();
    }
    public bool IsDf1Visible => UiStatus.ConnectedFloppyDrives > 1;
    public bool IsDf2Visible => UiStatus.ConnectedFloppyDrives > 2;
    public bool IsDf3Visible => UiStatus.ConnectedFloppyDrives > 3;
    public bool IsDf0Inserted => UiStatus.Disks[0].Path is not null;
    public bool IsDf1Inserted => UiStatus.Disks[1].Path is not null;
    public bool IsDf2Inserted => UiStatus.Disks[2].Path is not null;
    public bool IsDf3Inserted => UiStatus.Disks[3].Path is not null;
    public bool IsDf0Unsaved => UiStatus.Disks[0].UnsavedChanges;
    public bool IsDf1Unsaved => UiStatus.Disks[1].UnsavedChanges;
    public bool IsDf2Unsaved => UiStatus.Disks[2].UnsavedChanges;
    public bool IsDf3Unsaved => UiStatus.Disks[3].UnsavedChanges;
    public DriveActivity Df0Activity => IsPoweredOn ? UiStatus.Disks[0].Activity : DriveActivity.Idle;
    public DriveActivity Df1Activity => IsPoweredOn ? UiStatus.Disks[1].Activity : DriveActivity.Idle;
    public DriveActivity Df2Activity => IsPoweredOn ? UiStatus.Disks[2].Activity : DriveActivity.Idle;
    public DriveActivity Df3Activity => IsPoweredOn ? UiStatus.Disks[3].Activity : DriveActivity.Idle;
    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, up, down, left, right, fire);

    private static AmigaJoystickInput ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 2, machineKey: AmigaModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 2, machineKey: AmigaModule.ModuleId);
        if (!state.IsConnected)
        {
            return default;
        }

        bool twoButton = string.Equals(assignment.TargetProfileId, "joystick-2btn", StringComparison.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, twoButton ? "joystick-2btn" : "joystick-1btn");

        bool up = GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5) || state.LeftThumbY >= 0.5;
        bool down = GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5) || state.LeftThumbY <= -0.5;
        bool left = GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5) || state.LeftThumbX <= -0.5;
        bool right = GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5) || state.LeftThumbX >= 0.5;
        bool fire = twoButton
            ? GamepadBindingEvaluator.IsActionPressed(mappings, "Fire1", "A", state, threshold: 0.5)
            : GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", state, threshold: 0.5);
        bool fire2 = twoButton && GamepadBindingEvaluator.IsActionPressed(mappings, "Fire2", "B", state, threshold: 0.5);

        return new AmigaJoystickInput(up, down, left, right, fire, fire2);
    }
    public string Df0Label => Loc.Format("Amiga_DriveLabel", 0, DriveName(0));
    public string Df1Label => Loc.Format("Amiga_DriveLabel", 1, DriveName(1));
    public string Df2Label => Loc.Format("Amiga_DriveLabel", 2, DriveName(2));
    public string Df3Label => Loc.Format("Amiga_DriveLabel", 3, DriveName(3));
    public string? MediaError => UiStatus.LastError == MediaInUseException.MessageKey && _attemptedDiskPath is { } path
        ? MediaInUseException.Describe(UiStatus.LastError, path, _localization)
        : UiStatus.LastError;
    public override EmulatorRuntimeStatus GetStatus() => base.GetStatus() with { MountedDiskPath = _session.MountedDiskPath };

    // Ticks cover running, state loads, profile and power changes, and the language change.
    protected override void OnMachineTick()
    {
        NotifyDisks();
        if (!IsRunning)
        {
            NotifyMemory();
            NotifyPorts();
            NotifySummary();
        }
    }

    protected override void OnProfileSelected()
    {
        base.OnProfileSelected();
        NotifyDisks();
        NotifyMemory();
        NotifyPorts();
        NotifySummary();
    }

    public override bool Stop()
    {
        bool stopped = base.Stop();
        NotifyDisks();
        return stopped;
    }

    // A quick load refused by a disk (in use elsewhere, wrong file) is reported on the status line, not thrown to the caller.
    protected override bool TryReportStateFailure(StateOperation operation, Exception exception, string filePath)
    {
        if (operation == StateOperation.QuickLoad && exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            StatusMessage = _localization.Format("Amiga_StateLoadFailed", exception.Message);
            NotifyDisks();
            return true;
        }

        return base.TryReportStateFailure(operation, exception, filePath);
    }

    public override bool InsertDisk(string filePath, int driveIndex = 0)
    {
        _attemptedDiskPath = filePath;
        bool result = _session.InsertDisk(filePath, driveIndex);
        NotifyDisks();
        return result;
    }
    public override bool EjectDisk(int driveIndex = 0)
    {
        _attemptedDiskPath = null;
        bool result = _session.EjectDisk(driveIndex);
        NotifyDisks();
        return result;
    }
    public bool SaveDisk(int driveIndex = 0)
    {
        bool result = _session.SaveDisk(driveIndex);
        NotifyDisks();
        return result;
    }

    public bool IsHdfSupported => UiStatus.IsHdfSupported;
    public bool IsHdfInserted => UiStatus.HdfPath is not null;
    public bool IsDefaultHdfAvailable => UiStatus.IsDefaultHdfAvailable;
    public bool ShowAttachDefaultHdfButton => IsDefaultHdfAvailable && !IsHdfInserted;
    public string HdfLabel => UiStatus.HdfPath is { } path ? Path.GetFileName(path) : Loc.GetString("Amiga_NoDisk");
    [RelayCommand] private void AttachDefaultHdf()
    {
        _ = _session.AttachDefaultHdf();
        NotifyDisks();
    }
    [RelayCommand] private void InsertHdf()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Amiga_HdfBrowseTitle"),
            Filter = _localization.GetString("Amiga_HdfFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) { _ = _session.AttachHdf(dialog.FileName); NotifyDisks(); }
    }
    [RelayCommand] private void EjectHdf() { _ = _session.EjectHdf(); NotifyDisks(); }
    [RelayCommand] private void InsertDf0() => BrowseAndInsert(0);
    [RelayCommand] private void InsertDf1() => BrowseAndInsert(1);
    [RelayCommand] private void InsertDf2() => BrowseAndInsert(2);
    [RelayCommand] private void InsertDf3() => BrowseAndInsert(3);
    [RelayCommand] private void EjectDf0() => EjectDisk(0);
    [RelayCommand] private void EjectDf1() => EjectDisk(1);
    [RelayCommand] private void EjectDf2() => EjectDisk(2);
    [RelayCommand] private void EjectDf3() => EjectDisk(3);
    [RelayCommand] private void SaveDf0() => SaveDisk(0);
    [RelayCommand] private void SaveDf1() => SaveDisk(1);
    [RelayCommand] private void SaveDf2() => SaveDisk(2);
    [RelayCommand] private void SaveDf3() => SaveDisk(3);

    private void BrowseAndInsert(int drive)
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.Format("Amiga_DiskBrowseTitle", drive),
            Filter = _localization.GetString("Amiga_DiskFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) InsertDisk(dialog.FileName, drive);
    }

    private string DriveName(int drive)
    {
        AmigaUiDiskSlot slot = UiStatus.Disks[drive];
        if (slot.Path is not { } path) return Loc.GetString("Amiga_NoDisk");
        return Path.GetFileName(path) + (slot.UnsavedChanges ? Loc.GetString("Amiga_Unsaved") : string.Empty);
    }

    private void NotifyPorts()
    {
        string profileId = _session.CurrentProfile.Id;
        string cultureName = _localization.CurrentCulture.Name;
        if (_portsProfileId == profileId && _portsCultureName == cultureName) return;
        _portsProfileId = profileId;
        _portsCultureName = cultureName;
        _rearPanelPorts =
        [
            .. _session.CurrentProfile.GetRearPanelPorts().Select(p =>
                new AmigaPortDisplayItem(
                    _localization.GetString(p.LabelKey),
                    p.DetailKey is { } d ? _localization.GetString(d) : string.Empty,
                    p.IsAvailable))
        ];
        _expansionSlots =
        [
            .. _session.CurrentProfile.GetExpansionSlots().Select(s =>
            {
                string label = _localization.GetString(s.LabelKey);
                if (s.Count > 1) label = $"{s.Count}× {label}";
                return new AmigaPortDisplayItem(
                    label,
                    s.DetailKey is { } d ? _localization.GetString(d) : string.Empty,
                    true);
            })
        ];
        OnPropertyChanged(nameof(RearPanelPorts));
        OnPropertyChanged(nameof(ExpansionSlots));
        OnPropertyChanged(nameof(ParallelDeviceChoices));
        OnPropertyChanged(nameof(VideoOutputChoices));
        OnPropertyChanged(nameof(TrapdoorChoices));
        OnPropertyChanged(nameof(FastRamChoices));
        OnPropertyChanged(nameof(PcmciaChoices));
        OnPropertyChanged(nameof(PortsSectionBadge));
    }

    private void NotifyDisks()
    {
        AmigaUiStatusSnapshot? prev = _uiStatus;
        AmigaUiStatusSnapshot next = _session.GetUiStatusSnapshot();
        string cultureName = _localization.CurrentCulture.Name;
        bool force = prev is null || _uiStatusCultureName != cultureName;
        _uiStatus = next;
        _uiStatusCultureName = cultureName;

        bool extChanged = force || prev!.ExternalFloppyDriveCount != next.ExternalFloppyDriveCount;
        bool connectedChanged = force || prev!.ConnectedFloppyDrives != next.ConnectedFloppyDrives;
        bool hdfChanged = force || prev!.IsHdfSupported != next.IsHdfSupported || prev.HdfPath != next.HdfPath || prev.IsDefaultHdfAvailable != next.IsDefaultHdfAvailable;
        bool anyDiskChanged = force;

        if (extChanged)
        {
            OnPropertyChanged(nameof(ExternalFloppyDriveOptions));
            OnPropertyChanged(nameof(SelectedExternalFloppyDrives));
            OnPropertyChanged(nameof(CanAddExternalFloppy));
            OnPropertyChanged(nameof(AddExternalFloppyButtonText));
            AddExternalFloppyCommand.NotifyCanExecuteChanged();
        }
        if (connectedChanged)
        {
            OnPropertyChanged(nameof(IsDf1Visible));
            OnPropertyChanged(nameof(IsDf2Visible));
            OnPropertyChanged(nameof(IsDf3Visible));
        }

        for (int i = 0; i < 4; i++)
        {
            AmigaUiDiskSlot? p = prev?.Disks[i];
            AmigaUiDiskSlot n = next.Disks[i];
            bool pathChanged = force || p!.Path != n.Path;
            bool unsavedChanged = force || p!.UnsavedChanges != n.UnsavedChanges;
            bool activityChanged = force || p!.Activity != n.Activity;
            if (pathChanged)
            {
                anyDiskChanged = true;
                OnPropertyChanged(i switch { 0 => nameof(IsDf0Inserted), 1 => nameof(IsDf1Inserted), 2 => nameof(IsDf2Inserted), _ => nameof(IsDf3Inserted) });
            }
            if (unsavedChanged)
                OnPropertyChanged(i switch { 0 => nameof(IsDf0Unsaved), 1 => nameof(IsDf1Unsaved), 2 => nameof(IsDf2Unsaved), _ => nameof(IsDf3Unsaved) });
            if (activityChanged)
                OnPropertyChanged(i switch { 0 => nameof(Df0Activity), 1 => nameof(Df1Activity), 2 => nameof(Df2Activity), _ => nameof(Df3Activity) });
            if (pathChanged || unsavedChanged)
                OnPropertyChanged(i switch { 0 => nameof(Df0Label), 1 => nameof(Df1Label), 2 => nameof(Df2Label), _ => nameof(Df3Label) });
        }

        if (hdfChanged)
        {
            OnPropertyChanged(nameof(IsHdfSupported));
            OnPropertyChanged(nameof(IsHdfInserted));
            OnPropertyChanged(nameof(IsDefaultHdfAvailable));
            OnPropertyChanged(nameof(ShowAttachDefaultHdfButton));
            OnPropertyChanged(nameof(HdfLabel));
        }
        if (connectedChanged || anyDiskChanged || hdfChanged)
            OnPropertyChanged(nameof(DrivesSectionBadge));
        if (force || prev!.LastError != next.LastError)
            OnPropertyChanged(nameof(MediaError));
    }

    private static string TrapdoorLabelKey(AmigaTrapdoorModule module) => module switch
    {
        AmigaTrapdoorModule.None => "Amiga_Trapdoor_None",
        AmigaTrapdoorModule.Slow512K => "Amiga_Trapdoor_Slow512K",
        AmigaTrapdoorModule.Slow512KWithRtc => "Amiga_Trapdoor_Slow512KRtc",
        AmigaTrapdoorModule.Slow1M => "Amiga_Trapdoor_Slow1M",
        AmigaTrapdoorModule.Chip1M => "Amiga_Trapdoor_Chip1M",
        AmigaTrapdoorModule.RtcOnly => "Amiga_Trapdoor_RtcOnly",
        AmigaTrapdoorModule.Fast4MWithRtc => "Amiga_Trapdoor_Fast4MRtc",
        AmigaTrapdoorModule.Fast8MWithRtc => "Amiga_Trapdoor_Fast8MRtc",
        _ => "Amiga_Trapdoor_None"
    };

    private static string FastRamLabelKey(AmigaZorroFastRamSize size) => size switch
    {
        AmigaZorroFastRamSize.Fast2M => "Amiga_FastRam_2M",
        AmigaZorroFastRamSize.Fast4M => "Amiga_FastRam_4M",
        AmigaZorroFastRamSize.Fast8M => "Amiga_FastRam_8M",
        _ => "Amiga_FastRam_None"
    };

    private static string PcmciaLabelKey(AmigaPcmciaCard card) => card switch
    {
        AmigaPcmciaCard.Sram1M => "Amiga_Pcmcia_1M",
        AmigaPcmciaCard.Sram2M => "Amiga_Pcmcia_2M",
        AmigaPcmciaCard.Sram4M => "Amiga_Pcmcia_4M",
        _ => "Amiga_Pcmcia_None"
    };

    private static string ParallelPortOptionLabelKey(string optionId) => optionId switch
    {
        "fourPlayer" => "Amiga_Parallel_FourPlayer",
        "fx80" => "Amiga_Parallel_Fx80",
        "fx100" => "Amiga_Parallel_Fx100",
        _ => "Amiga_Parallel_None"
    };

    private static string ParallelDeviceLabelKey(AmigaParallelDevice device) => device switch
    {
        AmigaParallelDevice.FourPlayerAdapter => "Amiga_Parallel_FourPlayer",
        AmigaParallelDevice.Printer => "Amiga_Parallel_Printer",
        _ => "Amiga_Parallel_None"
    };

    private static string VideoOutputLabelKey(AmigaVideoOutputMode mode) => mode switch
    {
        AmigaVideoOutputMode.Composite => "Amiga_Video_Composite",
        AmigaVideoOutputMode.Rtg => "Amiga_Video_Rtg",
        _ => "Amiga_Video_Rgb"
    };
}
