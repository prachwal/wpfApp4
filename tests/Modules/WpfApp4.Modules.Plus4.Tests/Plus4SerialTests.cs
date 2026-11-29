using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using WpfApp4.Modules.Plus4.Services;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Plus4.Tests;

/// <summary>The virtual cable on the Plus/4's ACIA 6551 at $FD00, programmed from BASIC 3.5.</summary>
public sealed class Plus4SerialTests : IDisposable
{
    private readonly Plus4EmulatorSession _session = new();
    private readonly Plus4ViewModel _vm;

    public Plus4SerialTests()
    {
        _vm = new Plus4ViewModel(_session, new StubUserSettingsService(), new StubLocalizationService(),
            serialDevices: [new TerminalPeripheralFactory()]);
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _session.Dispose();
    }

    private void Run(int frames)
    {
        for (int i = 0; i < frames; i++) _vm.StepSingleFrame();
    }

    private void Type(string text)
    {
        Assert.True(_vm.SendText(text));
        Run(100 + (text.Length * 8));
    }

    [Fact]
    public void OnlyThePlus4_HasTheSerialPort()
    {
        Assert.True(_vm.Serial.IsSerialAvailable);
        _ = _vm.SelectProfile("c16-pal");

        Assert.Equal(_vm.SelectedProfileId.StartsWith("plus4", StringComparison.Ordinal), _vm.Serial.IsSerialAvailable);
    }

    [Plus4RomFact]
    public void Acia_SendsAndReceivesThroughTheCable()
    {
        Run(200);
        Assert.True(_vm.Serial.AttachSerialDevice("terminal"));
        Assert.True(_vm.Serial.ConfigureSerial(9600, "8N1", false));
        Type("POKE64771,30:POKE64770,11:POKE64768,65\r");
        Run(20);
        Assert.Equal("A", _vm.Serial.ReadSerialOutput());

        Assert.True(_vm.Serial.SendSerial("Z"));
        Run(20);
        Type("PRINT PEEK(64768)\r");

        Assert.Contains(" 90", _vm.GetStatus().ScreenText, StringComparison.Ordinal);
    }
}
