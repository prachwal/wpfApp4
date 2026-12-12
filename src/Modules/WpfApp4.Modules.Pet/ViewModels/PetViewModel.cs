using System.Windows.Input;
using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

/// <summary>PET screen: the shared Commodore screen without a cartridge slot and control ports.</summary>
public sealed class PetViewModel : CbmViewModel
{
    private readonly PetEmulatorSession _session;

    public PetViewModel(
        PetEmulatorSession session,
        IUserSettingsService userSettingsService,
        ILocalizationService localizationService,
        IEnumerable<ISerialPeripheralFactory>? serialDevices = null,
        IWindowFullscreenService? fullscreenService = null,
        IPrintoutFullScreenService? printoutFullScreenService = null)
        : base(session, userSettingsService, localizationService, "pet", "Pet", serialDevices, fullscreenService, printoutFullScreenService)
    {
        _session = session;
        CompleteSetup();
    }

    // The base asks for the text while this class is still being constructed.
    public override string DebuggerButtonText =>
        _session is { Is6809Active: true } ? Loc.GetString("Pet_Debug6809") : base.DebuggerButtonText;

    protected override IEnumerable<string> MachineNotes =>
        _session is { IsSuperPet: true } ? [Loc.GetString("Pet_SuperPetNotes")] : [];

    protected override void OnMachineTick()
    {
        base.OnMachineTick();
        OnPropertyChanged(nameof(DebuggerButtonText));
    }

    public override string StateFileExtension => ".petstate";

    protected override string DiskFilterKey => "Pet_DiskFilter";

    // The PET has no function keys, CTRL or C=, so only Home and Delete are taken from the host; Tab keeps moving focus.
    public override bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        // In microAPL the arrow characters are APL symbols, so the host's cursor keys have to go in as cursor keys.
        if (modifiers == ModifierKeys.None && _session.IsAplActive
            && key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            _ = SendText("{" + key.ToString().ToUpperInvariant() + "}");
            return true;
        }

        return key is Key.Home or Key.Delete && base.HandleKeyDown(key, modifiers);
    }
}
