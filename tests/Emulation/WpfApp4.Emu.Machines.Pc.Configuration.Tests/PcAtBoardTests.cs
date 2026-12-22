using WpfApp4.Emu.Machines.Pc.Configuration;

namespace WpfApp4.Emu.Machines.Pc.Configuration.Tests;

public sealed class PcAtBoardTests
{
    [Fact]
    public void ClockChoices_IncludeBothIbmRevisions()
    {
        Assert.Equal([6_000_000L, 8_000_000L], PcBoards.Ibm5170.ClocksHz);
        Assert.Equal(6_000_000L, PcBoards.Ibm5170.DefaultClockHz);
    }
}
