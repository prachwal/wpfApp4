using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Emulator.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Emulator.Tests;

public sealed class C64PrinterTests
{
    private static void Run(C64EmulatorSession session, int frames)
    {
        for (int i = 0; i < frames; i++) session.StepFrame();
    }

    private static C64EmulatorSession Booted()
    {
        var session = new C64EmulatorSession();
        session.EnsureInitialized();
        Assert.True(session.UsingRealRoms, "The real C64 ROMs are present in roms/c64 but the session did not load them.");
        Run(session, 200);
        return session;
    }

    /// <summary>The KERNAL's own serial routines talk to device 4: OPEN, PRINT# and CLOSE reach the printer as bytes.</summary>
    [C64RealRomFact]
    public void Kernal_PrintsToDevice4()
    {
        using C64EmulatorSession session = Booted();
        Assert.True(session.SetPrinter("mps801"));

        session.TypeAscii("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r");
        Run(session, 400);

        PrinterStatus status = Assert.IsType<PrinterStatus>(session.PrinterStatus);
        Assert.Equal("mps801", status.ProfileId);
        Assert.Equal(4, status.DeviceNumber);
        Assert.Equal(3, status.BytesReceived); // "HI" and the carriage return that PRINT# adds
    }

    [C64RealRomFact]
    public void SavedPrintoutIsPngPages()
    {
        using C64EmulatorSession session = Booted();
        Assert.True(session.SetPrinter("mps801"));
        session.TypeAscii("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r");
        Run(session, 400);
        string directory = Path.Combine(Path.GetTempPath(), $"c64printer-{Guid.NewGuid():N}");
        try
        {
            IReadOnlyList<string> files = session.SavePrintout(Path.Combine(directory, "job.png"));

            string page = Assert.Single(files);
            Assert.Equal("job-0001.png", Path.GetFileName(page));
            Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, File.ReadAllBytes(page)[..4]);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [C64RealRomFact]
    public void PrinterStaysAttachedWhenTheMachineIsRebuilt()
    {
        using C64EmulatorSession session = Booted();
        Assert.True(session.SetPrinter("mps801"));

        session.Reconfigure(session.Region, session.SidModel, session.DiskMode);
        Run(session, 200);
        session.TypeAscii("OPEN4,4:PRINT#4,\"A\":CLOSE4\r");
        Run(session, 400);

        Assert.Equal(2, session.PrinterStatus?.BytesReceived);
    }

    [C64RealRomFact]
    public void ThePreviewGetsPagesAndTheRawBytesFromTheKernalsPrintout()
    {
        using C64EmulatorSession session = Booted();
        Assert.True(session.SetPrinter("mps801"));
        Assert.Empty(session.RenderPrintout());
        session.TypeAscii("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r");
        Run(session, 400);

        PrintoutPage page = Assert.Single(session.RenderPrintout());

        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, page.Png[..4]);
        Assert.Equal(new byte[] { 0x48, 0x49, 0x0D }, session.RawPrintout());
        session.ClearPrintout();
        Assert.Empty(session.RawPrintout());
    }

    [C64RealRomFact]
    public void NoPrinterAttachedMeansNoStatusAndTheKernalSeesNoDevice()
    {
        using C64EmulatorSession session = Booted();

        Assert.Null(session.PrinterStatus);
        Assert.False(session.SetPrinter("laserjet"));
        Assert.True(session.SetPrinter("nl10"));
        Assert.True(session.SetPrinter(null));
        Assert.Null(session.PrinterStatus);
    }

    [C64RealRomFact]
    public void ClearPrintoutStartsANewSheet()
    {
        using C64EmulatorSession session = Booted();
        Assert.True(session.SetPrinter("mps801"));
        session.TypeAscii("OPEN4,4:PRINT#4,\"HI\":CLOSE4\r");
        Run(session, 400);

        session.ClearPrintout();

        Assert.Equal(0, session.PrinterStatus?.BytesReceived);
        Assert.Empty(session.SavePrintout(Path.Combine(Path.GetTempPath(), "never-written.png")));
    }

    [Fact]
    public void LoadingAMachineStateDoesNotChangeThePrinterConnection()
    {
        using var session = new C64EmulatorSession();
        session.EnsureInitialized();
        C64SaveState state = session.CaptureSaveState();
        Assert.True(session.SetPrinter("mps801"));

        session.RestoreSaveState(state);

        Assert.Equal("mps801", session.PrinterStatus?.ProfileId);
        Assert.Equal(0, session.PrinterStatus?.BytesReceived);
    }
}

public sealed class Exact1541RomFactAttribute : FactAttribute
{
    public Exact1541RomFactAttribute() => Skip = C64EmulatorSession.HasExact1541Rom() ? null : "The 1541 drive ROM is required: roms/commodore-1541.";
}

public sealed class C64PrinterViewModelTests
{
    private static EmulatorViewModel CreateViewModel(C64EmulatorSession session) =>
        new(session, new C64SerialInterfaceTests.StubUserSettingsService(), new C64SerialInterfaceTests.StubLocalizationService(), null, []);

    [Fact]
    public void PrintersAreExpansionsOfTheCopyAndOnlyOneIsAttached()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        string[] ids = ["printer-mps801", "printer-mps803", "printer-nl10", "printer-fx80", "printer-fx100", "printer-1520"];
        Assert.All(ids, id => Assert.Contains(id, vm.CopyExpansionIds));
        Assert.All(ids, id => Assert.True(vm.Expansions.Single(expansion => expansion.Id == id) is { IsAvailable: true, IsAttached: false }));

        Assert.True(vm.SetExpansionAttached("printer-mps801", true));
        Assert.Equal("mps801", vm.PrinterId);
        Assert.True(vm.Expansions.Single(expansion => expansion.Id == "printer-mps801").IsAttached);

        Assert.True(vm.SetExpansionAttached("printer-nl10", true)); // replaces the first one
        Assert.Equal("nl10", vm.PrinterId);
        Assert.False(vm.Expansions.Single(expansion => expansion.Id == "printer-mps801").IsAttached);

        Assert.True(vm.SetExpansionAttached("printer-mps801", false)); // not the attached one: nothing changes
        Assert.Equal("nl10", vm.PrinterId);
        Assert.True(vm.SetExpansionAttached("printer-nl10", false));
        Assert.Equal(string.Empty, vm.PrinterId);
        Assert.Null(vm.PrinterStatus);
    }

    [Fact]
    public void AnUnknownPrinterIsRefused()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);

        Assert.False(vm.SetExpansionAttached("printer-laserjet", true));
        Assert.Equal(string.Empty, vm.PrinterId);
    }

    [Fact]
    public void ChoosingInTheComboBoxAttachesThePrinter()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        Assert.Equal(string.Empty, vm.PrinterChoices[0].Id);
        Assert.Equal(7, vm.PrinterChoices.Count);

        vm.PrinterId = "fx80";
        Assert.Equal("fx80", session.PrinterStatus?.ProfileId);
        vm.PrinterId = string.Empty;
        Assert.Null(session.PrinterStatus);
    }

    [Fact]
    public async Task TheTabAppearsWithThePrinterAndShowsWhatWasPrinted()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        await vm.Printout.RefreshAsync();
        Assert.False(vm.Printout.IsAvailable);
        Assert.True(vm.Printout.ShowMonitor);

        Assert.True(vm.SetExpansionAttached("printer-mps801", true));
        await vm.Printout.RefreshAsync();

        Assert.True(vm.Printout.IsAvailable);
        Assert.Empty(vm.RenderPrintout());
        Assert.Empty(vm.RawPrintout());
        Assert.True(vm.SetExpansionAttached("printer-mps801", false));
        await vm.Printout.RefreshAsync();
        Assert.False(vm.Printout.IsAvailable);
    }

    [Exact1541RomFact]
    public void TheExactDriveLeavesNoRoomForAPrinter()
    {
        using var session = new C64EmulatorSession();
        using var vm = CreateViewModel(session);
        session.Reconfigure(session.Region, session.SidModel, WpfApp4.Emu.Machines.Options.DiskEmulationMode.Exact1541);

        Assert.False(vm.CanUsePrinter);
        Assert.False(vm.Expansions.Single(expansion => expansion.Id == "printer-mps801").IsAvailable);
        Assert.False(session.SetPrinter("mps801"));
    }
}
