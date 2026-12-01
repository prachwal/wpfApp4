using System.IO;
using WpfApp4.Modules.Plus4.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Plus4.Tests;

public sealed class Plus4PrinterTests
{
    private static void Run(Plus4ViewModel vm, int frames)
    {
        for (int i = 0; i < frames; i++) vm.StepSingleFrame();
    }

    private static Plus4ViewModel Booted(Plus4EmulatorSession session)
    {
        Plus4ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        _ = vm.Start();
        Run(vm, 200);
        return vm;
    }

    [Fact]
    public void PrintersAreExpansionsOfTheCopyAndOnlyOneIsAttached()
    {
        using Plus4EmulatorSession session = new(_ => null);
        using Plus4ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        string[] ids = ["printer-mps801", "printer-mps803", "printer-nl10", "printer-fx80", "printer-fx100", "printer-1520"];
        Assert.True(vm.SupportsPrinter);
        Assert.All(ids, id => Assert.Contains(id, vm.CopyExpansionIds));

        Assert.True(vm.SetExpansionAttached("printer-nl10", true));
        Assert.Equal("nl10", vm.PrinterId);
        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        Assert.Equal("fx80", vm.PrinterId);
        Assert.Contains(vm.Expansions, expansion => expansion.Id == "printer-fx80" && expansion.IsAttached);
        Assert.Contains(vm.Expansions, expansion => expansion.Id == "disk-write");

        Assert.True(vm.SetExpansionAttached("printer-fx80", false));
        Assert.Null(vm.PrinterStatus);
    }

    /// <summary>BASIC 3.5 on the Plus/4 opens device 4 through the same serial routines.</summary>
    [Plus4RomFact]
    public void Kernal_PrintsToDevice4_AndTheSheetIsSavedAsPng()
    {
        using Plus4EmulatorSession session = new();
        using Plus4ViewModel vm = Booted(session);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));

        Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r"));
        Run(vm, 800);

        Assert.Equal(3, vm.PrinterStatus?.BytesReceived);
        string directory = Path.Combine(Path.GetTempPath(), $"plus4printer-{Guid.NewGuid():N}");
        try
        {
            string page = Assert.Single(vm.SavePrintout(Path.Combine(directory, "job.png")));
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, File.ReadAllBytes(page)[..4]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Plus4RomFact]
    public void PrinterStaysAttachedWhenTheModelChanges()
    {
        using Plus4EmulatorSession session = new();
        using Plus4ViewModel vm = Booted(session);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));

        Assert.True(vm.SelectProfile(vm.SelectedProfileId == "plus4-ntsc" ? "plus4-pal" : "plus4-ntsc"));
        Run(vm, 200);
        Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"A\":CLOSE4\r"));
        Run(vm, 800);

        Assert.Equal(2, vm.PrinterStatus?.BytesReceived);
    }
}
