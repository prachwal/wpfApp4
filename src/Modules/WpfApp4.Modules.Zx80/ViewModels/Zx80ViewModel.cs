using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Modules.Zx80.Services;
using WpfApp4.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Zx80.ViewModels;

/// <summary>
/// ZX80 screen view model: transport, telemetry and the ROM status line; the shared
/// <see cref="WpfApp4.Views.RasterMachineView"/> renders the frame, the side panel shows machine
/// info and the cassette deck.
/// </summary>
public sealed partial class Zx80ViewModel : RasterMachineViewModel
{
    private readonly Zx80EmulatorSession _session;

    public Zx80ViewModel(Zx80EmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, Zx80Module.ModuleId, "Nav_Zx80", "0000")
    {
        _session = session;
        RefreshTapeState();
    }

    public override string StateFileExtension => ".zx80state";

    /// <summary>The side panel's hint about typing into the machine.</summary>
    public override string InputLabel => Loc.GetString("Zx80_InputLabel");

    public bool HasRom => _session.HasValidRoms;

    public string RomStatus => HasRom ? Loc.GetString("Zx80_RomReady") : Loc.GetString("Zx80_RomMissing");

    protected override bool CanStepFrame => _session.HasValidRoms;

    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("Zx80_RomMissing");

    // ---- Cassette deck ----

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial bool IsTapePlaying { get; set; }

    [ObservableProperty]
    public partial bool IsTapeRecording { get; set; }

    [ObservableProperty]
    public partial bool HasUnsavedTape { get; set; }

    [ObservableProperty]
    public partial string MountedTapeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TapeStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double TapeProgressPercent { get; set; }

    protected override void OnMachineTick() => RefreshTapeState();

    private void RefreshTapeState()
    {
        ZxCassetteState state = _session.GetTapeState();
        HasTape = state.HasTape;
        IsTapePlaying = state.IsPlaying;
        IsTapeRecording = state.IsRecording;
        HasUnsavedTape = state.HasUnsavedRecording;
        TapeProgressPercent = state.ProgressPercent;
        MountedTapeName = state.HasTape && !string.IsNullOrWhiteSpace(state.TapeName)
            ? state.TapeName
            : Loc.GetString("Zx80_NoTape");
        TapeStatus = !state.HasTape
            ? Loc.GetString("Zx80_TapeEmpty")
            : state.IsRecording
                ? Loc.GetString("Zx80_TapeRecording")
                : state.IsPlaying
                    ? Loc.GetString("Zx80_TapePlaying")
                    : Loc.GetString("Zx80_TapeStopped");
    }

    [RelayCommand]
    private void LoadTapeFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Zx80_TapeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zx80") ?? string.Empty,
            Filter = "ZX80 Tape Images (*.o;*.80;*.p)|*.o;*.80;*.p|All files (*.*)|*.*"
        };

        if (FileDialogs.Show(dialog))
        {
            _ = LoadTape(dialog.FileName);
        }
    }

    [RelayCommand]
    private void PlayTape() => _ = TapeControl("play");

    [RelayCommand]
    private void StopTape() => _ = TapeControl("stop");

    [RelayCommand]
    private void RecordTape() => _ = TapeControl("record");

    [RelayCommand]
    private void RewindTape() => _ = TapeControl("rewind");

    [RelayCommand]
    private void EjectTape() => _ = TapeControl("eject");

    public override bool LoadTape(string filePath)
    {
        bool ok = _session.LoadTape(filePath);
        if (!ok && _session.LastError is { } error)
        {
            StatusMessage = Loc.GetString(error.Key);
        }

        RefreshTapeState();
        return ok;
    }

    public override bool TapeControl(string action)
    {
        bool ok = action.ToUpperInvariant() switch
        {
            "PLAY" => _session.TapePlay(),
            "RECORD" => _session.TapeRecord(),
            "STOP" => _session.TapeStop(),
            "REWIND" => _session.TapeRewind(),
            "EJECT" => _session.TapeEject(),
            _ => false,
        };

        if (!ok && _session.LastError is { } error)
        {
            StatusMessage = Loc.GetString(error.Key);
        }

        RefreshTapeState();
        return ok;
    }

    public override EmulatorRuntimeStatus GetStatus() => new(
        MachineId,
        SelectedProfile?.DisplayName ?? MachineId,
        IsRunning,
        null,
        _session.MountedTapePath,
        TapeStatus,
        _session.ReadScreenText(),
        IsPoweredOn);
}
