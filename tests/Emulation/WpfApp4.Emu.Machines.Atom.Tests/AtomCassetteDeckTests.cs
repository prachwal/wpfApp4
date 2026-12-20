using Xunit;

namespace WpfApp4.Emu.Machines.Atom.Tests;

public sealed class AtomCassetteDeckTests
{
    [Fact]
    public void UefAcceptsAtomBaudAndRestoresPlayback()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0,
            0x17, 0x01, 2, 0, 0, 0, 0x2C, 0x01,
            0x00, 0x01, 1, 0, 0, 0, 0x55];
        AtomCassetteDeck deck = new();
        deck.Load(image, false, true);
        deck.Play();
        deck.Advance(1000);
        AtomCassetteDeck restored = new();
        restored.Restore(deck.Capture());
        deck.Advance(2000);
        restored.Advance(2000);
        Assert.Equal(deck.Capture().Index, restored.Capture().Index);
        Assert.Equal(deck.Level, restored.Level);
    }

    [Fact]
    public void UefRejectsTruncatedChunk()
    {
        byte[] image = [.. "UEF File!\0"u8, 0, 0, 0x00, 0x01, 4, 0, 0, 0, 0x55];
        Assert.Throws<InvalidDataException>(() => new AtomCassetteDeck().Load(image, false, true));
    }

    [Fact]
    public void TapPlaybackAndStateResumeAtSamePosition()
    {
        AtomCassetteDeck deck = new();
        deck.Load([0x55], false);
        deck.Play();
        deck.Advance(12345);
        AtomCassetteState state = deck.Capture();
        AtomCassetteDeck restored = new();
        restored.Restore(state);
        deck.Advance(54321);
        restored.Advance(54321);
        Assert.Equal(deck.Capture().Index, restored.Capture().Index);
        Assert.Equal(deck.Capture().Remaining, restored.Capture().Remaining);
        Assert.Equal(deck.Level, restored.Level);
    }

    [Fact]
    public void BusExposesCassetteOnPortC()
    {
        AtomBus bus = new();
        bus.Cassette.Load([0x55], false);
        bus.Cassette.Play();
        bus.Advance(250);
        bus.Write(0xB003, 0x9B);
        Assert.NotEqual(0, bus.Read(0xB002) & 0x20);
    }
}
