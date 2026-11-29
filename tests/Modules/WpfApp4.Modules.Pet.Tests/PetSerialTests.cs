using WpfApp4.Modules.Pet.Services;
using WpfApp4.Modules.SerialDevices;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Plus4.Tests.Stubs;

namespace WpfApp4.Modules.Pet.Tests;

/// <summary>The virtual cable on the SuperPET's ACIA, programmed from BASIC 4 in the 6502 position.</summary>
public sealed class PetSerialTests : IDisposable
{
    private readonly PetEmulatorSession _session = new();
    private readonly PetViewModel _vm;

    public PetSerialTests()
    {
        ISerialPeripheralFactory[] devices = [new TerminalPeripheralFactory(), new LoopbackPeripheralFactory(), new ModemPeripheralFactory(false)];
        _vm = new PetViewModel(_session, new StubUserSettingsService(), new StubLocalizationService(), devices);
        _ = _vm.Start();
    }

    public void Dispose()
    {
        _vm.Dispose();
        _session.Dispose();
    }

    private void Run(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _vm.StepSingleFrame();
        }
    }

    private void Type(string text)
    {
        Assert.True(_vm.SendText(text));
        Run(100 + (text.Length * 8));
    }

    private void OpenAcia()
    {
        Assert.True(_vm.SelectProfile("superpet-6502"));
        Run(200);
        // Control: 9600 baud, 8N1. Command: DTR on, interrupts off.
        Type("POKE61427,30:POKE61426,11\r");
    }

    [Fact]
    public void PlainPetModels_HaveNoSerialPort()
    {
        PetViewModel vm = _vm;

        Assert.False(vm.Serial.IsSerialAvailable);
        Assert.False(vm.Serial.AttachSerialDevice("loopback"));
        Assert.False(vm.Serial.SendSerial("x"));
    }

    [SuperPetFact]
    public void Terminal_ShowsWhatTheComputerSends_AndItsTextReachesTheAcia()
    {
        OpenAcia();
        Assert.True(_vm.Serial.AttachSerialDevice("terminal"));
        Assert.True(_vm.Serial.ConfigureSerial(9600, "8N1", false));

        Type("POKE61424,65\r");
        Run(20);
        Assert.Equal("A", _vm.Serial.ReadSerialOutput());

        Assert.True(_vm.Serial.SendSerial("Z"));
        Run(20);
        Type("PRINT PEEK(61424)\r");
        Assert.Contains(" 90", _vm.GetStatus().ScreenText, StringComparison.Ordinal);
    }

    [SuperPetFact]
    public void Loopback_ReturnsTheByte_AndTheCableSurvivesAPowerCycle()
    {
        OpenAcia();
        Assert.True(_vm.Serial.AttachSerialDevice("loopback"));
        Assert.True(_vm.Serial.ConfigureSerial(9600, "8N1", false));
        Assert.True(_vm.PowerOn());
        Run(200);
        Type("POKE61427,30:POKE61426,11\r");

        Type("POKE61424,66\r");
        Run(20);
        Type("PRINT PEEK(61424)\r");

        Assert.Contains(" 66", _vm.GetStatus().ScreenText, StringComparison.Ordinal);
        Assert.Equal("loopback", _vm.Serial.AttachedSerialDevice);
    }

    [SuperPetFact]
    public void Modem_AnswersACommandSentByTheComputer()
    {
        OpenAcia();
        // The BASIC polling loop is slower than a byte at 9600 or 300 baud, so the receive register overruns and the
        // answer loses bytes. Both ends run at 110 baud (control 19, 8N1)
        // in this test only, as evidence in the task 5 report.
        Type("POKE61427,19" + (char)13);
        Assert.True(_vm.Serial.AttachSerialDevice("modem"));
        Assert.True(_vm.Serial.ConfigureSerial(110, "8N1", false));

        // "AT" and Return, then read the first bytes of the echo back from the receive register.
        Type("10 POKE61424,65:FORI=1TO50:NEXT:POKE61424,84:FORI=1TO50:NEXT:POKE61424,13\r");
        Type("20 FORJ=1TO12:FORI=1TO50:NEXT:IFPEEK(61425)AND8THENPRINTPEEK(61424);\r");
        Type("30 NEXT\r");
        Type("RUN\r");
        Run(200);

        // O = 79, K = 75 arrive somewhere in the answer.
        Assert.Contains(" 79", _vm.GetStatus().ScreenText, StringComparison.Ordinal);
        Assert.Contains(" 75", _vm.GetStatus().ScreenText, StringComparison.Ordinal);
        Assert.Equal("AT\n", _vm.Serial.ReadSerialOutput());
    }
}
