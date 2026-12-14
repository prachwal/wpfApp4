using WpfApp4.Modules.Zx80.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Zx80.ViewModels;

/// <summary>
/// ZX80 screen view model: transport, telemetry and the ROM status line; the shared
/// <see cref="RasterMachineView"/> renders the frame, the side panel shows machine info.
/// </summary>
public sealed partial class Zx80ViewModel : RasterMachineViewModel
{
    private readonly Zx80EmulatorSession _session;

    public Zx80ViewModel(Zx80EmulatorSession session, IUserSettingsService settings, ILocalizationService localization)
        : base(session, settings, localization, Zx80Module.ModuleId, "Nav_Zx80", "0000")
    {
        _session = session;
    }

    public override string StateFileExtension => ".zx80state";

    /// <summary>The side panel's hint about typing into the machine.</summary>
    public override string InputLabel => Loc.GetString("Zx80_InputLabel");

    public bool HasRom => _session.HasValidRoms;

    public string RomStatus => HasRom ? Loc.GetString("Zx80_RomReady") : Loc.GetString("Zx80_RomMissing");

    protected override bool CanStepFrame => _session.HasValidRoms;

    protected override string DescribeUnavailableProfile(string profileId) => Loc.GetString("Zx80_RomMissing");
}
