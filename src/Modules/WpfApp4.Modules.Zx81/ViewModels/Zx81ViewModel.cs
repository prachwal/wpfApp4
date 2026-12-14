using WpfApp4.Modules.Zx81.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Zx81.ViewModels;

/// <summary>
/// ZX81 screen view model: transport, telemetry and the ROM status line; the shared
/// <see cref="RasterMachineView"/> renders the frame, the side panel shows machine info.
/// </summary>
public sealed partial class Zx81ViewModel : RasterMachineViewModel
{
    private readonly Zx81EmulatorSession _session;

    public Zx81ViewModel(Zx81EmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, Zx81Module.ModuleId, "Nav_Zx81", "0000")
    {
        _session = session;
    }

    public override string StateFileExtension => ".zx81state";

    /// <summary>The side panel's hint about typing into the machine.</summary>
    public override string InputLabel => Loc.GetString("Zx81_InputLabel");

    public bool HasRom => _session.HasValidRoms;

    public string RomStatus => HasRom ? Loc.GetString("Zx81_RomReady") : Loc.GetString("Zx81_RomMissing");

    protected override bool CanStepFrame => _session.HasValidRoms;

    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("Zx81_RomMissing");
}
