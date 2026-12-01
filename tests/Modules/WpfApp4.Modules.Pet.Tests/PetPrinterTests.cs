using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Pet.Tests;

/// <summary>The PET's disk drive is on IEEE-488, not on the IEC bus a printer here sits on.</summary>
public sealed class PetPrinterTests
{
    [Fact]
    public void ThePetHasNoPrinter()
    {
        using PetEmulatorSession session = new(_ => null);
        using PetViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.False(vm.SupportsPrinter);
        Assert.Empty(vm.CopyExpansionIds);
        Assert.DoesNotContain(vm.Expansions, expansion => expansion.Id.StartsWith("printer-", StringComparison.Ordinal));
        Assert.False(vm.SetExpansionAttached("printer-mps801", true));
        Assert.Null(vm.PrinterStatus);
        Assert.Same(PrintoutPreviewViewModel.Unavailable, vm.Printout); // no tab beside the monitor
    }
}
