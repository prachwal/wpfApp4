using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Modules.Apple2;
using WpfApp4.Modules.Apple2.Services;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class Apple2ViewModel : RasterMachineViewModel, IEmulatorCopyExpansions
{
    private readonly Apple2EmulatorSession _session;
    private readonly ExpansionSet<Apple2ViewModel> _expansions;

    public Apple2ViewModel(Apple2EmulatorSession session, IUserSettingsService settings,
        ILocalizationService localization, IWindowFullscreenService? fullscreenService = null)
        : base(session, settings, localization, "apple2", "Nav_Apple2", "E000", fullscreenService)
    {
        _session = session;
        _expansions = new ExpansionSet<Apple2ViewModel>(this, Apple2Expansions.All, localization,
            () => OnPropertyChanged(nameof(Expansions)), session.Reset);
    }

    internal Apple2EmulatorSession Session => _session;
    protected override IMachineDebugSession? DebugSession => _session;
    public override string StateFileExtension => ".apple2state";
    public override string InputLabel => Loc.GetString("Apple2_InputLabel");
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
}
