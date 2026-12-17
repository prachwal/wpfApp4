using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class SuperPetAciaResetTests
{
    /// <summary>Karta katalogowa R6551: reset programowy zeruje bity 0-4 komend, nie rusza rejestru sterującego.</summary>
    [Fact]
    public void ProgrammedReset_KeepsBaudRateAndParityBits()
    {
        var acia = new Mos6551(new SerialHostEndpoint(), 1_000_000);
        acia.Write(3, 0x1E);
        acia.Write(2, 0xEB);

        acia.Write(1, 0x00);

        Assert.Equal(0x1E, acia.Read(3));
        Assert.Equal(0xE2, acia.Read(2));
    }

    [Fact]
    public void StateSavedByTheOlderChip_StillLoads()
    {
        const string older = """{"Data":0,"Command":11,"Control":30,"ReceiveData":65,"TransmitData":0,"ReceiveFull":true,"TransmitEmpty":true,"Irq":false,"Overrun":false,"ParityError":false,"FramingError":false,"DcdHigh":true,"DsrHigh":true,"Receiving":false,"TransmitCycles":0,"ReceiveCycles":0}""";
        var state = System.Text.Json.JsonSerializer.Deserialize<Mos6551State>(older)!;
        var acia = new Mos6551(new SerialHostEndpoint(), 1_000_000);

        acia.RestoreState(state);

        Assert.Equal(30, acia.Read(3));
        Assert.Equal(65, acia.Read(0));
    }
}
