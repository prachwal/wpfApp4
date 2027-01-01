using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Services;

namespace WpfApp4.Emu.Cbm.Hosting;

/// <summary>The home computers (VIC-20, Plus/4): the shared Commodore screen plus a cartridge slot and control ports.</summary>
public abstract partial class CbmHomeViewModel :
    CbmViewModel,
    IEmulatorCartridgeController,
    IEmulatorJoystickController
{
    private const double StickThreshold = 0.5;

    private readonly CbmEmulatorSession _session;

    protected CbmHomeViewModel(
        CbmEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepad,
        string machineId,
        string textPrefix,
        IEnumerable<ISerialPeripheralFactory>? serialDevices,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, machineId, textPrefix, serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        if (gamepad is not null)
        {
            session.HostJoystickForPort = port => ReadGamepadPort(gamepad, port);
        }

        JoystickPorts = [.. Enumerable.Range(1, session.JoystickPortCount)];
    }

    [ObservableProperty]
    public partial string CartridgeStatusText { get; set; } = string.Empty;

    public string CartridgeHintText => Loc.GetString($"{TextPrefix}_CartridgeHint");

    public IReadOnlyList<int> JoystickPorts { get; }

    /// <summary>The control port the game pad is plugged into.</summary>
    public int GamepadPort
    {
        get => _session.HostJoystickPort;
        set
        {
            if (JoystickPorts.Contains(value))
            {
                _session.HostJoystickPort = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsCartridgeInserted => _session.CartridgeDescription is not null;

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire) =>
        _session.SetJoystick(port, ToButtons(up, down, left, right, fire));

    public bool InsertCartridge(string filePath) => InsertCartridgeFiles([filePath]);

    /// <summary>A cartridge dumped as separate files is inserted as one, on machines that support that.</summary>
    public bool InsertCartridgeFiles(IReadOnlyList<string> filePaths) =>
        IsPoweredOn && filePaths is { Count: > 0 } && filePaths.All(File.Exists)
        && RunMedia(filePaths[0], "Cbm_CartridgeInsertedFormat", () => LoadCartridge(filePaths));

    /// <summary>Reads the files and plugs the cartridge into the session.</summary>
    protected abstract void LoadCartridge(IReadOnlyList<string> filePaths);

    protected virtual bool AllowsMultipleCartridgeFiles => false;

    public bool EjectCartridge()
    {
        bool ejected = _session.EjectCartridge();
        OnMachineTick();
        Present();
        return ejected;
    }

    protected override void OnMachineTick()
    {
        base.OnMachineTick();

        // The base class can call this before the constructor above has finished.
        if (_session is null)
        {
            return;
        }

        OnPropertyChanged(nameof(CartridgeHintText));
        CartridgeStatusText = _session.CartridgeDescription ?? Loc.GetString("Emulator_NoCartridge");
    }

    private static JoystickButtons ToButtons(bool up, bool down, bool left, bool right, bool fire) =>
        (up ? JoystickButtons.Up : 0) | (down ? JoystickButtons.Down : 0) | (left ? JoystickButtons.Left : 0)
        | (right ? JoystickButtons.Right : 0) | (fire ? JoystickButtons.Fire : 0);

    private JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, int port)
    {
        UserSettings settings = Settings.Current;
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: _session.HostJoystickPort, machineKey: MachineId);
        GamepadState pad = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: _session.HostJoystickPort, machineKey: MachineId);
        if (!pad.IsConnected)
        {
            return JoystickButtons.None;
        }

        IReadOnlyDictionary<string, string>? joyMap = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");
        return ToButtons(
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Up", "DPadUp", pad) || pad.LeftThumbY >= StickThreshold,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Down", "DPadDown", pad) || pad.LeftThumbY <= -StickThreshold,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Left", "DPadLeft", pad) || pad.LeftThumbX <= -StickThreshold,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Right", "DPadRight", pad) || pad.LeftThumbX >= StickThreshold,
            GamepadBindingEvaluator.IsActionPressed(joyMap, "Fire", "A", pad));
    }

    [RelayCommand]
    private void InsertCartridgeFile()
    {
        if (AskForFile($"{TextPrefix}_CartridgeFilter", AllowsMultipleCartridgeFiles) is { } dialog)
        {
            _ = InsertCartridgeFiles(dialog.FileNames);
        }
    }

    [RelayCommand]
    private void EjectCartridgeFile() => _ = EjectCartridge();
}
