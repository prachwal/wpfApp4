using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Modules.Plus4.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>Plus/4, C16 and C116 screen: the shared Commodore screen.</summary>
public sealed class Plus4ViewModel : CbmHomeViewModel
{
    private readonly Plus4EmulatorSession _session;

    public Plus4ViewModel(
        Plus4EmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IGamepadInputService? gamepad = null,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, gamepad, "plus4", "Plus4", serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        CompleteSetup();
    }

    public override string StateFileExtension => ".p4state";

    protected override bool AllowsMultipleCartridgeFiles => true;

    protected override void LoadCartridge(IReadOnlyList<string> filePaths) => _session.InsertCartridge(filePaths);

    protected override IEnumerable<string> MachineNotes =>
        _session is { HasFunctionRoms: true } ? [Loc.GetString("Plus4_FunctionRoms")] : [];
}
