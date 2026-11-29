using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using WpfApp4.Modules.Vic20.Services;
using static WpfApp4.Modules.Vic20.Tests.Stubs;

namespace WpfApp4.Modules.Vic20.Tests;

/// <summary>The virtual cable on the VIC-20's user port, driven by the KERNAL's own RS-232 routines (300 baud).</summary>
public sealed class Vic20SerialTests
{
    [Vic20RomFact]
    public void Kernal_SendsThroughTheCable_AndReadsWhatComesBack()
    {
        using Vic20EmulatorSession session = new();
        using Vic20ViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService(),
            serialDevices: [new TerminalPeripheralFactory()]);
        _ = vm.Start();
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++) vm.StepSingleFrame();
        }

        Run(200);
        Assert.True(vm.Serial.AttachSerialDevice("terminal"));

        Assert.True(vm.SendText("10 OPEN2,2,0,CHR$(6):PRINT#2,\"HI\";\r20 GET#2,A$:IFA$<>\"\"THENPRINTA$;\r30 GOTO20\rRUN\r"));
        Run(2_000);
        Assert.Equal("HI", vm.Serial.ReadSerialOutput());

        // The KERNAL listens only once GET# runs, and OPEN leaves its receive flags unset: here the first byte is lost and
        // the second comes in shifted (the line itself is right at every sample the KERNAL takes; not compared with a
        // real VIC-20). Everything after them is exact.
        for (int warmUp = 0; warmUp < 2; warmUp++)
        {
            Assert.True(vm.Serial.SendSerial("?"));
            Run(200);
        }

        Assert.True(vm.Serial.SendSerial("OK"));
        Run(1_400);

        Assert.True(vm.GetStatus().ScreenText!.Contains("OK", StringComparison.Ordinal), vm.GetStatus().ScreenText!.Replace("          ", string.Empty));
    }
}
