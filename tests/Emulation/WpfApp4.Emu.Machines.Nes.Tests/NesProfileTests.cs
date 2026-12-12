namespace WpfApp4.Emu.Machines.Nes.Tests;

public sealed class NesProfileTests
{
    [Fact]
    public void Profiles_All_Contains_nes_ntsc_And_nes_pal()
    {
        var ids = NesProfile.All.Select(p => p.Id).ToList();

        Assert.Equal(2, ids.Count);
        Assert.Contains("nes-ntsc", ids);
        Assert.Contains("nes-pal", ids);
    }
}
