using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>Taktowanie rejestru przesuwnego VIA przez T2 (karta katalogowa 6522), bez ROM-ów.</summary>
public sealed class ViaShiftClockTests
{
    [Fact]
    public void FreeRunningShift_UsesTwicePlusTwoOfTheLowLatchOnly()
    {
        var via = new Via6522();
        var rises = new List<long>();
        long cycle = 0;
        via.Cb2OutputChanged += level => { if (level) rises.Add(cycle); };
        via.Write(9, 0x7F);  // stary starszy bajt T2 nie może wpływać na rejestr przesuwny
        via.Write(11, 0x10); // ACR: przesuwanie swobodne w tempie T2
        via.Write(8, 100);
        via.Write(10, 0x0F); // wzorzec: cztery zera, cztery jedynki

        for (cycle = 1; cycle <= 10_000; cycle++) via.Advance(1);

        Assert.All(rises.Zip(rises.Skip(1)), pair => Assert.Equal(8 * 2 * (100 + 2), pair.Second - pair.First));
        Assert.True(rises.Count >= 5);
    }
}
