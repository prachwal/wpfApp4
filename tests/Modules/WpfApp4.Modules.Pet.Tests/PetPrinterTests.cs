using WpfApp4.Modules.Pet.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Pet.Tests;

public sealed class PetPrinterTests
{
    private static void Run(PetViewModel vm, int frames)
    {
        for (int frame = 0; frame < frames; frame++) vm.StepSingleFrame();
    }

    [Fact]
    public void PetPrinter_UsesIeee488AndExposesThePrintout()
    {
        using PetEmulatorSession session = new(_ => null);
        using PetViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());

        Assert.True(vm.SupportsPrinter);
        Assert.Contains("printer-mps801", vm.CopyExpansionIds);
        Assert.Contains(vm.Expansions, expansion => expansion.Id == "printer-mps801");
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));
        Assert.Equal("mps801", vm.PrinterStatus?.ProfileId);
        Assert.NotSame(PrintoutPreviewViewModel.Unavailable, vm.Printout);
        vm.Reset();
        Assert.Equal("mps801", vm.PrinterStatus?.ProfileId);
        Assert.True(vm.SetExpansionAttached("printer-mps801", false));
        Assert.Null(vm.PrinterStatus);
    }

    [PetRomFact]
    public void PetBasic_PrintsThroughIeeeOnA4000SeriesModel()
    {
        using PetEmulatorSession session = new();
        using PetViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        _ = vm.Start();
        Run(vm, 200);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));

        foreach (string profile in new[] { "pet-4000-32k", "pet-8000-32k" })
        {
            Assert.True(vm.SelectProfile(profile));
            Run(vm, 200);
            vm.ClearPrintout();
            Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r"));
            Run(vm, 800);
            Assert.Equal(new byte[] { (byte)'H', (byte)'I', 0x0D }, vm.RawPrintout());
        }
    }

    [SuperPetFact]
    public void SuperPetBasic_PrintsThroughSameIeeeBus()
    {
        using PetEmulatorSession session = new();
        using PetViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        _ = vm.Start();
        Run(vm, 200);
        Assert.True(vm.SelectProfile(PetEmulatorSession.SuperPet6502ProfileId));
        Run(vm, 200);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));
        Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r"));
        Run(vm, 800);

        Assert.Equal(new byte[] { (byte)'H', (byte)'I', 0x0D }, vm.RawPrintout());
    }
}
