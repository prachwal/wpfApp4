using System.Globalization;
using System.IO;
using Microsoft.Win32;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Modules.Apple2;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.ViewModels;

public sealed partial class Apple2ViewModel : RasterMachineViewModel, IEmulatorCopyExpansions, IEmulatorJoystickController
{
    private readonly Apple2EmulatorSession _session;
    private readonly ExpansionSet<Apple2ViewModel> _expansions;
    private readonly IUserSettingsService _settings;
    private readonly IGamepadInputService? _gamepad;
    private JoystickButtons _remoteJoystick;
    private string? _tapePath;

    public Apple2ViewModel(Apple2EmulatorSession session, IUserSettingsService settings,
        ILocalizationService localization, IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepad = null)
        : base(session, settings, localization, "apple2", "Nav_Apple2", "E000", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _gamepad = gamepad;
        _expansions = new ExpansionSet<Apple2ViewModel>(this, Apple2Expansions.All, localization,
            () => OnPropertyChanged(nameof(Expansions)), session.Reset);
    }

    internal Apple2EmulatorSession Session => _session;
    protected override IMachineDebugSession? DebugSession => _session;
    public override string StateFileExtension => ".apple2state";
    public override string InputLabel => Loc.GetString("Apple2_InputLabel");

    [ObservableProperty]
    public partial string TapeStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTape { get; set; }

    [ObservableProperty]
    public partial bool IsTapeMoving { get; set; }
    public IReadOnlyList<EmulatorExpansion> Expansions => _expansions.Expansions;
    public IReadOnlyList<string> CopyExpansionIds => _expansions.CopyExpansionIds;
    public bool HasLanguageCard
    {
        get => _session.HasLanguageCard;
        set
        {
            if (SetExpansionAttached(Apple2Expansions.LanguageCardId, value)) OnPropertyChanged();
        }
    }

    public bool SetExpansionAttached(string id, bool attached)
    {
        bool changed = _expansions.SetAttached(id, attached);
        if (changed) OnPropertyChanged(nameof(HasLanguageCard));
        OnMachineTick();
        return changed;
    }

    public override EmulatorRuntimeStatus GetStatus()
    {
        Apple2TapeStatus tape = _session.ReadTapeStatus();
        return base.GetStatus() with
        {
            MountedTapePath = tape.Path,
            TapeState = tape.Name is null ? null : DescribeTape(tape),
        };
    }

    public override bool LoadTape(string filePath)
    {
        try
        {
            _session.InsertTape(filePath);
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple2_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    private bool CreateTape(string filePath)
    {
        try
        {
            _session.InsertTape(filePath, writable: true);
            _tapePath = filePath;
            StatusMessage = Loc.Format("Apple2_TapeInsertedFormat", Path.GetFileName(filePath));
            OnMachineTick();
            return true;
        }
        catch (MediaInUseException)
        {
            StatusMessage = Loc.Format("Media_ErrorInUse", Path.GetFileName(filePath));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportFileError(filePath);
            return false;
        }
    }

    public override bool TapeControl(string action)
    {
        try
        {
            bool success = _session.ControlTape(action);
            OnMachineTick();
            return success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ReportFileError(_tapePath ?? string.Empty);
            return false;
        }
    }

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port != 1) return false;
        _remoteJoystick = (up ? JoystickButtons.Up : JoystickButtons.None)
            | (down ? JoystickButtons.Down : JoystickButtons.None)
            | (left ? JoystickButtons.Left : JoystickButtons.None)
            | (right ? JoystickButtons.Right : JoystickButtons.None)
            | (fire ? JoystickButtons.Fire : JoystickButtons.None);
        OnMachineTick();
        return true;
    }

    public IReadOnlyList<int> JoystickPorts { get; } = [1];

    protected override void OnMachineTick()
    {
        Apple2TapeStatus tape = _session.ReadTapeStatus();
        HasTape = tape.Name is not null;
        IsTapeMoving = tape.Mode is WpfApp4.Emu.Devices.Cassette.CassetteMode.Playing
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Rewinding
            or WpfApp4.Emu.Devices.Cassette.CassetteMode.Recording;
        TapeStatusText = tape.Name is null ? Loc.GetString("Apple2_NoTape") : DescribeTape(tape);

        UserSettings settings = _settings.Current;
        GamepadState state = _gamepad?.GetState(settings.ControllerSlotIndex,
            Math.Clamp(settings.ControllerDeadzonePercent, 0, 50) / 100.0) ?? default;
        if (!state.IsConnected)
        {
            _session.SetPaddle(0, Has(_remoteJoystick, JoystickButtons.Left) ? (byte)0 : Has(_remoteJoystick, JoystickButtons.Right) ? (byte)255 : (byte)128);
            _session.SetPaddle(1, Has(_remoteJoystick, JoystickButtons.Up) ? (byte)0 : Has(_remoteJoystick, JoystickButtons.Down) ? (byte)255 : (byte)128);
            _session.SetGameButton(0, Has(_remoteJoystick, JoystickButtons.Fire));
            return;
        }
        Dictionary<string, string>? map = settings.ControllerTargetMappings.GetValueOrDefault("paddle");
        int x = ToPaddle(ReadAxis(map?.GetValueOrDefault("PaddleAxis") ?? "LStickX", state));
        int y = ToPaddle(-ReadAxis(map?.GetValueOrDefault("PaddleAxisY") ?? "LStickY", state));
        if (Has(_remoteJoystick, JoystickButtons.Left)) x = 0;
        else if (Has(_remoteJoystick, JoystickButtons.Right)) x = 255;
        if (Has(_remoteJoystick, JoystickButtons.Up)) y = 0;
        else if (Has(_remoteJoystick, JoystickButtons.Down)) y = 255;
        if (IsPressed(map?.GetValueOrDefault("PaddleLeft") ?? "LT", state)) x = Math.Max(0, x - 16);
        if (IsPressed(map?.GetValueOrDefault("PaddleRight") ?? "RT", state)) x = Math.Min(255, x + 16);
        _session.SetPaddle(0, (byte)x);
        _session.SetPaddle(1, (byte)y);
        string fire = map?.GetValueOrDefault("Fire") ?? "A";
        _session.SetGameButton(0, IsPressed(fire, state) || Has(_remoteJoystick, JoystickButtons.Fire));
    }

    private static byte ToPaddle(double value) => (byte)Math.Clamp((int)Math.Round((Math.Clamp(value, -1, 1) + 1) * 127.5), 0, 255);
    private static double ReadAxis(string axis, GamepadState state) => axis switch
    {
        "LStickY" => state.LeftThumbY, "RStickX" => state.RightThumbX, "RStickY" => state.RightThumbY,
        _ => state.LeftThumbX
    };
    private static bool IsPressed(string binding, GamepadState state) => binding switch
    {
        "A" => (state.Buttons & GamepadButtons.A) != 0,
        "B" => (state.Buttons & GamepadButtons.B) != 0,
        "X" => (state.Buttons & GamepadButtons.X) != 0,
        "Y" => (state.Buttons & GamepadButtons.Y) != 0,
        "LB" => (state.Buttons & GamepadButtons.LeftShoulder) != 0,
        "RB" => (state.Buttons & GamepadButtons.RightShoulder) != 0,
        "LT" => state.LeftTrigger >= 0.5,
        "RT" => state.RightTrigger >= 0.5,
        "Start" => (state.Buttons & GamepadButtons.Start) != 0,
        "Back" => (state.Buttons & GamepadButtons.Back) != 0,
        "L3" => (state.Buttons & GamepadButtons.LeftThumb) != 0,
        "R3" => (state.Buttons & GamepadButtons.RightThumb) != 0,
        "DPadUp" => (state.Buttons & GamepadButtons.DPadUp) != 0,
        "DPadDown" => (state.Buttons & GamepadButtons.DPadDown) != 0,
        "DPadLeft" => (state.Buttons & GamepadButtons.DPadLeft) != 0,
        "DPadRight" => (state.Buttons & GamepadButtons.DPadRight) != 0,
        _ => (state.Buttons & GamepadButtons.A) != 0
    };

    private static bool Has(JoystickButtons state, JoystickButtons button) => (state & button) != 0;

    [RelayCommand]
    private void InsertTape()
    {
        OpenFileDialog dialog = new() { Filter = Loc.GetString("Apple2_TapeFilter") };
        if (FileDialogs.Show(dialog)) _ = LoadTape(dialog.FileName);
    }

    [RelayCommand]
    private void NewTape()
    {
        SaveFileDialog dialog = new()
        {
            Filter = Loc.GetString("Apple2_TapeSaveFilter"),
            DefaultExt = ".wav",
            AddExtension = true,
        };
        if (FileDialogs.Show(dialog)) _ = CreateTape(dialog.FileName);
    }

    [RelayCommand]
    private void Tape(string action) => _ = TapeControl(action);

    private static string DescribeTape(Apple2TapeStatus tape) => string.Create(CultureInfo.InvariantCulture,
        $"{tape.Name} • {tape.Mode} • {tape.Position:mm\\:ss} / {tape.Length:mm\\:ss} • {(tape.Writable ? "RW" : "RO")}");
}
