using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Modules.Atom.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Modules.Atom.ViewModels;

public sealed partial class AtomViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorPrinterController, IEmulatorPrinterNotifications, IEmulatorDiskDrives, IEmulatorTapeWriter, IEmulatorPortsController
{
    private readonly AtomEmulatorSession _session;
    private readonly ILocalizationService _localization;
    private readonly IUserSettingsService _settings;
    private readonly WinMmPcmPlayer _audioPlayer;

    public AtomViewModel(
        AtomEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, AtomModule.ModuleId, "Nav_Atom", "1000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        PrinterPanel = new(this, localization, [.. PrinterProfiles.For(PrinterTransport.Centronics).Select(p => new PrinterPanelChoice(p.Id, p.Name))],
            id => _session.SetPrinter(string.IsNullOrEmpty(id) ? null : id), "AtomPrinter", "Atom", titleKey: "Emulator_PrinterCentronicsTitle");
        _session.PrinterChanged += OnPrinterChanged;

        _audioPlayer = new WinMmPcmPlayer(session.ReadAudioSamples, session.AudioSampleRate, "Atom-Audio");
        _settings.SettingsChanged += OnSettingsChanged;
        UpdateAudioSettings(_settings.Current);
    }

    public override string StateFileExtension => ".atomstate";

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "7-pin DIN Kansas City Standard Tape"),
        new("floppy", "Floppy (8271)", MachinePortKind.Floppy, MachinePortGroup.ExpansionStorage, "Intel 8271 Floppy Disk Controller"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "UHF RF / Composite Video + Internal Speaker")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Bus", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "Eurocard 64-pin Bus / PL6 & PL7")
    ];
    public override PrinterPanelViewModel PrinterPanel { get; }
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus => _session.PrinterStatus;
    public byte[] RawPrintout() => _session.RawPrintout();
    public void ClearPrintout() => _session.ClearPrintout();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _session.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => _session.SavePrintout(filePath);
    private void OnPrinterChanged(object? sender, EventArgs e) => PrinterChanged?.Invoke(this, e);
    public override string InputLabel => Loc.GetString("Atom_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug6502");

    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("Atom_NoCartridge");
    public bool IsTapeLoaded => _session.TapePath is not null;
    public string TapeName => _session.TapePath is { } path ? Path.GetFileName(path) : Loc.GetString("Atom_NoTape");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;

    protected override IWavRecordingSession? WavSession => _session;
    protected override void StartAudio() => _audioPlayer.Start();
    protected override void StopAudio() => _audioPlayer.Stop();
    protected override void SetAudioPaused(bool paused) => _audioPlayer.SetPaused(paused);

    public override bool LoadTape(string filePath)
    {
        bool result = _session.LoadTape(filePath);
        NotifyTape();
        return result;
    }

    public override bool TapeControl(string action)
    {
        bool result = _session.TapeControl(action);
        NotifyTape();
        return result;
    }

    public bool SaveTape(string filePath) => _session.SaveTape(filePath);

    private void NotifyTape()
    {
        OnPropertyChanged(nameof(IsTapeLoaded));
        OnPropertyChanged(nameof(TapeName));
        OnPropertyChanged(nameof(MediaError));
    }

    [RelayCommand]
    private void BrowseTape()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Atom_TapeBrowseTitle"),
            Filter = Loc.GetString("Atom_TapeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void ControlTape(string action) => _ = TapeControl(action);

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("Atom_CartridgeBrowseTitle"),
            Filter = _localization.GetString("Atom_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => _ = EjectCartridge();

    public bool HandleKeyDown(Key key, ModifierKeys modifiers) => PcKeyWpfMapper.ForwardKeyDown(_session, key, modifiers);

    public void HandleKeyUp(Key key) => PcKeyWpfMapper.ForwardKeyUp(_session, key);

    public void ReleaseKeys() => _session.ReleaseAllKeys();

    private void OnSettingsChanged(object? sender, UserSettings settings) => UpdateAudioSettings(settings);

    private void UpdateAudioSettings(UserSettings settings) =>
        _audioPlayer.UpdateSettings(settings.AudioDeviceId, settings.AudioVolumePercent, settings.AudioMuted);

    protected override void OnDisposing()
    {
        _session.PrinterChanged -= OnPrinterChanged;
        PrinterPanel.Dispose();
        _ = _session.StopWavRecording();
        _audioPlayer.Dispose();
        _settings.SettingsChanged -= OnSettingsChanged;
        base.OnDisposing();
    }
}
