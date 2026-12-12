using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Modules.Pet.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Pet.Tests;

/// <summary>The PET inherits the raster debugger: showing it and stepping must refresh its view model.</summary>
public sealed class PetDebuggerRefreshTests
{
    [PetRomFact]
    public void ShowingAndSteppingTheDebugger_RefreshesItsRegistersAndDisassembly()
    {
        using PetEmulatorSession session = new();
        using PetViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        _ = vm.Start();
        for (int i = 0; i < 200; i++)
        {
            vm.StepSingleFrame();
        }

        vm.ShowDebugger = true;
        RegisterCellViewModel pc = vm.Debugger.Groups.SelectMany(static g => g.Cells).First(static c => c.Name == "PC");
        string shown = pc.Text;
        Assert.NotEqual("$0000", shown);
        Assert.False(string.IsNullOrEmpty(vm.Debugger.DisassemblyText));

        vm.StepInstruction();

        Assert.NotEqual(shown, pc.Text);
    }
}
