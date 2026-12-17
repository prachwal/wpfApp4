using WpfApp4.Services;
using WpfApp4.ViewModels;

namespace WpfApp4.Modules.Msx;

internal static class MsxExpansions
{
    public static readonly IReadOnlyList<ExpansionDefinition<MsxViewModel>> All =
        PrinterExpansionViewModel.Definitions<MsxViewModel>(MsxModule.ModuleId, ExpansionBus.Centronics, MsxViewModel.PrinterExpansionChoices);
}
