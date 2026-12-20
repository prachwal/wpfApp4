namespace WpfApp4.Emu.Machines.CoCo.Tests;

public sealed class CoCoCassetteDeckTests
{
    [Fact]
    public void MotorStopsTapeAndSnapshotRestoresPosition()
    {
        CoCoCassetteDeck deck = new();
        Assert.True(deck.Load([0x01]));
        deck.Advance(100, false);
        Assert.Equal(0, deck.Capture().Phase);
        deck.Advance(100, true);
        CoCoCassetteState saved = deck.Capture();
        deck.Advance(CoCoBus.ClockHz, true);
        Assert.False(deck.Playing);
        deck.Restore(saved);
        Assert.True(deck.Playing);
        Assert.Equal(saved.Phase, deck.Capture().Phase);
    }

    [Fact]
    public void OneBitHasOneCycleAt2400Hz()
    {
        CoCoCassetteDeck deck = new();
        Assert.True(deck.Load([0x01]));
        deck.Advance(100, true);
        Assert.True(deck.InputHigh);
        deck.Advance(100, true);
        Assert.False(deck.InputHigh);
        deck.Advance(200, true);
        Assert.Equal(1, deck.Capture().BitIndex);
    }
}
