using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.AppleLisa;

public sealed partial class AppleLisaViewModel : RasterMachineViewModel, IEmulatorSerialHost
{
    private readonly AppleLisaEmulatorSession _session;
    public SerialPortViewModel Serial { get; }
    IEmulatorSerialController IEmulatorSerialHost.SerialController => Serial;
    public AppleLisaViewModel(AppleLisaEmulatorSession session, IUserSettingsService settings, ILocalizationService localization,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "applelisa", "Nav_AppleLisa", "FFFFFF", fullscreenService)
    {
        _session = session;
        SerialLink serialLink = new(serialDevices ?? []);
        session.SerialSocket.Link = serialLink;
        Serial = new SerialPortViewModel(serialLink, localization, () => true);
    }
    public override string StateFileExtension => ".lisastate";
    public override string InputLabel => Loc.GetString("AppleLisa_InputLabel");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("AppleLisa_RomReady") : Loc.GetString("AppleLisa_RomMissing");
    protected override bool CanStepFrame => _session.HasRom;
    protected override void OnDisposing() { Serial.Dispose(); base.OnDisposing(); }
}
