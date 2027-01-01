using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Apple1;
using WpfApp4.Modules.Apple1.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Apple I screen: the shared raster machine screen plus the cassette recorder and listing paste.</summary>
public sealed partial class Apple1ViewModel : RasterMachineViewModel, IEmulatorExpansionController, IEmulatorConfigurationController, IEmulatorPortsController
{
    private const long MaxListingBytes = Apple1EmulatorSession.MaxPendingInput;
    private const string RamSettingKey = "apple1.ram";

    // The Krusader assembler keeps its source from $2000: with 4 or 8 KB it stops responding at the first edit.
    private const int KrusaderMinimumRamKb = 16;

    private readonly Apple1EmulatorSession _session;
    private readonly IClipboardService? _clipboard;
    private readonly IUserSettingsService _settings;
    private string? _tapePath;
    private MachineConfiguration? _configuration;
    private MachineConfiguration? _active;

    public ConfigurationCatalog Catalog => Apple1Configurations.Catalog;
    public IRomSetCatalog RomSets => new ProfileRomSetCatalog(Catalog, _session.MissingRoms);
    public MachineConfiguration Configuration => _configuration ??= Apple1Configurations.For(_session.SelectedProfile, _session.RamKb);
    public MachineConfiguration? ActiveConfiguration => IsPoweredOn ? _active ??= Apple1Configurations.For(_session.SelectedProfile, _session.RamKb) : null;
    public string? ConfigurationRefusal { get; private set; }

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("keyboard", "Keyboard (ASCII)", MachinePortKind.Keyboard, MachinePortGroup.TerminalAscii, "16-pin DIP Parallel ASCII Keyboard"),
        new("video", "Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "RCA Composite Video (40x24 Terminal)"),
        new("cassette", "Cassette (ACI)", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "Apple Cassette Interface (3.5mm IN/OUT)")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Slot", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "44-pin System Bus Edge Connector")
    ];

    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.BoardKey != "apple1") return false;
        _ = ActiveConfiguration;
        _configuration = configuration;
        OnPropertyChanged(nameof(Configuration));
        return true;
    }

    protected override bool PrepareConfiguration()
    {
        var configuration = Configuration;
        var previousProfile = _session.SelectedProfile;
        int previousRam = _session.RamKb;
        var profile = Catalog.Presets.FirstOrDefault(item => item.Parameter("romSet") == configuration.Parameter("romSet", "woz"));
        if (profile is null || configuration.NumberParameter(MachineConfiguration.RamParameter) is not { } ram || (configuration.NumberParameter(MachineConfiguration.ClockParameter) is { } clock && clock != Apple1Machine.ClockHz)
            || !new ConfigurationValidator(Catalog).ValidateForStart(configuration, RomSets).IsValid
            || !_session.Configure(profile.Id, (int)ram))
        {
            ConfigurationRefusal = Loc.Format("Configurator_Invalid", 1);
            OnPropertyChanged(nameof(ConfigurationRefusal));
            return false;
        }
        _active = configuration;
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
        if (previousProfile != _session.SelectedProfile || previousRam != _session.RamKb) PersistConfiguration();
        return true;
    }

    protected override void OnProfileSelected() => SyncConfiguration();

    protected override void AfterStateRestored()
    {
        SyncConfiguration();
        base.AfterStateRestored();
    }

    private void SyncConfiguration()
    {
        _configuration = _active = Apple1Configurations.For(_session.SelectedProfile, _session.RamKb);
        ConfigurationRefusal = null;
        OnPropertyChanged(nameof(Configuration));
        OnPropertyChanged(nameof(ActiveConfiguration));
        OnPropertyChanged(nameof(ConfigurationRefusal));
    }

    private void PersistConfiguration() => _ = _settings.UpdateAsync(settings => settings with
    {
        MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
        {
            ["apple1"] = _session.SelectedProfile.Id,
            [RamSettingKey] = _session.RamKb.ToString(CultureInfo.InvariantCulture),
        },
    });

    public Apple1ViewModel(
        Apple1EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IClipboardService? clipboard = null,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, userSettingsService, localizationService, "apple1", "Nav_Apple1", "0300", fullscreenService)
    {
        _session = session;
        _clipboard = clipboard;
        _settings = userSettingsService;
        if (userSettingsService.Current.MachineProfiles.TryGetValue(RamSettingKey, out string? saved)
            && int.TryParse(saved, NumberStyles.None, CultureInfo.InvariantCulture, out int ramKb))
        {
            _ = session.SetRamKb(ramKb);
        }

        OnMachineTick();
    }

    public override string StateFileExtension => ".a1state";

    public override string InputLabel => Loc.GetString("Apple1_InputLabel");

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial bool IsTapeMoving { get; set; }

    [ObservableProperty]
    public partial string PasteStatusText { get; set; } = string.Empty;

    /// <summary>Which optional ROMs are in use.</summary>
    [ObservableProperty]
    public partial string RomNotesText { get; set; } = string.Empty;

    public IReadOnlyList<int> AvailableRamSizes { get; } = Apple1Machine.RamSizesKb;

    /// <summary>RAM at $0000 in KiB; choosing another size power cycles the machine.</summary>
    public int SelectedRamKb
    {
        get => _session.RamKb;
        set => _ = SetRam(value);
    }

    // Memory beyond the 4 KiB on the original board; at most one size is fitted at a time.
    public IReadOnlyList<EmulatorExpansion> Expansions =>
    [
        .. Apple1Machine.RamSizesKb.Where(kb => kb != Apple1Machine.DefaultRamKb).Select(kb => new EmulatorExpansion(
            $"ram{kb}", Loc.Format("Apple1_RamExpansionFormat", kb), true, _session.RamKb == kb, null)),
    ];

    public bool SetExpansionAttached(string id, bool attached)
    {
        int ramKb = Apple1Machine.RamSizesKb.FirstOrDefault(
            kb => kb != Apple1Machine.DefaultRamKb && string.Equals($"ram{kb}", id, StringComparison.OrdinalIgnoreCase));
        if (ramKb == 0)
        {
            return false;
        }

        if (attached)
        {
            return SetRam(ramKb);
        }

        return _session.RamKb != ramKb || SetRam(Apple1Machine.DefaultRamKb);
    }

    public override EmulatorRuntimeStatus GetStatus()
    {
        Apple1TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedTapePath = tape.Name is null ? null : _tapePath,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public override bool PowerOff()
    {
        // Switching off ends a recording, so it reaches the file now rather than waiting in memory.
        _ = TapeControl("stop");
        return base.PowerOff();
    }

    /// <summary>An existing WAV is inserted write protected; a new file name makes a blank, writable tape.</summary>
    public override bool LoadTape(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        try
        {
            _session.InsertTape(filePath, writable: !File.Exists(filePath));
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple1_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool TapeControl(string action)
    {
        // The recorder has its own power supply, but the screen offers it only while the computer is on.
        if (!IsPoweredOn)
        {
            return false;
        }

        try
        {
            return _session.ControlTape(action);
        }
        catch (InvalidOperationException)
        {
            StatusMessage = Loc.GetString("Apple1_TapeProtected");
            return false;
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(_tapePath ?? string.Empty);
            return false;
        }
        finally
        {
            OnMachineTick();
        }
    }

    public bool LoadListingFile(string filePath)
    {
        try
        {
            if (new FileInfo(filePath).Length > MaxListingBytes)
            {
                StatusMessage = Loc.GetString("Apple1_ListingTooLong");
                return false;
            }

            return Paste(File.ReadAllText(filePath));
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            ReportFileError(filePath);
            return false;
        }
    }

    private bool SetRam(int ramKb)
    {
        if (ramKb == _session.RamKb)
        {
            return true;
        }

        if (!_session.SetRamKb(ramKb))
        {
            return false;
        }

        SyncConfiguration();

        _ = _settings.UpdateAsync(settings => settings with
        {
            MachineProfiles = new Dictionary<string, string>(settings.MachineProfiles, StringComparer.OrdinalIgnoreCase)
            {
                [RamSettingKey] = ramKb.ToString(CultureInfo.InvariantCulture),
            },
        });
        StatusMessage = string.Empty;
        AfterMachineReplaced();
        return true;
    }

    protected override string DescribeUnavailableProfile(string profileId) =>
        Loc.Format("Apple1_RomMissingFormat", string.Join(", ", _session.MissingRoms(profileId)));

    protected override void OnMachineTick()
    {
        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        // A save state or a profile change can bring another RAM size.
        OnPropertyChanged(nameof(SelectedRamKb));
        Apple1TapeStatus tape = _session.ReadTapeStatus();
        HasTape = tape.Name is not null;
        IsTapeMoving = tape.Mode is WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Rewinding;
        TapeStatusText = tape.Name is null ? Loc.GetString("Apple1_NoTape") : DescribeTape(tape);
        int pending = _session.PendingInputCount;
        PasteStatusText = pending == 0 ? string.Empty : Loc.Format("Apple1_PastePendingFormat", pending);
        bool needsRam = _session.SelectedProfile.Firmware == Apple1FirmwareKind.Krusader && _session.RamKb < KrusaderMinimumRamKb;
        string warning = Loc.GetString("Apple1_KrusaderNeedsRam");
        if (needsRam && StatusMessage.Length == 0)
        {
            StatusMessage = warning;
        }
        else if (!needsRam && StatusMessage == warning)
        {
            StatusMessage = string.Empty;
        }

        RomNotesText = string.Join(Environment.NewLine,
            [
                .. needsRam ? new[] { warning } : [],
                Loc.GetString(_session.HasCharacterRom ? "Apple1_FontRom" : "Apple1_FontFallback"),
                Loc.GetString(_session.HasCassetteProm ? "Apple1_PromPresent" : "Apple1_PromMissing"),
            ]);
    }

    protected override void Dispose(bool disposing)
    {
        // Closing the application must not lose a recording.
        if (disposing)
        {
            _ = TapeControlOnExit();
        }

        base.Dispose(disposing);
    }

    private bool TapeControlOnExit()
    {
        try
        {
            return _session.ControlTape("stop");
        }
        catch (Exception ex) when (IsFileFailure(ex))
        {
            return false;
        }
    }

    private static bool IsFileFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static string DescribeTape(Apple1TapeStatus tape) => string.Create(
        CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss}{(tape.IsWritable ? " • RW" : " • RO")}");

    private bool Paste(string text)
    {
        if (!SendText(text))
        {
            StatusMessage = Loc.GetString("Apple1_ListingTooLong");
            return false;
        }

        OnMachineTick();
        return true;
    }

    [RelayCommand]
    private void PasteListing()
    {
        if (_clipboard is not null && _clipboard.ContainsText() && _clipboard.GetText() is { Length: > 0 } text)
        {
            _ = Paste(text);
        }
    }

    [RelayCommand]
    private void OpenListing()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple1_ListingFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadListingFile(dialog.FileName);
        }
    }

    [RelayCommand]
    private void CancelPaste()
    {
        _session.CancelPaste();
        OnMachineTick();
    }

    [RelayCommand]
    private void ClearScreen()
    {
        if (SendText("\f"))
        {
            Present();
        }
    }

    [RelayCommand]
    private void InsertTape()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple1_TapeFilter") };
        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new() { Filter = Loc.GetString("Apple1_TapeFilter"), OverwritePrompt = false, FileName = "apple1-tape.wav" };
        if (!FileDialogs.Show(dialog))
        {
            return;
        }

        if (File.Exists(dialog.FileName))
        {
            StatusMessage = Loc.GetString("Apple1_TapeExists");
            return;
        }

        _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);
}
