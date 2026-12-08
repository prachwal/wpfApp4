using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Amiga;

public sealed partial class AmigaViewModel : RasterMachineViewModel
{
    private readonly AmigaEmulatorSession _session;
    public AmigaViewModel(AmigaEmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, "amiga", "Nav_Amiga", "724AA1") => _session = session;
    public override string StateFileExtension => ".amigastate";
    public override string InputLabel => Loc.GetString("Amiga_InputUnavailable");
    public override string DebuggerButtonText => Loc.GetString("Debugger_Debug68000");
    public string FirmwareStatus => _session.HasRom ? Loc.GetString("Amiga_RomReady") : Loc.GetString("Amiga_RomMissing");
    protected override bool CanStepFrame => _session.HasRom;
}
