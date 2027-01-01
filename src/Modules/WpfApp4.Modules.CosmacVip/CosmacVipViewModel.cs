using System.Globalization;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CosmacVip.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.CosmacVip;

public sealed partial class CosmacVipViewModel : ProfileConfiguredRasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController, IConsoleKeyHandler, IEmulatorPortsController
{
    private readonly HashSet<Key> _heldKeys = [];
    private readonly CosmacVipEmulatorSession _session;
    private readonly IUserSettingsService _settings;
    private readonly ILocalizationService _localization;

    public CosmacVipViewModel(
        CosmacVipEmulatorSession session,
        IUserSettingsService settings,
        ILocalizationService localization,
        IWindowFullscreenService? fullscreenService = null,
        IGamepadInputService? gamepadInputService = null)
        : base(session, settings, localization, CosmacVipModule.ModuleId, "Nav_CosmacVip", "0200", fullscreenService)
    {
        _session = session;
        _settings = settings;
        _localization = localization;
        if (gamepadInputService is not null)
        {
            _session.HostGamepad = () => ReadGamepadPort(gamepadInputService, _settings.Current, 1);
        }
    }

    public override string StateFileExtension => ".vipstate";
    public override string InputLabel => Loc.GetString("CosmacVip_InputLabel");
    public bool IsCartridgeInserted => _session.IsCartridgeInserted;
    public string CartridgeName => _session.CartridgePath is { } path ? Path.GetFileName(path) : Loc.GetString("CosmacVip_NoCartridge");
    public string? MediaError => _session.LastError == MediaInUseException.MessageKey && _session.CartridgePath is { } path
        ? MediaInUseException.Describe(_session.LastError, path, _localization)
        : _session.LastError;
    public IReadOnlyList<int> JoystickPorts { get; } = [1];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.RearPanelPorts =>
    [
        new("keypad", "Hex Keypad", MachinePortKind.Keypad, MachinePortGroup.GameControllers, "16-key Hexadecimal Keypad (0-F)"),
        new("cassette", "Cassette", MachinePortKind.Tape, MachinePortGroup.ExpansionStorage, "Audio Cassette Tape Interface"),
        new("video-audio", "Video / Audio", MachinePortKind.Video, MachinePortGroup.CoreAv, "Composite Video (CDP1861) + Q Tone Audio")
    ];

    IReadOnlyList<MachinePortDescriptor> IEmulatorPortsController.ExpansionSlots =>
    [
        new("expansion", "Expansion Slot", MachinePortKind.ExpansionSlot, MachinePortGroup.ExpansionStorage, "44-pin Expansion Bus / VP-590")
    ];

    public bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        if (port != 1)
        {
            return false;
        }

        byte? key = (up, down, left, right, fire) switch
        {
            (true, _, _, _, _) => 0x02,
            (_, true, _, _, _) => 0x08,
            (_, _, true, _, _) => 0x04,
            (_, _, _, true, _) => 0x06,
            (_, _, _, _, true) => 0x05,
            _ => null
        };
        _session.SetKeypadKey(key);
        return true;
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
        {
            return false;
        }

        if (KeyToHexKey(key) is not { } hexKey)
        {
            return false;
        }

        _ = _heldKeys.Add(key);
        _session.SetKeypadKey(hexKey);
        return true;
    }

    public void HandleKeyUp(Key key)
    {
        if (!_heldKeys.Remove(key))
        {
            return;
        }

        byte? remaining = null;
        foreach (Key held in _heldKeys)
        {
            if (KeyToHexKey(held) is { } mapped)
            {
                remaining = mapped;
            }
        }

        _session.SetKeypadKey(remaining);
    }

    public void ReleaseKeys()
    {
        if (_heldKeys.Count == 0)
        {
            return;
        }

        _heldKeys.Clear();
        _session.SetKeypadKey(null);
    }

    public bool InsertCartridge(string filePath)
    {
        bool result = _session.InsertCartridge(filePath);
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        if (result)
        {
            AfterMachineReplaced();
        }

        return result;
    }

    public bool EjectCartridge()
    {
        bool result = _session.EjectCartridge();
        OnPropertyChanged(nameof(IsCartridgeInserted));
        OnPropertyChanged(nameof(CartridgeName));
        OnPropertyChanged(nameof(MediaError));
        if (result)
        {
            AfterMachineReplaced();
        }

        return result;
    }

    [RelayCommand]
    private void BrowseCartridge()
    {
        OpenFileDialog dialog = new()
        {
            Title = _localization.GetString("CosmacVip_CartridgeBrowseTitle"),
            Filter = _localization.GetString("CosmacVip_CartridgeFilter"),
            CheckFileExists = true
        };
        if (FileDialogs.Show(dialog))
        {
            _ = InsertCartridge(dialog.FileName);
        }
    }

    [RelayCommand]
    private void EjectCartridgeCommand() => _ = EjectCartridge();

    [RelayCommand]
    private void PressKey(string keyHex)
    {
        if (byte.TryParse(keyHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte key) && key <= 0x0F)
        {
            _session.SetKeypadKey(key);
        }
    }

    [RelayCommand]
    private void ReleaseKey() => _session.SetKeypadKey(null);

    private static byte? KeyToHexKey(Key key) => key switch
    {
        Key.D0 or Key.NumPad0 => 0x00,
        Key.D1 or Key.NumPad1 => 0x01,
        Key.D2 or Key.NumPad2 or Key.Up => 0x02,
        Key.D3 or Key.NumPad3 => 0x03,
        Key.D4 or Key.NumPad4 or Key.Left => 0x04,
        Key.D5 or Key.NumPad5 or Key.Space => 0x05,
        Key.D6 or Key.NumPad6 or Key.Right => 0x06,
        Key.D7 or Key.NumPad7 => 0x07,
        Key.D8 or Key.NumPad8 or Key.Down => 0x08,
        Key.D9 or Key.NumPad9 => 0x09,
        Key.A => 0x0A,
        Key.B => 0x0B,
        Key.C => 0x0C,
        Key.D => 0x0D,
        Key.E => 0x0E,
        Key.F => 0x0F,
        _ => null
    };

    private static JoystickButtons ReadGamepadPort(IGamepadInputService gamepad, UserSettings settings, int port)
    {
        GamepadPortAssignment assignment = GamepadBindingEvaluator.ResolveAssignment(
            settings, port, fallbackPort: 1, machineKey: CosmacVipModule.ModuleId);
        GamepadState state = GamepadBindingEvaluator.GetStateForPort(
            gamepad, settings, port, fallbackPort: 1, machineKey: CosmacVipModule.ModuleId);
        if (!state.IsConnected)
        {
            return JoystickButtons.None;
        }

        IReadOnlyDictionary<string, string>? mappings = GamepadBindingEvaluator.ResolveMappings(
            settings, assignment, "joystick-1btn");

        JoystickButtons buttons = JoystickButtons.None;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Up", "DPadUp", state, threshold: 0.5) || state.LeftThumbY >= 0.5) buttons |= JoystickButtons.Up;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Down", "DPadDown", state, threshold: 0.5) || state.LeftThumbY <= -0.5) buttons |= JoystickButtons.Down;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Left", "DPadLeft", state, threshold: 0.5) || state.LeftThumbX <= -0.5) buttons |= JoystickButtons.Left;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Right", "DPadRight", state, threshold: 0.5) || state.LeftThumbX >= 0.5) buttons |= JoystickButtons.Right;
        if (GamepadBindingEvaluator.IsActionPressed(mappings, "Fire", "A", state, threshold: 0.5)) buttons |= JoystickButtons.Fire;
        return buttons;
    }

    protected override void OnDisposing()
    {
        _session.HostGamepad = null;
        base.OnDisposing();
    }
}
