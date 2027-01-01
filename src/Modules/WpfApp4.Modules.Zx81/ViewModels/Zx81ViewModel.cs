using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Emu.Machines.Zx81;
using WpfApp4.Modules.Zx81.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.OnScreen;

namespace WpfApp4.Modules.Zx81.ViewModels;

/// <summary>
/// ZX81 screen view model: transport, telemetry and the ROM status line; the shared
/// <see cref="WpfApp4.Views.RasterMachineView"/> renders the frame, the side panel shows machine
/// info and the cassette deck.
/// </summary>
public sealed partial class Zx81ViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorOnScreenKeyboard, IZxOnScreenKeySink, IEmulatorPortsController
{
    private readonly Zx81EmulatorSession _session;

    public Zx81ViewModel(Zx81EmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, Zx81Module.ModuleId, "Nav_Zx81", "0000")
    {
        _session = session;
        OnScreenKeyboard = new ZxOnScreenKeyboardViewModel(
            Zx81KeyboardMap.ToKeycaps().Select(keycap => new ZxOnScreenKeyDefinition(
                keycap.Row,
                keycap.Column,
                KeyId(keycap.Row, keycap.Column, keycap.Legend),
                keycap.Legend,
                keycap.Keyword,
                keycap.Shifted,
                IsLatch: keycap.Row == 0 && keycap.Column == 0)),
            this,
            definition => KeycapLabel(definition.Row, definition.Column, definition.Label),
            () => Loc.GetString("Zx81_Osk_Header"));
        RefreshTapeState();
    }

    /// <summary>The on-screen keyboard panel; the side-panel view binds to it.</summary>
    public ZxOnScreenKeyboardViewModel OnScreenKeyboard { get; }

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("cassette", "Cassette (EAR / MIC)", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "2x 3.5mm EAR/MIC Tape Interface"),
        new("video", "Video", MachinePortKind.Video, MachinePortGroup.CoreAv, "RF UHF TV Output")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion / Printer Port", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "Rear Z80 Edge Connector (16K RAM / ZX Printer)")
    ];

    bool IEmulatorOnScreenKeyboard.IsOnScreenKeyboardVisible
    {
        get => OnScreenKeyboard.IsVisible;
        set => OnScreenKeyboard.IsVisible = value;
    }

    IReadOnlyList<string> IEmulatorOnScreenKeyboard.OnScreenKeyIds => OnScreenKeyboard.KeyIds;

    bool IEmulatorOnScreenKeyboard.PressOnScreenKey(string keyId) => OnScreenKeyboard.Press(keyId);

    // A press on the panel is a press on the matrix: the ROM's own scan sees it, K/L modes included.
    void IZxOnScreenKeySink.Tap(byte row, byte column) => _session.PressKey(row, column);

    void IZxOnScreenKeySink.SetKey(byte row, byte column, bool pressed) => _session.HoldKey(row, column, pressed);

    /// <summary>The key id MCP presses: the glyph for a letter/digit key, a word for the three keys
    /// whose faceplate legend is translated.</summary>
    private static string KeyId(byte row, byte column, string legend) => (row, column) switch
    {
        (0, 0) => "SHIFT",
        (6, 0) => "ENTER",
        (7, 0) => "SPACE",
        _ => legend,
    };

    /// <summary>The legend printed on the keycap: SHIFT, ENTER and SPACE are words and follow the
    /// language; everything else is the glyph the faceplate shows.</summary>
    private string KeycapLabel(byte row, byte column, string legend) => (row, column) switch
    {
        (0, 0) => Loc.GetString("Osk_Key_Shift"),
        (6, 0) => Loc.GetString("Osk_Key_Enter"),
        (7, 0) => Loc.GetString("Osk_Key_Space"),
        _ => legend,
    };

    public override string StateFileExtension => ".zx81state";

    /// <summary>The side panel's hint about typing into the machine.</summary>
    public override string InputLabel => Loc.GetString("Zx81_InputLabel");

    public bool HasRom => _session.HasValidRoms;

    public string RomStatus => HasRom ? Loc.GetString("Zx81_RomReady") : Loc.GetString("Zx81_RomMissing");

    protected override bool CanStepFrame => _session.HasValidRoms;

    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("Zx81_RomMissing");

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

    protected override void OnMachineTick()
    {
        RefreshTapeState();
        OnScreenKeyboard.RefreshLabels();
    }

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
            : Loc.GetString("Zx81_NoTape");
        TapeStatus = !state.HasTape
            ? Loc.GetString("Zx81_TapeEmpty")
            : state.IsRecording
                ? Loc.GetString("Zx81_TapeRecording")
                : state.IsPlaying
                    ? Loc.GetString("Zx81_TapePlaying")
                    : Loc.GetString("Zx81_TapeStopped");
    }

    [RelayCommand]
    private void LoadTapeFile()
    {
        OpenFileDialog dialog = new()
        {
            Title = Loc.GetString("Zx81_TapeBrowseTitle"),
            InitialDirectory = SampleDirectoryLocator.Resolve("zx81") ?? string.Empty,
            Filter = "ZX81 Tape Images (*.p;*.p81)|*.p;*.p81|All files (*.*)|*.*"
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
