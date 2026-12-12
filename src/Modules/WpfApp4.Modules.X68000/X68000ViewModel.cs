using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.X68000.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.X68000;

public sealed partial class X68000ViewModel : RasterMachineViewModel, IEmulatorSerialHost
{
    private readonly X68000EmulatorSession _session;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;

    public X68000ViewModel(X68000EmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null, IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "x68000", "Nav_X68000", "697284", fullscreenService)
    {
        _session = session;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
    }
    public override string StateFileExtension => ".x68kstate";
    public override string InputLabel => Loc.GetString("X68000_InputUnavailable");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => Loc.GetString(_session.HasIplRom ? "X68000_IplReady" : _session.InvalidIplRom ? "X68000_IplInvalid" : "X68000_IplMissing");
    public string CharacterRomStatus => Loc.GetString(_session.HasCgRom ? "X68000_CgRomReady" : _session.InvalidCgRom ? "X68000_CgRomInvalid" : "X68000_CgRomMissing");
    protected override bool CanStepFrame => _session.HasIplRom;
    protected override void OnDisposing() { Serial.Dispose(); base.OnDisposing(); }
}
