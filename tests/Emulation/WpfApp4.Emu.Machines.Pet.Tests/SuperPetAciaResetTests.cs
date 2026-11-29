using WpfApp4.Emu.Machines.Serial;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class SuperPetAciaResetTests
{
    /// <summary>Karta katalogowa R6551: reset programowy zeruje bity 0-4 komend, nie rusza rejestru sterującego.</summary>
    [Fact]
    public void ProgrammedReset_KeepsBaudRateAndParityBits()
    {
        var acia = new SuperPetAcia6551(new SerialHostEndpoint(), 1_000_000);
        acia.Write(3, 0x1E);
        acia.Write(2, 0xEB);

        acia.Write(1, 0x00);

        Assert.Equal(0x1E, acia.Read(3));
        Assert.Equal(0xE0, acia.Read(2));
    }
}
