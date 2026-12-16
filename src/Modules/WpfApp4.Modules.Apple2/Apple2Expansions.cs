using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Apple2;

internal static class Apple2Expansions
{
    public const string LanguageCardId = "language-card";
    public const string MachineId = "apple2";

    public static readonly IReadOnlyList<ExpansionDefinition<Apple2ViewModel>> All =
    [
        new(new ExpansionInfo(MachineId, LanguageCardId, "16 KiB Language Card (RAM)", ExpansionBus.ExpansionPort,
                ExpansionScope.Copy, ResetsMachine: true, NameKey: "Apple2_LanguageCard", McpNote: "16 KiB RAM card in Apple II slot 0; no Autostart ROM"),
            vm => vm.Session.HasLanguageCard,
            (vm, attached) => vm.Session.SetLanguageCard(attached)),
    ];
}
