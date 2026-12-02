using System.IO;
using WpfApp4.Modules.Vic20.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Vic20.Tests.Stubs;

namespace WpfApp4.Modules.Vic20.Tests;

public sealed class Vic20PrinterTests
{
    private static void Run(Vic20ViewModel vm, int frames)
    {
        for (int i = 0; i < frames; i++) vm.StepSingleFrame();
    }

    private static Vic20ViewModel Booted(Vic20EmulatorSession session)
    {
        Vic20ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        _ = vm.Start();
        Run(vm, 200);
        return vm;
    }

    [Fact]
    public void PrintersAreExpansionsOfTheCopyAndOnlyOneIsAttached()
    {
        using Vic20EmulatorSession session = new(_ => null);
        using Vic20ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        string[] ids = ["printer-mps801", "printer-mps803", "printer-nl10", "printer-fx80", "printer-fx100", "printer-1520"];
        Assert.True(vm.SupportsPrinter);
        Assert.All(ids, id => Assert.Contains(id, vm.CopyExpansionIds));
        Assert.All(ids, id => Assert.Contains(vm.Expansions, expansion => expansion.Id == id && !expansion.IsAttached));

        Assert.True(vm.SetExpansionAttached("printer-mps801", true));
        Assert.Equal("mps801", vm.PrinterId);
        Assert.True(vm.SetExpansionAttached("printer-1520", true)); // replaces the first one
        Assert.Equal("1520", vm.PrinterId);
        Assert.Equal(6, vm.PrinterStatus?.DeviceNumber);
        Assert.Contains(vm.Expansions, expansion => expansion.Id == "printer-1520" && expansion.IsAttached);
        Assert.Contains(vm.Expansions, expansion => expansion.Id == "disk-write"); // the machine's own expansions stay

        Assert.True(vm.SetExpansionAttached("printer-1520", false));
        Assert.Null(vm.PrinterStatus);
        Assert.False(vm.SetExpansionAttached("printer-laserjet", true));
    }

    [Fact]
    public async Task TheTabAppearsWithThePrinter()
    {
        using Vic20EmulatorSession session = new(_ => null);
        using Vic20ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        await vm.Printout.RefreshAsync();
        Assert.False(vm.Printout.IsAvailable);

        Assert.True(vm.SetExpansionAttached("printer-fx80", true));
        await vm.Printout.RefreshAsync();

        Assert.True(vm.Printout.IsAvailable);
        Assert.Same(vm.Printout, vm.Printout); // one preview per machine copy
        Assert.NotSame(WpfApp4.ViewModels.PrintoutPreviewViewModel.Unavailable, vm.Printout);
        Assert.Empty(vm.RenderPrintout());
    }

    /// <summary>The VIC-20 KERNAL's serial routines talk to device 4: OPEN, PRINT# and CLOSE reach the printer as bytes.</summary>
    [Vic20RomFact]
    public void Kernal_PrintsToDevice4_AndTheSheetIsSavedAsPng()
    {
        using Vic20EmulatorSession session = new();
        using Vic20ViewModel vm = Booted(session);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));

        Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r"));
        Run(vm, 800);

        Assert.Equal(3, vm.PrinterStatus?.BytesReceived); // "HI" and the carriage return that PRINT# adds
        string directory = Path.Combine(Path.GetTempPath(), $"vic20printer-{Guid.NewGuid():N}");
        try
        {
            string page = Assert.Single(vm.SavePrintout(Path.Combine(directory, "job.png")));
            Assert.Equal("job-0001.png", Path.GetFileName(page));
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, File.ReadAllBytes(page)[..4]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }

        vm.ClearPrintout();
        Assert.Equal(0, vm.PrinterStatus?.BytesReceived);
    }

    [Vic20RomFact]
    public void PrinterStaysAttachedWhenTheModelChanges()
    {
        using Vic20EmulatorSession session = new();
        using Vic20ViewModel vm = Booted(session);
        Assert.True(vm.SetExpansionAttached("printer-mps801", true));

        Assert.True(vm.SelectProfile(vm.SelectedProfileId == "ntsc" ? "pal" : "ntsc"));
        Run(vm, 200);
        Assert.True(vm.SendText("OPEN4,4:PRINT#4,\"A\":CLOSE4\r"));
        Run(vm, 800);

        Assert.Equal(2, vm.PrinterStatus?.BytesReceived);
    }

    [Vic20RomFact]
    public void LoadingAMachineStateDoesNotChangeThePrinterConnection()
    {
        using Vic20EmulatorSession session = new();
        byte[] state = session.SaveState();
        Assert.True(session.SetPrinter("mps801"));

        session.LoadState(state);

        Assert.Equal("mps801", session.PrinterStatus?.ProfileId);
        Assert.Equal(0, session.PrinterStatus?.BytesReceived);
    }
}
